using System.Collections.Generic;
using System.IO;
using System.Linq;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    /// <summary>Phase 2: turning plug-ins on and off (markers for .gha, LoadProtection for .rhp).</summary>
    public class ToggleTests
    {
        const string Guid = "b4ccbe74-6300-7895-10af-b24d0e7b14ae";
        static string Protection(int rhino) => RhpRecord.ProtectionKey(rhino, Guid);

        static MachineHost Host(TempTree t, params int[] running) =>
            new MachineHost(t.Paths, t.Registry, t.FileVersion, () => running, new ProfileStore(Path.Combine(t.Dir, "p.json")),
                t.Registry, null, Path.Combine(t.Dir, "data"));

        [Fact]
        public void Turning_a_package_off_marks_every_gha_and_turning_it_on_removes_the_markers()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string dir = t.Package(9, "Bowerbird", "2.12.0", @"net48\Bowerbird.gha", @"net8.0\Bowerbird.gha");
                t.Active(9, "Bowerbird", "2.12.0");
                MachineHost host = Host(t);
                PluginEntry e = host.Scan().Entries.Single();

                ApplyReport off = host.Apply(new[] { new StagedChange(e, 9, false) });

                Assert.Single(off.Done);
                Assert.True(File.Exists(Path.Combine(dir, @"net48\Bowerbird.no9")));
                Assert.True(FileOps.IsOwnMarker(Path.Combine(dir, @"net8.0\Bowerbird.no9")));
                e = host.Scan().Entries.Single();
                Assert.Equal(PluginState.Off, e.States[9]);

                host.Apply(new[] { new StagedChange(e, 9, true) });
                Assert.Empty(Directory.GetFiles(dir, "*.no9", SearchOption.AllDirectories));
                Assert.Equal(PluginState.On, host.Scan().Entries.Single().States[9]);
            }
        }

        [Fact]
        public void A_shared_libraries_plugin_is_switched_per_rhino_with_that_rhinos_marker()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                string gha = t.Library(@"Elk\Elk.gha");
                MachineHost host = Host(t);
                PluginEntry e = host.Scan().Entries.Single();

                host.Apply(new[] { new StagedChange(e, 7, false) });

                Assert.True(File.Exists(Path.ChangeExtension(gha, ".no6")));
                Assert.False(File.Exists(Path.ChangeExtension(gha, ".no9")));
                e = host.Scan().Entries.Single();
                Assert.Equal(PluginState.Off, e.States[7]);
                Assert.Equal(PluginState.On, e.States[9]);
            }
        }

        [Fact]
        public void An_rhp_is_turned_off_with_load_protection_2_in_hkcu_and_back_on_by_removing_it()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string rhp = t.Write(@"Program Files\Vendor\Tool.rhp", "");
                t.Rhp(RegHive.CurrentUser, 9, Guid, "Tool", rhp);
                MachineHost host = Host(t);
                PluginEntry e = host.Scan().Entries.Single();
                Assert.Equal(PluginState.On, e.States[9]);

                host.Apply(new[] { new StagedChange(e, 9, false) });

                Assert.Equal("2", t.Registry.Value(RegHive.CurrentUser, Protection(9), "LoadProtection"));
                Assert.True(File.Exists(rhp));
                e = host.Scan().Entries.Single();
                Assert.Equal(PluginState.Off, e.States[9]);

                host.Apply(new[] { new StagedChange(e, 9, true) });
                Assert.Null(t.Registry.Value(RegHive.CurrentUser, Protection(9), "LoadProtection"));
                Assert.Equal(PluginState.On, host.Scan().Entries.Single().States[9]);
            }
        }

        [Fact]
        public void Rhp_changes_wait_while_that_rhino_runs_but_markers_do_not()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string rhp = t.Write(@"Program Files\Vendor\Tool.rhp", "");
                t.Rhp(RegHive.CurrentUser, 9, Guid, "Tool", rhp);
                string gha = t.Library(@"Elk\Elk.gha");
                MachineHost host = Host(t, 9);
                List<PluginEntry> entries = host.Scan().Entries;

                ApplyReport report = host.Apply(entries.Select(e => new StagedChange(e, 9, false)).ToList());

                Assert.Equal(new[] { "Elk (Rhino 9)" }, report.Done);
                Assert.Contains(report.Skipped, s => s.StartsWith("Tool (Rhino 9):") && s.Contains("running"));
                Assert.Null(t.Registry.Value(RegHive.CurrentUser, Protection(9), "LoadProtection"));
                Assert.True(File.Exists(Path.ChangeExtension(gha, ".no9")));
            }
        }

        [Fact]
        public void A_package_with_gha_and_rhp_is_partly_off_when_only_one_part_is_off()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string dir = t.Package(9, "Tunny", "1.5.3", "Tunny.gha", "Tunny.rhp");
                t.Active(9, "Tunny", "1.5.3");
                t.Rhp(RegHive.CurrentUser, 9, Guid, "Tunny", Path.Combine(dir, "Tunny.rhp"), directoryInstall: 1);
                t.Registry.Set(RegHive.CurrentUser, Protection(9), ("LoadProtection", "2"));

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal(PluginState.Partial, e.States[9]);
                Assert.Equal("2", e.Rhps.Single().LoadProtection);
            }
        }

        [Fact]
        public void An_update_that_brought_a_package_back_on_is_flagged()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string old = t.Package(9, "Heron", "0.5.1", "Heron.gha");
                t.Write(Path.Combine(old, "Heron.no9"), FileOps.MarkerSignature);
                t.Package(9, "Heron", "0.5.2", "Heron.gha");
                t.Active(9, "Heron", "0.5.2");

                PluginEntry e = t.Scan().Entries.Single();

                Assert.Equal(PluginState.On, e.States[9]);
                Assert.Equal(new[] { 9 }, e.OffBeforeUpdate);
            }
        }

        [Fact]
        public void Markers_from_other_tools_are_reported_before_they_are_deleted()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string gha = t.Library(@"Elk\Elk.gha");
                t.Write(Path.ChangeExtension(gha, ".no9"), "");
                MachineHost host = Host(t);
                PluginEntry e = host.Scan().Entries.Single();

                IReadOnlyList<string> foreign = host.Planner.ForeignMarkers(new StagedChange(e, 9, true));

                Assert.Equal(new[] { Path.ChangeExtension(gha, ".no9") }, foreign);
            }
        }

        [Fact]
        public void Path_guard_allows_only_markers_next_to_an_existing_gha()
        {
            using (var t = new TempTree())
            {
                string gha = t.Write(@"Program Files\Vendor\Tool.gha", "");
                string big = t.Write(@"Program Files\Vendor\Big.gha", "");
                t.Write(Path.ChangeExtension(big, ".no9"), new string('x', 5000));

                Assert.Null(PathGuard.Check(new FileOp(OpKind.CreateMarker, Path.ChangeExtension(gha, ".no9"))));
                Assert.Null(PathGuard.Check(new FileOp(OpKind.Delete, Path.ChangeExtension(gha, ".no6"))));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.Delete, gha)));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.CreateMarker, Path.Combine(t.Dir, @"Program Files\Vendor\Other.no9"))));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.Delete, Path.ChangeExtension(big, ".no9"))));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.Rename, gha, gha + ".disabled")));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.SetLoadProtection, Protection(9), "2")));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.CreateMarker, @"Vendor\Tool.no9")));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.CreateMarker,
                    Path.Combine(t.Dir, @"Program Files\Vendor\..\Vendor\Tool.no9"))));
            }
        }

        [Fact]
        public void Elevated_apply_refuses_lines_the_guard_rejects()
        {
            using (var t = new TempTree())
            {
                string gha = t.Write(@"ProgramData\Vendor\Tool.gha", "");
                string ops = OpsFile.NewPath(t.Dir);
                var list = new List<FileOp>
                {
                    new FileOp(OpKind.CreateMarker, Path.ChangeExtension(gha, ".no9")),
                    new FileOp(OpKind.Delete, gha),
                };
                OpsFile.Write(ops, list);

                Assert.Equal(0, ElevatedApply.Run(ops, Path.Combine(t.Dir, "backup")));
                OpResult[] results = OpsFile.ReadResults(OpsFile.ResultPathFor(ops), list);

                Assert.True(results[0].Success);
                Assert.False(results[1].Success);
                Assert.True(File.Exists(gha));
                Assert.True(File.Exists(Path.ChangeExtension(gha, ".no9")));
            }
        }
    }
}
