using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            FreeConsole();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupWindow());
            return 0;
        }

        try
        {
            if (args.SequenceEqual(new[] { "--help" }) || args.SequenceEqual(new[] { "-h" }))
            {
                ShowHelp();
                return 0;
            }
            if (args.SequenceEqual(new[] { "--verify" }))
            {
                Installer.Verify(Console.WriteLine);
                return 0;
            }

            SetupOptions options = SetupOptions.Parse(args);
            Console.WriteLine("Falcon BMS: " + (options.BmsDirectory ?? "not detected"));
            Console.WriteLine("Tacview data: " + options.Target);
            Console.WriteLine("Chart style: " + SetupWindow.ChartLabel(options.Charts));
            Console.WriteLine("Heightmaps: " + (options.Heightmaps.Count == 0 ? "none" :
                String.Join(", ", SetupOptions.Theaters.Where(options.Heightmaps.Contains))));
            Console.WriteLine("KOTAR overlay: " + (options.Kotar ? "yes" : "no"));
            if (options.DryRun) return 0;

            Installer.Run(options, Console.WriteLine);
            Console.WriteLine("Installation complete. In Tacview, choose Options > Terrain > Falcon BMS.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(ErrorMessage(error));
            return 1;
        }
    }

    internal static string ErrorMessage(Exception error)
    {
        string message = error.Message;
        if (error is UnauthorizedAccessException)
            message += Environment.NewLine + "Run as administrator if this folder requires elevated access.";
        return message;
    }

    private static void ShowHelp()
    {
        Console.WriteLine("Falcon BMS 4.38 terrain pack for Tacview");
        Console.WriteLine("Run without arguments to open the graphical installer.");
        Console.WriteLine("Command-line options run headless. The default installs all components.");
        Console.WriteLine();
        Console.WriteLine("  --headless, --quiet           Install with command-line output and no prompts");
        Console.WriteLine("  --chart-style STYLE           adaptive, adaptive-bw, full, transparent, or none");
        Console.WriteLine("  --heightmaps MAPS             KTO,HTO,BTO,ITO, or all, auto, none");
        Console.WriteLine("  --kotar / --no-kotar          Include or skip the KOTAR overlay");
        Console.WriteLine("  --bms-dir PATH                Override Falcon BMS detection");
        Console.WriteLine("  --target PATH                 Tacview data root (default: %ProgramData%\\Tacview)");
        Console.WriteLine("  --dry-run                     Print the selected components and paths");
        Console.WriteLine("  --verify                      Verify the embedded asset checksums");
        Console.WriteLine("  --help                        Show this help");
    }
}
