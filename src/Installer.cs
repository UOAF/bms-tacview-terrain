using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;

[DataContract]
internal sealed class Asset
{
    [DataMember(Name = "name")] public string Name { get; set; }
    [DataMember(Name = "size")] public long Size { get; set; }
    [DataMember(Name = "sha256")] public string Sha256 { get; set; }
    [DataMember(Name = "destination")] public string Destination { get; set; }
    [DataMember(Name = "component")] public string Component { get; set; }
    [DataMember(Name = "expandedSize")] public long ExpandedSize { get; set; }
    [DataMember(Name = "tileCount")] public int TileCount { get; set; }
    public long Offset { get; set; }
}

internal static class Installer
{
    private const string Marker = "UOAFBMS1";
    private const long DiskHeadroom = 64L * 1024 * 1024;
    private static readonly Regex AdaptiveTile = new Regex(@"^N[0-9]{2}E[0-9]{3}C\.jpg$", RegexOptions.CultureInvariant);
    private static readonly Regex PreviousTile = new Regex(@"^(N[0-9]{2}E[0-9]{3})[A-Z]?\.jpg$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private sealed class FileMove
    {
        public readonly string From;
        public readonly string To;

        public FileMove(string from, string to)
        {
            From = from;
            To = to;
        }
    }

    private static Asset[] ReadManifest()
    {
        using (Stream manifest = Assembly.GetExecutingAssembly().GetManifestResourceStream("assets.json"))
            return (Asset[])new DataContractJsonSerializer(typeof(Asset[])).ReadObject(manifest);
    }

    public static void Verify(Action<string> log)
    {
        Asset[] assets = ReadManifest();
        using (var payload = File.OpenRead(Assembly.GetExecutingAssembly().Location))
        {
            FindPayload(payload, assets);
            foreach (Asset asset in assets)
            {
                CopyVerified(payload, Stream.Null, asset);
                log("Verified " + asset.Name);
            }
        }
    }

    public static void Run(SetupOptions options, Action<string> log)
    {
        using (var mutex = new Mutex(false, @"Global\UOAF.BmsTacviewTerrain.Install"))
        {
            bool acquired;
            try { acquired = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("Another copy of the installer is running.");
            try
            {
                Asset[] assets = ReadManifest();
                using (var payload = File.OpenRead(Assembly.GetExecutingAssembly().Location))
                {
                    FindPayload(payload, assets);
                    Install(payload, assets.Where(asset => Selected(asset, options)).ToArray(), options, log);
                }
            }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private static bool Selected(Asset asset, SetupOptions options)
    {
        switch (asset.Component)
        {
            case "charts": return options.Charts != ChartStyle.None;
            case "kotar": return options.Kotar;
            case "heightmap-list": return options.Heightmaps.Count > 0;
            default: return options.Heightmaps.Contains(asset.Component);
        }
    }

    private static void FindPayload(FileStream payload, Asset[] assets)
    {
        byte[] expected = Encoding.ASCII.GetBytes(Marker);
        long offset = payload.Length - expected.Length - assets.Sum(asset => asset.Size);
        if (offset <= 0)
            throw new InvalidDataException("The embedded terrain pack is incomplete.");
        payload.Seek(-expected.Length, SeekOrigin.End);
        byte[] found = new byte[expected.Length];
        if (payload.Read(found, 0, found.Length) != found.Length || !found.SequenceEqual(expected))
            throw new InvalidDataException("The embedded terrain pack is missing or incomplete.");
        foreach (Asset asset in assets)
        {
            asset.Offset = offset;
            offset += asset.Size;
        }
    }

    private static void CopyVerified(Stream source, Stream destination, Asset asset)
    {
        source.Position = asset.Offset;
        using (SHA256 sha = SHA256.Create())
        {
            byte[] buffer = new byte[1024 * 1024];
            long remaining = asset.Size;
            while (remaining > 0)
            {
                int count = source.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
                if (count == 0) throw new EndOfStreamException("Incomplete file: " + asset.Name);
                sha.TransformBlock(buffer, 0, count, buffer, 0);
                destination.Write(buffer, 0, count);
                remaining -= count;
            }
            sha.TransformFinalBlock(new byte[0], 0, 0);
            if (!String.Equals(Hex(sha.Hash), asset.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 did not match for " + asset.Name);
        }
    }

    private static string Hex(byte[] bytes)
    {
        return BitConverter.ToString(bytes).Replace("-", "");
    }

    private static string HashFile(string path)
    {
        using (var stream = File.OpenRead(path))
        using (SHA256 sha = SHA256.Create())
            return Hex(sha.ComputeHash(stream));
    }

    private static void Install(Stream payload, Asset[] assets, SetupOptions options, Action<string> log)
    {
        string target = options.Target;
        if (options.UsesTacviewData) RequireTacviewClosed();
        string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (assets.Any(asset => asset.ExpandedSize > 0) && !File.Exists(tar))
            throw new FileNotFoundException("Windows tar.exe is required. Use an up-to-date Windows 10 or 11 installation.");
        long required = RequiredSpace(assets);
        if (new DriveInfo(Path.GetPathRoot(target)).AvailableFreeSpace < required)
            throw new IOException(String.Format("The selected components need {0:F2} GiB of free space on the destination drive.", required / 1073741824.0));

        EnsureDirectory(target);
        string work = Path.Combine(target, ".bms-terrain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string staging = Path.Combine(work, "staged");
            Directory.CreateDirectory(staging);
            foreach (Asset asset in assets)
            {
                log("Preparing " + asset.Name);
                StageAsset(payload, asset, tar, work, staging, options.Charts);
            }

            Asset list = assets.SingleOrDefault(asset => asset.Component == "heightmap-list");
            if (list != null) MergeHeightmapList(staging, options, list);

            Asset charts = assets.SingleOrDefault(asset => asset.TileCount > 0);
            log("Checking files at the destination…");
            Commit(staging, options, charts == null ? null : charts.Destination, log);
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (IOException) { log("Temporary files remain at " + work); }
            catch (UnauthorizedAccessException) { log("Temporary files remain at " + work); }
        }
    }

    private static long RequiredSpace(Asset[] assets)
    {
        long staged = 0;
        long peak = 0;
        foreach (Asset asset in assets)
        {
            staged += asset.ExpandedSize > 0 ? asset.ExpandedSize : asset.Size;
            peak = Math.Max(peak, staged + (asset.ExpandedSize > 0 ? asset.Size : 0));
        }
        return peak + DiskHeadroom;
    }

    private static void RequireTacviewClosed()
    {
        if (Process.GetProcessesByName("Tacview64").Length > 0 || Process.GetProcessesByName("Tacview").Length > 0)
            throw new IOException("Close Tacview and run the installer again.");
    }

    private static void StageAsset(Stream payload, Asset asset, string tar, string work, string staging, ChartStyle chartStyle)
    {
        string destination = Path.Combine(staging, asset.Destination.Replace('/', Path.DirectorySeparatorChar));
        if (asset.TileCount == 0 && asset.ExpandedSize == 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            using (var file = File.Create(destination)) CopyVerified(payload, file, asset);
            return;
        }

        string archive = Path.Combine(work, asset.Name);
        using (var file = File.Create(archive)) CopyVerified(payload, file, asset);
        string extractTo = asset.TileCount > 0 ? destination : Path.GetDirectoryName(destination);
        Directory.CreateDirectory(extractTo);
        var start = new ProcessStartInfo(tar, "-xf \"" + archive + "\"");
        start.WorkingDirectory = extractTo;
        start.UseShellExecute = false;
        start.CreateNoWindow = true;
        using (Process process = Process.Start(start))
        {
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidDataException("Windows tar could not extract " + asset.Name);
        }
        File.Delete(archive);
        if (asset.TileCount > 0)
        {
            string[] entries = Directory.GetFileSystemEntries(destination);
            if (entries.Length != asset.TileCount ||
                entries.Any(path => !File.Exists(path) || !AdaptiveTile.IsMatch(Path.GetFileName(path))))
                throw new InvalidDataException("Unexpected chart files in " + asset.Name);
            SetChartStyle(destination, entries, chartStyle);
        }
        else if (new FileInfo(destination).Length != asset.ExpandedSize)
            throw new InvalidDataException("The extracted size did not match for " + asset.Name);
    }

    private static void SetChartStyle(string directory, string[] tiles, ChartStyle style)
    {
        string suffix;
        // The upstream variants use the same JPEG bytes with a Tacview mode suffix.
        switch (style)
        {
            case ChartStyle.Full: suffix = ""; break;
            case ChartStyle.Transparent: suffix = "T"; break;
            case ChartStyle.AdaptiveBlackAndWhite: suffix = "B"; break;
            case ChartStyle.Adaptive: return;
            default: throw new ArgumentException("Select a chart style before extracting chart tiles.");
        }
        foreach (string tile in tiles)
        {
            string coordinate = Path.GetFileName(tile).Substring(0, 7);
            File.Move(tile, Path.Combine(directory, coordinate + suffix + ".jpg"));
        }
    }

    private static XmlDocument ReadHeightmapList(string path)
    {
        var doc = new XmlDocument { XmlResolver = null };
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using (var reader = XmlReader.Create(path, settings)) doc.Load(reader);
        return doc;
    }

    private static void MergeHeightmapList(string staging, SetupOptions options, Asset list)
    {
        string staged = Path.Combine(staging, list.Destination.Replace('/', Path.DirectorySeparatorChar));
        string current = Path.Combine(options.Target, list.Destination.Replace('/', Path.DirectorySeparatorChar));
        var upstream = ReadHeightmapList(staged);
        XmlDocument output;
        if (File.Exists(current))
        {
            EnsureDirectory(Path.GetDirectoryName(current));
            RejectReparsePoint(current);
            output = ReadHeightmapList(current);
        }
        else
        {
            output = new XmlDocument { XmlResolver = null };
            output.AppendChild(output.CreateElement("Resources")).AppendChild(output.CreateElement("CustomHeightmapList"));
        }
        XmlNode maps = output.SelectSingleNode("/Resources/CustomHeightmapList");
        if (maps == null) throw new InvalidDataException("Unexpected heightmap definition in " + current);
        foreach (string theater in SetupOptions.Theaters.Where(options.Heightmaps.Contains))
        {
            string key = "CustomHeightmap[@Id='BMS." + theater + "']";
            XmlNode definition = upstream.SelectSingleNode("/Resources/CustomHeightmapList/" + key);
            if (definition == null) throw new InvalidDataException("The terrain pack has no definition for " + theater);
            XmlNode previous = maps.SelectSingleNode(key);
            if (previous == null) maps.AppendChild(output.ImportNode(definition, true));
            else maps.ReplaceChild(output.ImportNode(definition, true), previous);
        }
        var format = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using (var writer = XmlWriter.Create(staged, format)) output.Save(writer);
    }

    private static void Commit(string staging, SetupOptions options, string charts, Action<string> log)
    {
        string target = options.Target;
        string backup = Path.Combine(target, "Backups", "BMS-Terrain-" +
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "Z-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var replaced = new List<FileMove>();
        var installed = new List<FileMove>();
        if (charts != null)
        {
            string chartRelative = charts.Replace('/', Path.DirectorySeparatorChar);
            string chartFolder = Path.Combine(target, chartRelative);
            EnsureDirectory(chartFolder);
            var chartCoordinates = new HashSet<string>(
                Directory.GetFiles(Path.Combine(staging, chartRelative))
                    .Select(path => Path.GetFileName(path).Substring(0, 7)), StringComparer.OrdinalIgnoreCase);
            foreach (string path in Directory.GetFiles(chartFolder))
            {
                string name = Path.GetFileName(path);
                Match match = PreviousTile.Match(name);
                if (match.Success && !File.Exists(Path.Combine(staging, chartRelative, name)) &&
                    chartCoordinates.Contains(match.Groups[1].Value))
                    replaced.Add(new FileMove(path, Path.Combine(backup, chartRelative, name)));
            }
        }

        foreach (string source in Directory.GetFiles(staging, "*", SearchOption.AllDirectories))
        {
            string relative = source.Substring(staging.Length + 1);
            string destination = Path.Combine(target, relative);
            EnsureDirectory(Path.GetDirectoryName(destination));
            if (Directory.Exists(destination)) throw new IOException("A directory blocks " + destination);
            if (File.Exists(destination))
            {
                RejectReparsePoint(destination);
                if (new FileInfo(source).Length == new FileInfo(destination).Length &&
                    HashFile(source) == HashFile(destination))
                    continue;
                replaced.Add(new FileMove(destination, Path.Combine(backup, relative)));
            }
            installed.Add(new FileMove(source, destination));
        }
        if (replaced.Count == 0 && installed.Count == 0)
        {
            log("Selected components are already up to date.");
            return;
        }

        if (options.UsesTacviewData) RequireTacviewClosed();
        log("Backing up and installing the selected files…");
        EnsureDirectory(backup);
        var completed = new Stack<FileMove>();
        try
        {
            foreach (FileMove move in replaced.Concat(installed))
            {
                RejectReparsePoint(move.From);
                EnsureDirectory(Path.GetDirectoryName(move.To));
                File.Move(move.From, move.To);
                completed.Push(move);
            }
            File.WriteAllLines(Path.Combine(backup, "installed-files.txt"),
                installed.Select(move => move.To.Substring(target.Length + 1)).OrderBy(path => path));
        }
        catch (Exception)
        {
            while (completed.Count > 0)
            {
                FileMove move = completed.Pop();
                try { File.Move(move.To, move.From); }
                catch (Exception e) { log("Could not restore " + move.From + ". " + e.Message); }
            }
            log("Backup folder: " + backup);
            throw;
        }
        log("Backup and list of installed files: " + backup);
    }

    private static void EnsureDirectory(string path)
    {
        string parent = Path.GetDirectoryName(path);
        if (!String.IsNullOrEmpty(parent)) EnsureDirectory(parent);
        Directory.CreateDirectory(path);
        RejectReparsePoint(path);
    }

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("A junction or symbolic link blocks the installer at " + path);
    }
}
