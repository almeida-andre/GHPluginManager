using System.IO;
using System.Linq;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    /// <summary>
    /// Plug-ins made only of .ghuser / .ghpy: no marker stops them (proven for .ghpy on Rhino 9.1), so off renames them
    /// to X.ghpy.disabled. In Libraries that counts for every Rhino.
    /// </summary>
    public class UserObjectTests
    {
        static MachineHost Host(TempTree t) =>
            new MachineHost(t.Paths, t.Registry, t.FileVersion, () => new int[0], new ProfileStore(Path.Combine(t.Dir, "p.json")),
                t.Registry, null, Path.Combine(t.Dir, "data"));

        [Fact]
        public void Libraries_objects_are_renamed_once_for_all_rhinos_and_back()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                string ghpy = t.Library(@"docofossor0904\Docofossor_0904.ghpy");
                string ghuser = t.Library(@"docofossor0904\extra\Dig.ghuser");
                MachineHost host = Host(t);
                PluginEntry e = host.Scan().Entries.Single();
                Assert.True(e.SwitchesAllRhinos);
                Assert.True(e.CanToggle(7) && e.CanToggle(9));
                Assert.Empty(e.Notes);

                ApplyReport off = host.Apply(new[] { new StagedChange(e, 7, false), new StagedChange(e, 9, false) });

                Assert.Equal(2, off.Done.Count);
                Assert.False(File.Exists(ghpy));
                Assert.True(File.Exists(ghpy + ".disabled"));
                Assert.True(File.Exists(ghuser + ".disabled"));
                e = host.Scan().Entries.Single();
                Assert.Equal(PluginState.Off, e.States[7]);
                Assert.Equal(PluginState.Off, e.States[9]);
                Assert.Equal(new[] { ghpy, ghuser }.OrderBy(f => f), e.ObjectFiles.OrderBy(f => f));

                host.Apply(new[] { new StagedChange(e, 9, true) });
                Assert.True(File.Exists(ghpy));
                Assert.False(File.Exists(ghuser + ".disabled"));
                Assert.Equal(PluginState.On, host.Scan().Entries.Single().States[7]);
            }
        }

        [Fact]
        public void A_shared_folder_switches_all_rhinos_but_a_package_only_its_own()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                t.Library(@"bowl\Bowl.ghuser");
                t.Package(9, "Stripper", "1.5.0", "Stripper.ghpy");
                t.Active(9, "Stripper", "1.5.0");
                ScanResult scan = Host(t).Scan();
                PluginEntry bowl = scan.Entries.Single(e => e.Name == "bowl");
                PluginEntry stripper = scan.Entries.Single(e => e.Name == "Stripper");

                Assert.True(bowl.SwitchesAllRhinos);
                Assert.Equal(new[] { 7, 9 }, bowl.Rhinos);
                Assert.False(stripper.SwitchesAllRhinos);
                Assert.True(stripper.CanToggle(9));
                Assert.Single(stripper.ObjectFiles);
            }
        }

        [Fact]
        public void A_mixed_plugin_gets_its_markers_and_its_objects_renamed()
        {
            using (var t = new TempTree())
            {
                t.Rhino(7, "7.38.0.0");
                t.Rhino(9, "9.1.0.0");
                string gha = t.Library(@"Pufferfish\Pufferfish.gha");
                string ghuser = t.Library(@"Pufferfish\UserObjects\Tween.ghuser");
                string pkgGha = t.Package(9, "Mixed", "1.0.0", "Mixed.gha", "Extra.ghpy");
                t.Active(9, "Mixed", "1.0.0");
                MachineHost host = Host(t);
                ScanResult scan = host.Scan();
                PluginEntry lib = scan.Entries.Single(e => e.Name == "Pufferfish");
                PluginEntry pkg = scan.Entries.Single(e => e.Name == "Mixed");
                Assert.Equal(PluginKinds.Gha | PluginKinds.Objects, lib.Kinds);
                Assert.True(lib.SwitchesAllRhinos);
                Assert.False(pkg.SwitchesAllRhinos);

                // Only the gha marked in Rhino 9: partly off there (the object still loads).
                File.WriteAllText(Path.ChangeExtension(gha, ".no9"), "x");
                Assert.Equal(PluginState.Partial, host.Scan().Entries.Single(e => e.Name == "Pufferfish").States[9]);
                File.Delete(Path.ChangeExtension(gha, ".no9"));

                host.Apply(new[] { new StagedChange(lib, 7, false), new StagedChange(lib, 9, false), new StagedChange(pkg, 9, false) });

                Assert.True(File.Exists(Path.ChangeExtension(gha, ".no6")));
                Assert.True(File.Exists(Path.ChangeExtension(gha, ".no9")));
                Assert.True(File.Exists(ghuser + ".disabled"));
                Assert.True(File.Exists(Path.Combine(pkgGha, "Extra.ghpy.disabled")));
                Assert.True(File.Exists(Path.Combine(pkgGha, "Mixed.no9")));
                scan = host.Scan();
                Assert.Equal(PluginState.Off, scan.Entries.Single(e => e.Name == "Pufferfish").States[7]);
                Assert.Equal(PluginState.Off, scan.Entries.Single(e => e.Name == "Mixed").States[9]);
            }
        }

        [Fact]
        public void Path_guard_allows_only_the_disabled_rename_of_a_user_object()
        {
            using (var t = new TempTree())
            {
                string ghpy = t.Library(@"d\D.ghpy");
                string gha = t.Library(@"g\G.gha");
                Assert.Null(PathGuard.Check(new FileOp(OpKind.Rename, ghpy, ghpy + ".disabled")));
                Assert.Null(PathGuard.Check(new FileOp(OpKind.Rename, ghpy + ".disabled", ghpy)));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.Rename, gha, gha + ".disabled")));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.Rename, ghpy, Path.Combine(t.Dir, "elsewhere.ghpy.disabled"))));
                Assert.NotNull(PathGuard.Check(new FileOp(OpKind.Rename, ghpy, ghpy + ".bak")));
            }
        }
    }
}
