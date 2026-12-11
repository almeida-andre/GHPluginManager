using System.IO;
using System.Linq;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    public class RhinoInstallTests
    {
        [Fact]
        public void Finds_installed_rhinos_and_ignores_a_key_that_points_at_another_version()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.24338.17001");
                t.Rhino(9, "9.1.26315.13001");
                // Rhino 8 uninstalled after 9: its key still points at Rhino 9's exe.
                t.Registry.Set(RegHive.LocalMachine, @"SOFTWARE\McNeel\Rhinoceros\8.0\Install",
                    ("ExePath", Path.Combine(t.RhinoDir(9), @"System\Rhino.exe")));

                var found = RhinoInstall.Find(t.Registry, t.FileVersion);

                Assert.Equal(new[] { 7, 9 }, found.Select(i => i.Major));
                Assert.Equal(Path.Combine(t.RhinoDir(9), "Plug-ins"), found[1].PluginsFolder);
                Assert.Equal(t.RhinoDir(9), found[1].InstallDir);
            }
        }

        [Fact]
        public void Skips_a_key_whose_exe_is_gone()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                File.Delete(Path.Combine(t.RhinoDir(7), @"System\Rhino.exe"));
                Assert.Empty(RhinoInstall.Find(t.Registry, t.FileVersion));
            }
        }

        [Theory]
        [InlineData(7, "7.38.1.1", ".no6")]
        [InlineData(8, "8.7.24138.1", ".no6")]
        [InlineData(8, "8.8.24170.1", ".no8")]
        [InlineData(8, "8.25.1.1", ".no8")]
        [InlineData(9, "9.1.26315.13001", ".no9")]
        public void Marker_extension_follows_the_rhino_version(int major, string version, string expected) =>
            Assert.Equal(expected, new RhinoInstall { Major = major, Version = version }.MarkerExtension);
    }

    public class YakTests
    {
        [Fact]
        public void Reads_the_active_version_and_the_manifest()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                t.Package(9, "raven", "2.2.10", "Raven.gha");
                t.Package(9, "raven", "2.4.35", @"net48\Raven.gha", @"net8.0\Raven.gha", @"net8.0\RavenPingu.Rhino.rhp");
                t.Active(9, "raven", "2.4.35");

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal("raven", e.Name);
                Assert.Equal("2.4.35", e.Version);
                Assert.Equal(PluginOrigin.Yak, e.Origin);
                Assert.Equal(PluginKinds.Gha | PluginKinds.Rhp, e.Kinds);
                Assert.Equal("ACME", e.Authors);
                Assert.Equal("https://acme.test", e.Url);
                Assert.Equal(2, e.GhaFiles.Count);
                Assert.Equal(new[] { 9 }, e.Rhinos);
                Assert.Contains(e.Notes, n => n.Contains("2.2.10"));
                Assert.Equal("yak:9:raven", e.Key);
            }
        }

        [Fact]
        public void Without_manifest_txt_the_newest_folder_is_active()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                t.Package(9, "Tool", "2.9.0", "Tool.gha");
                t.Package(9, "Tool", "2.10.0", "Tool.gha");

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal("2.10.0", e.Version);
                Assert.Contains(e.Notes, n => n.Contains("No manifest.txt"));
            }
        }

        [Fact]
        public void Markers_next_to_every_gha_turn_the_package_off_some_make_it_partial()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string a = t.Package(9, "A", "1.0", @"net48\A.gha", @"net8.0\A.gha");
                string b = t.Package(9, "B", "1.0", @"net48\B.gha", @"net8.0\B.gha");
                t.Write(Path.Combine(a, @"net48\A.no9"), "");
                t.Write(Path.Combine(a, @"net8.0\A.no9"), "");
                t.Write(Path.Combine(b, @"net8.0\B.no9"), "");
                t.Write(Path.Combine(b, @"net48\B.no6"), ""); // a Rhino 7 marker means nothing to Rhino 9

                var entries = t.Scan().Entries;

                Assert.Equal(PluginState.Off, entries.Single(e => e.Name == "A").States[9]);
                Assert.Equal(PluginState.Partial, entries.Single(e => e.Name == "B").States[9]);
                Assert.Equal(2, entries.Single(e => e.Name == "B").Markers.Count);
            }
        }

        [Fact]
        public void Lists_packages_with_only_user_objects_as_switchable_by_rename()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Package(7, "Stripper", "1.5.0", "Stripper.ghpy");
                t.Active(7, "Stripper", "1.5.0");

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal(PluginKinds.Objects, e.Kinds);
                Assert.Equal("GH objects", e.KindLabel);
                Assert.Empty(e.Notes);
                Assert.True(e.CanToggle(7));
                Assert.Equal("Stripper.ghpy", Path.GetFileName(e.ObjectFiles.Single()));
            }
        }

        [Fact]
        public void Parses_lists_blocks_quotes_and_a_guid_keyword()
        {
            YakManifest m = YakManifest.Parse(
                "---\nname: 'My Tool'\nversion: \"1.2.0\"\nauthors:\n  - Ann\n  - Bob\ndescription: |\n  First line\n  second line\nkeywords:\n- grasshopper\n- guid:0a6d7f2b-8b2e-4f3c-9d1a-2b3c4d5e6f70\nurl: https://x.test\n");

            Assert.Equal("My Tool", m.Name);
            Assert.Equal("1.2.0", m.Version);
            Assert.Equal(new[] { "Ann", "Bob" }, m.Authors);
            Assert.Equal("First line second line", m.Description);
            Assert.Equal("https://x.test", m.Url);
            Assert.Equal("0a6d7f2b-8b2e-4f3c-9d1a-2b3c4d5e6f70", m.Guid);
        }

        [Theory]
        [InlineData("2.10.0", "2.9.0", 1)]
        [InlineData("2.4.35", "2.4.35", 0)]
        [InlineData("0.9.1", "1.0", -1)]
        public void Versions_compare_by_number(string a, string b, int sign) =>
            Assert.Equal(sign, System.Math.Sign(VersionComparer.Instance.Compare(a, b)));
    }

    public class GhaTests
    {
        [Fact]
        public void Libraries_group_by_top_folder_and_every_rhino_reads_them()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                t.Library(@"Pufferfish3-0\Pufferfish.gha");
                t.Library(@"ladybug\a\LB1.gha");
                t.Library(@"ladybug\b\LB2.gha");
                t.Library(@"PeriodicSave.gha");
                t.Library(@"goat_64bit\goat.dll");

                var entries = t.Scan().Entries;

                Assert.Equal(new[] { "ladybug", "PeriodicSave", "Pufferfish" }, entries.Select(e => e.Name));
                Assert.All(entries, e => Assert.Equal(new[] { 7, 9 }, e.Rhinos));
                Assert.All(entries, e => Assert.Equal(PluginOrigin.Manual, e.Origin));
                Assert.Equal(2, entries.Single(e => e.Name == "ladybug").GhaFiles.Count);
                Assert.Null(entries.Single(e => e.Name == "PeriodicSave").Folder);
            }
        }

        [Fact]
        public void A_no6_marker_turns_it_off_in_rhino_7_only()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                t.Library(@"Elk\Elk.gha");
                t.Library(@"Elk\Elk.no6");

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal(PluginState.Off, e.States[7]);
                Assert.Equal(PluginState.On, e.States[9]);
                Assert.False(e.IsOn(7));
                Assert.Single(e.Markers);
            }
        }

        [Fact]
        public void Folders_with_only_user_objects_are_listed_for_information()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                t.Library(@"bowlbuilder\Bowl.ghuser");
                t.Library(@"samples\demo.ghx");

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal("bowlbuilder", e.Name);
                Assert.Equal(PluginKinds.Objects, e.Kinds);
            }
        }

        [Fact]
        public void Ghlink_targets_and_developer_folders_are_roots()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string linked = Path.Combine(t.Dir, @"Dev\MyPlugin\bin");
                t.Write(Path.Combine(linked, "MyPlugin.gha"), "");
                t.Library("MyPlugin.ghlink");
                File.WriteAllText(Path.Combine(t.Paths.LibrariesFolder, "MyPlugin.ghlink"), linked + "\r\n");
                t.Write(Path.Combine(t.Paths.LibrariesFolder, "Gone.ghlink"), Path.Combine(t.Dir, "nowhere"));
                string dev = Path.Combine(t.Dir, @"Dev\Other");
                t.Write(Path.Combine(dev, "Other.gha"), "");
                t.Write(t.Paths.KernelSettingsFile,
                    "<?xml version=\"1.0\"?><Archive><chunk><items><item name=\"Assemblies:Folders\" type_name=\"gh_string\">"
                    + dev + ";" + Path.Combine(t.Dir, "missing") + "</item></items></chunk></Archive>");

                ScanResult scan = t.Scan();

                PluginEntry link = scan.Entries.Single(e => e.Name == "MyPlugin");
                Assert.Equal(PluginSource.GhLink, link.Source);
                Assert.EndsWith("MyPlugin.ghlink", link.SourceFile);
                Assert.Equal(PluginSource.GhDeveloperFolder, scan.Entries.Single(e => e.Name == "Other").Source);
                Assert.Contains(scan.Problems, p => p.Contains("Gone.ghlink"));
                Assert.Contains(scan.Problems, p => p.Contains("missing"));
            }
        }

        [Fact]
        public void Same_gha_in_libraries_and_a_package_is_a_duplicate_for_that_rhino()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                t.Library(@"Human\Human.gha");
                t.Package(9, "Human", "1.3.1", "Human.gha");
                t.Active(9, "Human", "1.3.1");

                var entries = t.Scan().Entries;

                Assert.All(entries, e => Assert.Single(e.Duplicates));
                Assert.Contains("Rhino 9", entries[0].Duplicates[0]);
            }
        }
    }

    public class RhpTests
    {
        const string G1 = "b4ccbe74-6300-7895-10af-b24d0e7b14ae";
        const string G2 = "02bf604d-799c-4cc2-830e-8d72f21b14b7";

        [Fact]
        public void Hkcu_wins_over_hklm_and_relative_files_resolve_in_rhinos_plugins_folder()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                t.Write(Path.Combine(t.RhinoDir(9), @"Plug-ins\Commands.rhp"), "");
                t.Rhp(RegHive.LocalMachine, 9, G2, "Commands", "Commands.rhp", loadMode: 2, updateUrl: "http://www.updates.mcneel.com");
                t.Registry.Set(RegHive.CurrentUser, @"SOFTWARE\McNeel\Rhinoceros\9.0\Plug-Ins\" + G2, ("LoadMode", 1));

                RhpRecord r = RhpRegistryScanner.Scan(t.Registry, RhinoInstall.Find(t.Registry, t.FileVersion)[0]).Single();

                Assert.Equal(1, r.LoadMode);
                Assert.Equal("HKCU+HKLM", r.Hive);
                Assert.Equal(Path.Combine(t.RhinoDir(9), @"Plug-ins\Commands.rhp"), r.FileName);
                Assert.True(r.FileExists);
                PluginEntry e = t.Scan().Entries.Single();
                Assert.Equal(PluginOrigin.McNeel, e.Origin);
                Assert.Equal(@"Rhino 9 › Plug-ins\Commands.rhp", e.ShortLocation);
            }
        }

        [Fact]
        public void Origin_comes_from_where_the_file_is()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string mouse = t.Write(Path.Combine(t.RhinoDir(9), @"Plug-ins\3dxRhino.9.rhp"), "");
                string beam = t.Write(@"ProgramData\Beam\Beam.rhp", "");
                string rhi = t.Write(Path.Combine(t.Paths.RhiFolder(9), @"D5\D5.rhp"), "");
                string mine = t.Write(@"Users\me\dev\Mine.rhp", "");
                t.Rhp(RegHive.CurrentUser, 9, "11111111-0000-0000-0000-000000000001", "3DxRhino", mouse, updateUrl: "http://www.3dconnexion.com/support");
                t.Rhp(RegHive.CurrentUser, 9, "11111111-0000-0000-0000-000000000002", "Beam", beam);
                t.Rhp(RegHive.CurrentUser, 9, "11111111-0000-0000-0000-000000000003", "D5", rhi);
                t.Rhp(RegHive.CurrentUser, 9, "11111111-0000-0000-0000-000000000004", "Mine", mine);

                var byName = t.Scan().Entries.ToDictionary(e => e.Name, e => e.Origin);

                Assert.Equal(PluginOrigin.Installer, byName["3DxRhino"]);
                Assert.Equal(PluginOrigin.Installer, byName["Beam"]);
                Assert.Equal(PluginOrigin.Installer, byName["D5"]);
                Assert.Equal(PluginOrigin.Manual, byName["Mine"]);
            }
        }

        [Fact]
        public void A_missing_file_is_flagged()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                t.Rhp(RegHive.CurrentUser, 9, G2, "Gone", Path.Combine(t.Dir, "Gone.rhp"));
                t.Rhp(RegHive.CurrentUser, 9, G1, "NoFile", null);

                var entries = t.Scan().Entries;

                Assert.All(entries, e => Assert.Equal(PluginState.Missing, e.States[9]));
                Assert.Contains(entries.Single(e => e.Name == "NoFile").Notes, n => n.Contains("No file"));
            }
        }

        [Fact]
        public void A_package_rhp_joins_its_package_and_an_older_copy_is_noted()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                t.Package(9, "LandArchTools", "2.0.3", @"net7.0\LandArchTools.rhp");
                string dir = t.Package(9, "LandArchTools", "2.0.4", @"net48\LandArchTools.rhp", @"net7.0\LandArchTools.rhp");
                t.Active(9, "LandArchTools", "2.0.4");
                t.Package(9, "raven", "2.4.32", @"net10.0\RavenPingu.Rhino.rhp");
                t.Package(9, "raven", "2.4.35", @"net10.0\RavenPingu.Rhino.rhp", "Raven.gha");
                t.Active(9, "raven", "2.4.35");
                t.Rhp(RegHive.CurrentUser, 9, G1, "LandArchTools", Path.Combine(dir, @"net7.0\LandArchTools.rhp"), directoryInstall: 1);
                string old = Path.Combine(t.Paths.PackagesRoot, @"9.0\raven\2.4.32\net10.0\RavenPingu.Rhino.rhp");
                t.Rhp(RegHive.CurrentUser, 9, G2, "RavenPingu.Rhino", old, loadMode: 1, directoryInstall: 1);

                var entries = t.Scan().Entries;

                Assert.Equal(2, entries.Count);
                PluginEntry lat = entries.Single(e => e.Name == "LandArchTools");
                Assert.Equal(G1, lat.Guid);
                Assert.Equal("When needed", lat.LoadModeLabel);
                Assert.Equal(@"Packages 9.0 › LandArchTools\2.0.4", lat.ShortLocation);
                PluginEntry raven = entries.Single(e => e.Name == "raven");
                Assert.Equal("GH + Rhino", raven.KindLabel);
                Assert.Contains(raven.Notes, n => n.Contains("older copy"));
            }
        }

        [Fact]
        public void The_same_file_registered_for_two_rhinos_is_one_entry()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                string beam = t.Write(@"ProgramData\Beam\Beam.rhp", "");
                t.Rhp(RegHive.LocalMachine, 7, G1, "Beam", beam);
                t.Rhp(RegHive.LocalMachine, 9, G1, "Beam", beam);

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal(new[] { 7, 9 }, e.Rhinos);
                Assert.Equal("rhp:" + G1 + ":7,9", e.Key);
            }
        }
    }
}
