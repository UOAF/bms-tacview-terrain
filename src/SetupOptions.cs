using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text.RegularExpressions;
using Microsoft.Win32;

internal enum ChartStyle
{
    None, Full, Transparent, Adaptive, AdaptiveBlackAndWhite
}

internal sealed class SetupOptions
{
    public static readonly string[] Theaters = { "KTO", "HTO", "BTO", "ITO" };
    public static readonly string DefaultTarget = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Tacview");
    public static readonly string UserTarget = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tacview");

    public string BmsDirectory;
    public string Target = DefaultTarget;
    public ChartStyle Charts = ChartStyle.Adaptive;
    public readonly HashSet<string> Heightmaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public bool Kotar = true;
    public bool DryRun;

    public bool HasComponents
    {
        get { return Charts != ChartStyle.None || Heightmaps.Count != 0 || Kotar; }
    }

    public bool UsesTacviewData
    {
        get
        {
            return String.Equals(Target, DefaultTarget, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(Target, UserTarget, StringComparison.OrdinalIgnoreCase);
        }
    }

    public void Validate()
    {
        if (!HasComponents) throw new ArgumentException("Select at least one component to install.");
        if (!String.IsNullOrWhiteSpace(BmsDirectory))
        {
            BmsDirectory = Path.GetFullPath(BmsDirectory.Trim());
            if (!BmsInstall.IsValid(BmsDirectory))
                throw new ArgumentException("Choose the Falcon BMS folder that contains Bin and Data.");
        }
        if (String.IsNullOrWhiteSpace(Target))
            throw new ArgumentException("Enter the Tacview data directory.");
        string path = Path.GetFullPath(Target.Trim());
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path == Path.GetPathRoot(path))
            throw new ArgumentException("Choose a Tacview data folder inside a local drive.");
        Target = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!String.IsNullOrWhiteSpace(BmsDirectory))
        {
            string bmsRoot = BmsDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (String.Equals(Target, bmsRoot, StringComparison.OrdinalIgnoreCase) ||
                Target.StartsWith(bmsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a Tacview data folder outside the Falcon BMS installation.");
        }
    }

    public static SetupOptions Parse(string[] arguments)
    {
        var options = new SetupOptions();
        string maps = "all";
        for (int index = 0; index < arguments.Length; index++)
        {
            switch (arguments[index].ToLowerInvariant())
            {
                case "--headless":
                case "--quiet": break;
                case "--dry-run": options.DryRun = true; break;
                case "--target": options.Target = Value(arguments, ref index); break;
                case "--bms-dir": options.BmsDirectory = Value(arguments, ref index); break;
                case "--chart-style": options.Charts = ParseChart(Value(arguments, ref index)); break;
                case "--heightmaps": maps = Value(arguments, ref index); break;
                case "--kotar": options.Kotar = true; break;
                case "--no-kotar": options.Kotar = false; break;
                default: throw new ArgumentException("Unknown option: " + arguments[index] + ". Run with --help.");
            }
        }

        options.BmsDirectory = options.BmsDirectory ?? BmsInstall.Detect();
        if (String.Equals(maps, "auto", StringComparison.OrdinalIgnoreCase))
        {
            options.Heightmaps.UnionWith(BmsInstall.DetectTheaters(options.BmsDirectory));
        }
        else if (String.Equals(maps, "all", StringComparison.OrdinalIgnoreCase))
        {
            options.Heightmaps.UnionWith(Theaters);
        }
        else if (!String.Equals(maps, "none", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string item in maps.Split(','))
            {
                string code = item.Trim().ToUpperInvariant();
                if (!Theaters.Contains(code))
                    throw new ArgumentException("Unknown heightmap: " + item + ". Use KTO, HTO, BTO, ITO, all, auto, or none.");
                options.Heightmaps.Add(code);
            }
        }
        options.Validate();
        return options;
    }

    private static string Value(string[] arguments, ref int index)
    {
        string option = arguments[index];
        if (++index == arguments.Length || arguments[index].StartsWith("--", StringComparison.Ordinal) ||
            String.IsNullOrWhiteSpace(arguments[index]))
            throw new ArgumentException("Missing value for " + option + ".");
        return arguments[index];
    }

    private static ChartStyle ParseChart(string value)
    {
        switch (value.ToLowerInvariant())
        {
            case "none": return ChartStyle.None;
            case "full": return ChartStyle.Full;
            case "transparent": return ChartStyle.Transparent;
            case "adaptive": return ChartStyle.Adaptive;
            case "adaptive-bw": return ChartStyle.AdaptiveBlackAndWhite;
            default: throw new ArgumentException("Unknown chart style: " + value + ". Use full, transparent, adaptive, adaptive-bw, or none.");
        }
    }
}

internal static class BmsInstall
{
    private const string RegistryRoot = @"SOFTWARE\Benchmark Sims";
    private const string VersionKey = "Falcon BMS 4.38";

    public static string Detect()
    {
        var registered = new List<string>();
        var alternate = new List<string>();
        foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                try
                {
                    using (var root = RegistryKey.OpenBaseKey(hive, view))
                    using (var sims = root.OpenSubKey(RegistryRoot))
                    {
                        if (sims == null) continue;
                        foreach (string name in sims.GetSubKeyNames())
                        {
                            if (!name.StartsWith(VersionKey, StringComparison.OrdinalIgnoreCase)) continue;
                            using (RegistryKey entry = sims.OpenSubKey(name))
                            {
                                if (entry == null) continue;
                                var list = String.Equals(name, VersionKey, StringComparison.OrdinalIgnoreCase) ? registered : alternate;
                                list.Add(entry.GetValue("baseDir") as string);
                            }
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (SecurityException) { }
            }
        }

        string detected = registered.Select(Normalize).FirstOrDefault(IsValid);
        if (detected != null) return detected;
        var common = new List<string>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            string root = drive.RootDirectory.FullName;
            common.AddRange(new[] {
                Path.Combine(root, VersionKey), Path.Combine(root, "Games", VersionKey),
                Path.Combine(root, "Program Files", VersionKey), Path.Combine(root, "Program Files (x86)", VersionKey)
            });
        }
        return common.Concat(alternate).Select(Normalize).FirstOrDefault(IsValid);
    }

    private static string Normalize(string value)
    {
        if (String.IsNullOrWhiteSpace(value)) return null;
        try { return Path.GetFullPath(Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'))); }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (PathTooLongException) { return null; }
    }

    public static bool IsValid(string directory)
    {
        return !String.IsNullOrWhiteSpace(directory) &&
            File.Exists(Path.Combine(directory, @"Bin\x64\Falcon BMS.exe")) &&
            Directory.Exists(Path.Combine(directory, "Data"));
    }

    public static IEnumerable<string> DetectTheaters(string directory)
    {
        var maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "KTO" };
        if (!IsValid(directory)) return maps;
        try
        {
            var data = new DirectoryInfo(Path.Combine(directory, "Data"));
            var theaterDirs = data.EnumerateDirectories("Add-On*").ToList();
            var native = new DirectoryInfo(Path.Combine(data.FullName, "TerrData"));
            if (native.Exists) theaterDirs.AddRange(native.EnumerateDirectories());
            foreach (DirectoryInfo theater in theaterDirs)
            {
                if (Matches(theater.Name, "Hellas|Aegean|HTO")) maps.Add("HTO");
                if (Matches(theater.Name, "Balkans|BTO")) maps.Add("BTO");
                if (Matches(theater.Name, "Israel|ITO")) maps.Add("ITO");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return maps;
    }

    private static bool Matches(string directory, string names)
    {
        return Regex.IsMatch(directory, @"\b(" + names + @")\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
