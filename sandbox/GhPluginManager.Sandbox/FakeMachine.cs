using System;
using System.Collections.Generic;
using System.IO;
using Grid.GhPluginManager.Core;

namespace Grid.GhPluginManager.Sandbox
{
    /// <summary>
    /// A fake computer for the sandbox, under a temp folder: Rhino 7 and 9 installed (8 left behind in the registry),
    /// Yak packages for both, a Grasshopper Libraries folder, a .ghlink, markers, a duplicate, a missing .rhp and a
    /// fake registry. Nothing outside the temp folder is touched.
    /// </summary>
    public sealed class FakeMachine
    {
        readonly Dictionary<string, string> _versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public FakeMachine(string dir)
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
            Dir = dir;
            Paths = new PluginPaths
            {
                RhinoAppData = Path.Combine(dir, @"AppData\Roaming\McNeel\Rhinoceros"),
                GrasshopperFolder = Path.Combine(dir, @"AppData\Roaming\Grasshopper"),
                SystemFolders = new[] { Path.Combine(dir, "Program Files"), Path.Combine(dir, "ProgramData") },
            };
            Fill();
        }

        public string Dir { get; }
        public PluginPaths Paths { get; }
        public MemoryRegistry Registry { get; } = new MemoryRegistry();

        public MachineHost Host(IReadOnlyList<int> running = null) =>
            new MachineHost(Paths, Registry, f => _versions.TryGetValue(f, out string v) ? v : null,
                () => running ?? new int[0], new ProfileStore(Path.Combine(Dir, "profiles.json")), Registry, null,
                Path.Combine(Dir, "data"), Updates());

        /// <summary>
        /// The load check's report for Rhino 9: Grasshopper loaded every .gha except Biomorpher (as on the real
        /// machine, where it fails to load). Returns this machine, for use inside a scenario.
        /// </summary>
        public FakeMachine LastSession()
        {
            var ghas = new List<LoadedGha>();
            foreach (string root in new[] { Path.Combine(Paths.PackagesRoot, "9.0"), Paths.LibrariesFolder })
                foreach (string gha in Directory.GetFiles(root, "*.gha", SearchOption.AllDirectories))
                    if (Path.GetFileNameWithoutExtension(gha) != "Biomorpher")
                        ghas.Add(new LoadedGha { Name = Path.GetFileNameWithoutExtension(gha), Path = gha });
            string when = new DateTime(2026, 12, 10, 18, 2, 0, DateTimeKind.Utc).ToString("o");
            new LoadedSession { Major = 9, RhinoVersion = "9.1.26315.13001", Captured = when, GhCaptured = when, Ghas = ghas }
                .Write(LoadedSession.FileFor(Path.Combine(Dir, @"data\loaded"), 9));
            return this;
        }

        /// <summary>A package server that knows three packages; asked once up front, so the window never goes online.</summary>
        YakUpdateChecker Updates()
        {
            var server = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Heron"] = Releases(("0.6.0", "rh9_0"), ("0.5.3", "rh8_12"), ("0.5.2", "rh8_12")),
                ["Bowerbird"] = Releases(("2.13.0", "rh8_0"), ("2.12.0.0", "rh8_0"), ("2.8.0", "any")),
                ["Biomorpher"] = Releases(("0.7.1", "any")),
            };
            var checker = new YakUpdateChecker(Path.Combine(Dir, @"data\yak-cache.json"),
                name => server.TryGetValue(name, out string json) ? json : null, () => new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc));
            var names = new List<string>();
            foreach (string rhino in Directory.GetDirectories(Paths.PackagesRoot))
                foreach (string package in Directory.GetDirectories(rhino))
                    names.Add(Path.GetFileName(package));
            checker.Refresh(names, true);
            return checker;
        }

        static string Releases(params (string Version, string Rhino)[] releases)
        {
            var items = new List<string>();
            foreach (var r in releases)
                items.Add("{\"version\":\"" + r.Version + "\",\"prerelease\":false,\"distributions\":[{\"rhino_version\":\""
                          + r.Rhino + "\",\"platform\":\"win\"}]}");
            return "[" + string.Join(",", items) + "]";
        }

        string RhinoDir(int major) => Path.Combine(Dir, @"Program Files\Rhino " + major);

        void Fill()
        {
            Rhino(7, "7.38.24338.17001");
            Rhino(9, "9.1.26315.13001");
            // Rhino 8 was uninstalled: its key points at Rhino 9's exe and must not count.
            Registry.Set(RegHive.LocalMachine, @"SOFTWARE\McNeel\Rhinoceros\8.0\Install",
                ("ExePath", Path.Combine(RhinoDir(9), @"System\Rhino.exe")));

            // Yak packages
            Package(7, "Biomorpher", "0.7.1", "Biomorpher evolutionary design.", "John Harding", "Biomorpher.gha",
                @"Examples\01 Simple.gh", @"Examples\02 Box.gh", @"Examples\03 Facade.gh", @"Examples\04 Tower.gh");
            Package(9, "Biomorpher", "0.7.1", "Biomorpher evolutionary design.", "John Harding", "Biomorpher.gha",
                @"Examples\01 Simple.gh", @"Examples\02 Box.gh", @"Examples\03 Facade.gh", @"Examples\04 Tower.gh");
            Package(7, "Bowerbird", "2.8.0", "Paneling and unrolling tools.", "Jens Pilgaard", "Bowerbird.gha");
            Package(9, "Bowerbird", "2.12.0.0", "Paneling and unrolling tools.", "Jens Pilgaard", @"net48\Bowerbird.gha", @"net8.0\Bowerbird.gha");
            Package(9, "Heron", "0.5.2", "GIS data in Grasshopper.", "Brian Washburn", "Heron.gha", @"Samples\Heron basics.gh");
            Package(9, "LandArchTools", "2.0.4", "Tools for landscape architects.", "LandArchTools", @"net48\LandArchTools.rhp", @"net7.0\LandArchTools.rhp");
            Package(7, "LandArchTools", "1.22.3", "Tools for landscape architects.", "LandArchTools", "LandArchTools.rhp");
            Package(9, "LINK_Dashboards", "2.6.20368.25041", "Dashboards for Grasshopper.", "LINK Arkitektur", "LINK_EP.Dashboards.gha",
                @"Examples\LINK_Dashboard Examples.gh", @"Examples\UserStrings.gh");
            Package(9, "OpenNest", "2.96.0.0", "Nesting for laser cutting.", "Petras Vestartas", "OpenNest.gha", "opennest_commands.rhp");
            Package(9, "raven", "2.2.10", "AI assistant for Rhino and Grasshopper.", "Raven", @"net10.0\RavenPingu.Rhino.rhp");
            Package(9, "raven", "2.4.32", "AI assistant for Rhino and Grasshopper.", "Raven", @"net10.0\RavenPingu.Rhino.rhp");
            Package(9, "raven", "2.4.35", "AI assistant for Rhino and Grasshopper.", "Raven", @"net10.0\RavenPingu.Rhino.rhp", @"net10.0\Raven.gha");
            Package(7, "Stripper", "1.5.0", "Strips data from trees.", "Mathias Sønderskov", "Stripper.ghpy");
            Package(9, "Tunny", "1.5.3", "Optimization with Optuna.", "hrntsm", "Tunny.gha", "Tunny.RhinoPlugIn.rhp",
                @"Examples\Grasshopper\Optimization\attr_example.gh", @"Examples\Grasshopper\Optimization\constraint.gh",
                @"Examples\Grasshopper\Human-in-the-loop\facade.gh", @"Examples\Python\compare_sampler.py");
            Package(9, "Weaverbird", "0.9.0+1-yak-and-mac", "Mesh subdivision.", "Giulio Piacentino", "Weaverbird.gha",
                @"Examples\wb-catmull-clark.gh", @"Examples\wb-loop.gh", @"Examples\wb-frame.gh");
            Package(9, "Human", "1.3.1", "Display and text tools.", "Andrew Heumann", "Human.gha");
            // Turned off in Rhino 9 by a marker next to both framework copies; partly off for Bowerbird.
            Touch(Paths.PackagesRoot, @"9.0\Heron\0.5.2\Heron.no9");
            Touch(Paths.PackagesRoot, @"9.0\Bowerbird\2.12.0.0\net8.0\Bowerbird.no9");
            // Biomorpher was off in 0.7.0; the update to 0.7.1 came without the marker.
            Touch(Paths.PackagesRoot, @"9.0\Biomorpher\0.7.0\Biomorpher.gha");
            Touch(Paths.PackagesRoot, @"9.0\Biomorpher\0.7.0\Biomorpher.no9");

            // Grasshopper Libraries (every Rhino reads it)
            Library(@"Ankylosaurus\Ankylosaurus.gha", "1.1.0.3");
            Library(@"Ankylosaurus\Examples\Anky tutorial 01.gh");
            Library(@"Ankylosaurus\Examples\Anky tutorial 02.gh");
            Library(@"Elk\Elk2.gha", "1.0.0.0");
            Library(@"Elk\Elk2.no6");
            Library(@"Human\Human.gha", "0.8.1.3");
            Library(@"ladybug_grasshopper_dotnet\Ladybug.Grasshopper.gha", "1.0.0.1");
            Library(@"Octopus 0.4\Octopus.gha", "1.0.0.0");
            Library(@"Octopus 0.4\examples\octopus_simple.gh");
            Library(@"Octopus 0.4\examples\octopus_explicit.gh");
            Library(@"Pancake2810\Pancake.gha", "2.8.1.0");
            Library(@"Pufferfish3-0\Pufferfish.gha", "3.0.0.0");
            Library(@"bowlbuilder180524\BowlBuilder.ghuser");
            Library(@"WallaceiX_2.70_Rhino 7\WallaceiX.gha", "2.7.0.0");
            Library(@"WallaceiX_2.70_Rhino 7\WallaceiAnalytics.gha", "2.7.0.0");
            Library(@"WallaceiX_2.70_Rhino 7\WallaceiAnalytics.no6");
            Library("PeriodicSave.gha", "1.0.0.0");
            string dev = Path.Combine(Dir, @"Users\andre\source\GridTools\bin\Debug");
            Write(Path.Combine(dev, "GridTools.gha"));
            File.WriteAllText(Path.Combine(Paths.LibrariesFolder, "GridTools.ghlink"), dev + "\r\n");

            // Registered .rhp files
            string mcneel9 = Path.Combine(RhinoDir(9), "Plug-ins");
            Write(Path.Combine(mcneel9, "Commands.rhp"));
            Write(Path.Combine(mcneel9, "3dxRhino.9.rhp"));
            Write(Path.Combine(RhinoDir(7), @"Plug-ins\Commands.rhp"));
            Rhp(RegHive.LocalMachine, 9, "02bf604d-799c-4cc2-830e-8d72f21b14b7", "Commands", "Commands.rhp", 1, 0, "http://www.updates.mcneel.com");
            Rhp(RegHive.LocalMachine, 7, "02bf604d-799c-4cc2-830e-8d72f21b14b7", "Commands", Path.Combine(RhinoDir(7), @"Plug-ins\Commands.rhp"), 1, 0, "http://www.updates.mcneel.com");
            Rhp(RegHive.CurrentUser, 9, "378b31ed-0ced-41f1-b391-c2ee560d8328", "3DxRhino.9", "3dxRhino.9.rhp", 1, 0, "http://www.3dconnexion.com/support");
            string beam = Write(Path.Combine(Dir, @"ProgramData\Beam\App\net48\Rhino\Mks.Beam.RhinoBeam.dll"), "1.14.2.2");
            Rhp(RegHive.LocalMachine, 7, "7a1f5e2b-1c3d-4e5f-8a9b-0c1d2e3f4a5b", "MKS BEAM", beam, 1, 0, null);
            string d5 = Write(Path.Combine(Paths.RhiFolder(7), @"D5LiveSync\D5Conv.rhp"));
            Rhp(RegHive.CurrentUser, 7, "e0d5e210-02f6-4ee9-a2b0-1675e225d958", "D5 Live Sync for Rhino", d5, 1, 0, "https://www.d5render.com");
            // Turned off in Rhino 7's Options › Plug-ins.
            Registry.Set(RegHive.CurrentUser, RhpRecord.ProtectionKey(7, "e0d5e210-02f6-4ee9-a2b0-1675e225d958"), ("LoadProtection", "2"));
            string grc = Write(Path.Combine(Dir, @"Users\andre\OneDrive\GRC-PanelStudio\dist\GrcPanelStudio.rhp"), "0.1.0.0");
            Write(Path.Combine(Dir, @"Users\andre\OneDrive\GRC-PanelStudio\dist\samples\panel-grid.3dm"));
            Rhp(RegHive.CurrentUser, 9, "a4c0d2e7-3b9f-4e21-8f6a-5c1d7b2e9a30", "GrcPanelStudio", grc, 1, 0, "https://github.com/almeida-andre/GRC-PanelStudio/releases");
            Rhp(RegHive.CurrentUser, 9, "c0ffee00-0000-4000-8000-000000000001", "ConstraintsUI", Path.Combine(Dir, @"Users\andre\old\ConstraintsUI.rhp"), 2, 0, null);
            Rhp(RegHive.CurrentUser, 9, "b4ccbe74-6300-7895-10af-b24d0e7b14ae", "LandArchTools",
                Path.Combine(Paths.PackagesRoot, @"9.0\LandArchTools\2.0.4\net7.0\LandArchTools.rhp"), 2, 1, null);
            Rhp(RegHive.CurrentUser, 7, "b4ccbe74-6300-7895-10af-b24d0e7b14ae", "LandArchTools",
                Path.Combine(Paths.PackagesRoot, @"7.0\LandArchTools\1.22.3\LandArchTools.rhp"), 2, 1, null);
            Rhp(RegHive.CurrentUser, 9, "5f3a9e39-931e-4200-8555-0dd7b15d6d42", "RavenPingu.Rhino",
                Path.Combine(Paths.PackagesRoot, @"9.0\raven\2.4.32\net10.0\RavenPingu.Rhino.rhp"), 1, 1, null);
            Rhp(RegHive.CurrentUser, 9, "5679354d-cbc9-4c98-a195-80691e5ce201", "Tunny.RhinoPlugIn",
                Path.Combine(Paths.PackagesRoot, @"9.0\Tunny\1.5.3\Tunny.RhinoPlugIn.rhp"), 2, 1, "https://www.food4rhino.com/en/app/tunny");
        }

        void Rhino(int major, string version)
        {
            string exe = Write(Path.Combine(RhinoDir(major), @"System\Rhino.exe"), version);
            Registry.Set(RegHive.LocalMachine, @"SOFTWARE\McNeel\Rhinoceros\" + major + @".0\Install",
                ("ExePath", exe), ("InstallPath", RhinoDir(major) + "\\"), ("Version", version),
                ("Default Plug-ins Folder", Path.Combine(RhinoDir(major), "Plug-ins") + "\\"));
        }

        void Package(int rhino, string name, string version, string description, string author, params string[] files)
        {
            string pkg = Path.Combine(Paths.PackagesRoot, rhino + ".0", name);
            string dir = Path.Combine(pkg, version);
            Write(Path.Combine(dir, "manifest.yml"), null,
                "---\nname: " + name + "\nversion: " + version + "\nauthors:\n- " + author + "\ndescription: " + description
                + "\nurl: https://www.food4rhino.com/en/app/" + name.ToLowerInvariant() + "\n");
            foreach (string f in files)
                Write(Path.Combine(dir, f), f.EndsWith(".gha") || f.EndsWith(".rhp") ? version : null);
            File.WriteAllText(Path.Combine(pkg, "manifest.txt"), version + "\n");
        }

        void Library(string relative, string version = null) => Write(Path.Combine(Paths.LibrariesFolder, relative), version);

        void Touch(string root, string relative) => Write(Path.Combine(root, relative));

        void Rhp(RegHive hive, int rhino, string guid, string name, string file, int loadMode, int directoryInstall, string url)
        {
            string key = @"SOFTWARE\McNeel\Rhinoceros\" + rhino + @".0\Plug-Ins\" + guid;
            Registry.Set(hive, key, ("Name", name), ("LoadMode", loadMode), ("DirectoryInstall", directoryInstall), ("UpdateURL", url ?? ""));
            Registry.Set(hive, key + @"\PlugIn", ("FileName", file));
        }

        /// <summary>Writes an empty file (or the text); <paramref name="version"/> is what FileVersionInfo would say.</summary>
        string Write(string path, string version = null, string text = "")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text ?? "");
            if (version != null)
                _versions[path] = version;
            return path;
        }
    }
}
