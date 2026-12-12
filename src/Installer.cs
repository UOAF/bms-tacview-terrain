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

[DataContract]
internal sealed class Asset
{
    [DataMember(Name = "name")] public string Name { get; set; }
    [DataMember(Name = "size")] public long Size { get; set; }
    [DataMember(Name = "sha256")] public string Sha256 { get; set; }
    [DataMember(Name = "destination")] public string Destination { get; set; }
    [DataMember(Name = "expandedSize")] public long ExpandedSize { get; set; }
    [DataMember(Name = "tileCount")] public int TileCount { get; set; }
}

internal static class Installer
{
    private const string Marker = "UOAFBMS1";
    private const long FreeSpaceRequired = 11L * 1024 * 1024 * 1024;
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

    private static int Main(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        bool pause = !quiet && args.Length == 0 && !Console.IsInputRedirected;
        try
        {
            if (args.SequenceEqual(new[] { "--help" }))
            {
                Console.WriteLine("Usage: BMS-Tacview-Terrain.exe [--help | --verify | --quiet [--target <Tacview data root>]]");
                return 0;
            }

            var assembly = Assembly.GetExecutingAssembly();
            Asset[] assets;
            using (Stream manifest = assembly.GetManifestResourceStream("assets.json"))
                assets = (Asset[])new DataContractJsonSerializer(typeof(Asset[])).ReadObject(manifest);
            using (var payload = File.OpenRead(assembly.Location))
            {
                FindPayload(payload, assets);
                if (args.SequenceEqual(new[] { "--verify" }))
                {
                    foreach (Asset asset in assets)
                    {
                        CopyVerified(payload, Stream.Null, asset);
                        Console.WriteLine("Verified " + asset.Name);
                    }
                    return 0;
                }

                string commonTarget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Tacview");
                string userTarget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tacview");
                string target = commonTarget;
                if (args.Length == 3 && args[0] == "--quiet" && args[1] == "--target")
                    target = args[2];
                else if (args.Length != 0 && !args.SequenceEqual(new[] { "--quiet" }))
                    throw new ArgumentException("Invalid options. Run with --help.");
                target = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar);
                if (target.Length <= Path.GetPathRoot(target + Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar).Length)
                    throw new ArgumentException("Select a Tacview data folder inside the drive.");
                bool liveTarget = String.Equals(target, commonTarget, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(target, userTarget, StringComparison.OrdinalIgnoreCase);

                if (!quiet)
                {
                    Console.WriteLine("Falcon BMS 4.38 terrain pack for Tacview");
                    Console.WriteLine();
                    Console.WriteLine("Install to: " + target);
                    Console.WriteLine("Includes color adaptive charts, four heightmaps, and the KOTAR overlay.");
                    Console.WriteLine("Requires Tacview 1.9.5 or newer (64-bit) and 11 GiB of free disk space.");
                    Console.WriteLine("32 GB of RAM is recommended for all four active heightmaps.");
                    Console.WriteLine("Close Tacview before continuing. Replaced files will be backed up.");
                    Console.WriteLine();
                    Console.Write("Type Y and press Enter to install: ");
                    if (!String.Equals(Console.ReadLine(), "y", StringComparison.OrdinalIgnoreCase))
                    {
                        pause = false;
                        return 0;
                    }
                }

                using (var mutex = new Mutex(false, @"Global\UOAF.BmsTacviewTerrain.Install"))
                {
                    bool acquired;
                    try { acquired = mutex.WaitOne(0); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("Another copy of the installer is running.");
                    try { Install(payload, assets, target, liveTarget); }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            Console.WriteLine();
            Console.WriteLine("Installation complete. Open a BMS replay in Tacview.");
            Console.WriteLine("Choose Options > Terrain > Falcon BMS.");
            Console.WriteLine("Under Terrain Display Mode, choose 3D and enable Custom textures.");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Installation failed. " + e.Message);
            if (e is UnauthorizedAccessException)
                Console.Error.WriteLine("You may need to run the installer as administrator for this folder.");
            return 1;
        }
        finally
        {
            if (pause)
            {
                Console.WriteLine();
                Console.Write("Press Enter to close.");
                Console.ReadLine();
            }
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
        payload.Position = offset;
    }

    private static void CopyVerified(Stream source, Stream destination, Asset asset)
    {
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

    private static void Install(Stream payload, Asset[] assets, string target, bool liveTarget)
    {
        if (liveTarget) RequireTacviewClosed();
        string tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar))
            throw new FileNotFoundException("Windows tar.exe is required. Use an up-to-date Windows 10 or 11 installation.");
        if (new DriveInfo(Path.GetPathRoot(target)).AvailableFreeSpace < FreeSpaceRequired)
            throw new IOException("The destination drive needs at least 11 GiB of free space.");

        EnsureDirectory(target);
        string work = Path.Combine(target, ".bms-terrain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string staging = Path.Combine(work, "staged");
            Directory.CreateDirectory(staging);
            foreach (Asset asset in assets)
            {
                Console.WriteLine("Preparing " + asset.Name);
                StageAsset(payload, asset, tar, work, staging);
            }

            string charts = assets.Single(asset => asset.TileCount > 0).Destination;
            if (liveTarget) RequireTacviewClosed();
            Commit(staging, target, charts);
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (IOException) { Console.WriteLine("Temporary files remain at " + work); }
            catch (UnauthorizedAccessException) { Console.WriteLine("Temporary files remain at " + work); }
        }
    }

    private static void RequireTacviewClosed()
    {
        if (Process.GetProcessesByName("Tacview64").Length > 0 || Process.GetProcessesByName("Tacview").Length > 0)
            throw new IOException("Close Tacview and run the installer again.");
    }

    private static void StageAsset(Stream payload, Asset asset, string tar, string work, string staging)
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
        }
        else if (new FileInfo(destination).Length != asset.ExpandedSize)
            throw new InvalidDataException("The extracted size did not match for " + asset.Name);
    }

    private static void Commit(string staging, string target, string charts)
    {
        string backup = Path.Combine(target, "Backups", "BMS-Terrain-" +
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "Z-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var replaced = new List<FileMove>();
        var installed = new List<FileMove>();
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
            Console.WriteLine("All files are already up to date.");
            return;
        }

        EnsureDirectory(backup);
        File.WriteAllLines(Path.Combine(backup, "installed-files.txt"),
            installed.Select(move => move.To.Substring(target.Length + 1)).OrderBy(path => path));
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
        }
        catch (Exception)
        {
            while (completed.Count > 0)
            {
                FileMove move = completed.Pop();
                try { File.Move(move.To, move.From); }
                catch (Exception e) { Console.Error.WriteLine("Could not restore " + move.From + ". " + e.Message); }
            }
            Console.Error.WriteLine("Backup folder: " + backup);
            throw;
        }
        Console.WriteLine("Backup and list of installed files: " + backup);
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
