using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using Grid.GhPluginManager.Core;
using Grid.GhPluginManager.UI;

namespace Grid.GhPluginManager.App
{
    /// <summary>
    /// GRID GH Plug-in Manager, a desktop app (runs without Rhino).
    ///   (no arguments)              opens the window
    ///   --scan-report FILE          writes what it finds to FILE (tab-separated, opens in Excel) and exits; changes nothing
    ///   --apply OPSFILE             (started by the app with "runas") creates or deletes the .noN markers listed in
    ///                               OPSFILE, each checked by PathGuard, and writes the results next to it
    /// </summary>
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                string ops = Arg(args, "--apply");
                if (ops != null)
                    return ElevatedApply.Run(Path.GetFullPath(ops),
                        Path.Combine(AppPaths.BackupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-admin"));
                string report = Arg(args, "--scan-report");
                if (report != null)
                    return ScanReport(report);
            }
            catch (Exception ex)
            {
                LogError(ex);
                Console.Error.WriteLine(ex.Message);
                return 1;
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) =>
            {
                LogError(e.Exception);
                MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message + "\n\nDetails were saved to "
                    + AppPaths.ErrorLogFile, "GH Plug-in Manager", MessageBoxButton.OK, MessageBoxImage.Error);
                e.Handled = true;
            };
            var window = new MainWindow(new MainViewModel(MachineHost.ForThisMachine(new ProcessElevator())));
            return app.Run(window);
        }

        static int ScanReport(string file)
        {
            ScanResult scan = MachineHost.ForThisMachine().Scan();
            var sb = new StringBuilder();
            foreach (RhinoInstall i in scan.Installs)
                sb.AppendLine("RHINO\t" + i.Major + "\t" + i.Version + "\t" + i.InstallDir + "\tmarker " + i.MarkerExtension);
            foreach (PluginRoot r in scan.Roots)
                sb.AppendLine("ROOT\t" + r.Label + "\t" + string.Join(" ", r.Rhinos) + "\t" + r.Path);
            sb.AppendLine("Name\tType\tOrigin\tVersion\tRhino\tState\tLoads\tGHA\tRHP\tExamples\tExamplesFolder\tYakName\tGuid\tDuplicate\tNotes\tLocation");
            foreach (PluginEntry e in scan.Entries)
                sb.AppendLine(string.Join("\t", new[]
                {
                    e.Name, e.KindLabel, e.Origin.ToString(), e.Version, e.RhinoLabel, e.StateLabel, e.LoadModeLabel,
                    e.GhaFiles.Count.ToString(), e.Rhps.Count.ToString(), e.Examples.Label, e.Examples.OpenFolder,
                    e.YakName, e.Guid, string.Join(" | ", e.Duplicates), string.Join(" | ", e.Notes), e.Location,
                }.Select(Cell)));
            foreach (string problem in scan.Problems)
                sb.AppendLine("PROBLEM\t" + Cell(problem));
            File.WriteAllText(Path.GetFullPath(file), sb.ToString(), new UTF8Encoding(true));
            return 0;
        }

        /// <summary>One cell: tabs and line breaks would break the columns.</summary>
        static string Cell(string text) => (text ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");

        static string Arg(string[] args, string name)
        {
            int i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static void LogError(Exception ex)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LocalData);
                File.AppendAllText(AppPaths.ErrorLogFile,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine + ex + Environment.NewLine + Environment.NewLine);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
