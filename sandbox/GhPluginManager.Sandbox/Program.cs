using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Grid.GhPluginManager.Core;
using Grid.GhPluginManager.UI;

namespace Grid.GhPluginManager.Sandbox
{
    /// <summary>
    /// Runs the GH Plug-in Manager window on a fake computer (<see cref="FakeMachine"/>, under %TEMP%).
    ///   no arguments          opens the window in the first scenario (close it to exit)
    ///   --scenario NAME       opens it in that scenario
    ///   --snapshot FOLDER     saves FOLDER\NAME.png for every scenario and exits; look at them to check the layout
    ///   --real FOLDER         saves pictures of this computer's real plug-ins (read only)
    /// </summary>
    public static class Program
    {
        static readonly string Trees = Path.Combine(Path.GetTempPath(), "Grid.GhPluginManager-sandbox-trees");

        static readonly Scenario[] Scenarios =
        {
            new Scenario("window", m => m.Host(), (vm, w) => { }),

            new Scenario("rhino9-grasshopper", m => m.Host(), (vm, w) =>
            {
                vm.Rhinos.Single(c => c.Rhino == 9).IsChecked = true;
                vm.Kind = KindFilter.Gha;
            }),

            new Scenario("examples-first", m => m.Host(), (vm, w) =>
            {
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Examples);
                vm.Sort.Execute("Examples");
            }),

            new Scenario("attention", m => m.Host(running: new[] { 9 }), (vm, w) =>
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Attention)),

            new Scenario("off", m => m.Host(), (vm, w) =>
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Off)),

            new Scenario("rhino-everything", m => m.Host(), (vm, w) =>
            {
                vm.Kind = KindFilter.Rhp;
                vm.OriginOption = vm.OriginOptions.Single(o => o.Value == OriginFilter.All);
            }),

            new Scenario("search-yak", m => m.Host(), (vm, w) =>
            {
                vm.OriginOption = vm.OriginOptions.Single(o => o.Value == OriginFilter.Yak);
                vm.Search = "tunny";
            }),

            new Scenario("empty-search", m => m.Host(), (vm, w) => vm.Search = "nothing like this"),

            new Scenario("pending", m => m.Host(), (vm, w) =>
            {
                Stage(vm, "Heron", 9, true);
                Stage(vm, "LandArchTools", 9, false);
                Stage(vm, "Human", 7, false);
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Pending);
            }),

            // Rhino 9 is running: the .rhp change waits, the marker is written.
            new Scenario("not-applied", m => m.Host(running: new[] { 9 }), (vm, w) =>
            {
                vm.Confirm = _ => true; // the window would ask before deleting Heron's marker (not this app's)
                Stage(vm, "LandArchTools", 9, false);
                Stage(vm, "Heron", 9, true);
                vm.Apply.Execute(null);
            }),

            new Scenario("updates", m => m.Host(), (vm, w) =>
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Updates)),

            new Scenario("last-session", m => m.LastSession().Host(), (vm, w) =>
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Attention)),

            // Two saved profiles; "Teaching" is loaded: its two differences are staged (nothing written).
            new Scenario("profiles", m => m.Host(), (vm, w) =>
            {
                vm.ShowProfiles = true;
                vm.ProfileName = "As installed";
                vm.SaveProfile.Execute(null);
                Stage(vm, "Heron", 9, true);
                Stage(vm, "Human", 7, false);
                vm.ProfileName = "Teaching";
                vm.SaveProfile.Execute(null);
                vm.Discard.Execute(null);
                vm.SelectedProfile = vm.Profiles.Single(p => p.Name == "Teaching");
                vm.StageSelectedProfile();
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Pending);
            }),

            // Three rows selected (Ctrl click), then one Rhino 9 switch clicked: all three are staged off there.
            new Scenario("batch", m => m.Host(), (vm, w) =>
            {
                var names = new[] { "Ankylosaurus", "GridTools", "Ladybug.Grasshopper" };
                var rows = vm.Shown.Cast<PluginRow>().Where(r => names.Contains(r.Name)).ToList();
                // Show the window (off screen) first: a list selects only items it has made.
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = -20000;
                w.Top = -20000;
                w.ShowActivated = false;
                w.Show();
                w.UpdateLayout();
                foreach (PluginRow r in rows)
                    w.List.SelectedItems.Add(r);
                vm.CellClicked(rows[0], 9);
            }),

            // bowlbuilder (only .ghuser, in Libraries): one click stages Rhino 7 and 9 together.
            new Scenario("objects", m => m.Host(), (vm, w) =>
            {
                vm.Rows.First(r => r.Name == "bowlbuilder180524").Click(9);
                vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Pending);
            }),

            new Scenario("narrow", m => m.Host(), (vm, w) =>
            {
                w.Width = w.MinWidth;
                w.Height = w.MinHeight;
            }),
        };

        static void Stage(MainViewModel vm, string name, int rhino, bool on) =>
            vm.Rows.First(r => r.Name == name && r.Entry.States.ContainsKey(rhino)).Stage(rhino, on);

        [STAThread]
        public static int Main(string[] args)
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                int snap = Array.IndexOf(args, "--snapshot");
                if (snap >= 0)
                {
                    string folder = Path.GetFullPath(snap + 1 < args.Length ? args[snap + 1] : "snapshots");
                    Directory.CreateDirectory(folder);
                    foreach (Scenario s in Scenarios)
                    {
                        string file = Path.Combine(folder, s.Name + ".png");
                        Snapshot(Open(s), file);
                        Console.WriteLine("ok " + file);
                    }
                    return 0;
                }
                int real = Array.IndexOf(args, "--real");
                if (real >= 0)
                {
                    string folder = Path.GetFullPath(real + 1 < args.Length ? args[real + 1] : "snapshots");
                    Directory.CreateDirectory(folder);
                    var vm = new MainViewModel(MachineHost.ForThisMachine());
                    Snapshot(new MainWindow(vm), Path.Combine(folder, "real.png"));
                    vm = new MainViewModel(MachineHost.ForThisMachine());
                    var window = new MainWindow(vm);
                    vm.StateOption = vm.StateOptions.Single(o => o.Value == StateFilter.Examples);
                    vm.Sort.Execute("Examples");
                    Snapshot(window, Path.Combine(folder, "real-examples.png"));
                    Console.WriteLine("ok " + folder);
                    return 0;
                }
                int pick = Array.IndexOf(args, "--scenario");
                string name = pick >= 0 && pick + 1 < args.Length ? args[pick + 1] : Scenarios[0].Name;
                Scenario scenario = Scenarios.FirstOrDefault(s => s.Name == name)
                    ?? throw new ArgumentException("No scenario named " + name);
                Window open = Open(scenario);
                open.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                open.ShowDialog();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                app.Shutdown();
            }
        }

        static MainWindow Open(Scenario scenario)
        {
            var machine = new FakeMachine(Path.Combine(Trees, scenario.Name));
            var vm = new MainViewModel(scenario.Host(machine));
            var window = new MainWindow(vm);
            scenario.Prepare(vm, window);
            return window;
        }

        /// <summary>PNG of the whole window (shadow margin included) on white, drawn off screen.</summary>
        static void Snapshot(Window window, string file)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -20000;
            window.Top = -20000;
            window.ShowActivated = false;
            window.Show();
            window.UpdateLayout();
            int w = (int)Math.Ceiling(window.ActualWidth);
            int h = (int)Math.Ceiling(window.ActualHeight);

            var background = new DrawingVisual();
            using (DrawingContext dc = background.RenderOpen())
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(background);
            bitmap.Render((Visual)window.Content);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (FileStream fs = File.Create(file))
                encoder.Save(fs);
            window.Close();
        }

        sealed class Scenario
        {
            public Scenario(string name, Func<FakeMachine, MachineHost> host, Action<MainViewModel, MainWindow> prepare)
            {
                Name = name;
                Host = host;
                Prepare = prepare;
            }

            public string Name { get; }
            public Func<FakeMachine, MachineHost> Host { get; }
            public Action<MainViewModel, MainWindow> Prepare { get; }
        }
    }
}
