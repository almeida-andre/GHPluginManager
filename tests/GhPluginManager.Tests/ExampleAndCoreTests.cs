using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    public class ExampleFinderTests
    {
        [Fact]
        public void Finds_example_folders_and_files_and_opens_the_shallowest_folder()
        {
            using (var t = new TempTree())
            {
                string root = Path.Combine(t.Dir, "Tunny");
                t.Write(Path.Combine(root, @"Examples\Grasshopper\Optimization\a.gh"), "");
                t.Write(Path.Combine(root, @"Examples\Grasshopper\b.ghx"), "");
                t.Write(Path.Combine(root, @"Examples\Python\c.py"), "");
                t.Write(Path.Combine(root, @"doc\Tutorials\model.3dm"), "");
                t.Write(Path.Combine(root, @"node_modules\x\demo.gh"), "");
                t.Write(Path.Combine(root, "Tunny.gha"), "");

                ExampleSet ex = ExampleFinder.Find(root);

                Assert.Equal(Path.Combine(root, "Examples"), ex.OpenFolder);
                Assert.Equal(3, ex.Files.Count);
                Assert.Equal(2, ex.Folders.Count);
                Assert.Equal("3 files", ex.Label);
            }
        }

        [Fact]
        public void Example_files_without_an_examples_folder_open_their_own_folder()
        {
            using (var t = new TempTree())
            {
                string root = Path.Combine(t.Dir, "LINK");
                t.Write(Path.Combine(root, @"files\Dashboard.gh"), "");

                ExampleSet ex = ExampleFinder.Find(root);

                Assert.Equal(Path.Combine(root, "files"), ex.OpenFolder);
                Assert.Equal("1 file", ex.Label);
            }
        }

        [Fact]
        public void Nothing_found_is_none_and_the_depth_is_limited()
        {
            using (var t = new TempTree())
            {
                string root = Path.Combine(t.Dir, "Deep");
                t.Write(Path.Combine(root, @"a\b\c\d.gh"), "");
                t.Write(Path.Combine(root, "Deep.gha"), "");

                Assert.False(ExampleFinder.Find(Path.Combine(t.Dir, "nowhere")).Any);
                Assert.False(ExampleFinder.Find(root, maxDepth: 2).Any);
                Assert.True(ExampleFinder.Find(root, maxDepth: 3).Any);
            }
        }

        [Fact]
        public void The_scan_finds_examples_of_a_package_but_never_searches_libraries_itself()
        {
            using (var t = new TempTree())
            {
                t.Rhino(9, "9.1.0.0");
                string dir = t.Package(9, "Weaverbird", "0.9.0", "Weaverbird.gha", @"Examples\wb.gh");
                t.Active(9, "Weaverbird", "0.9.0");
                t.Library("Loose.gha");
                t.Library(@"samples\demo.gh");

                var entries = t.Scan().Entries;

                Assert.Equal(Path.Combine(dir, "Examples"), entries.Single(e => e.Name == "Weaverbird").Examples.OpenFolder);
                Assert.False(entries.Single(e => e.Name == "Loose").Examples.Any);
            }
        }
    }

    public class CoreTests
    {
        [Fact]
        public void Text_filter_needs_every_word() =>
            Assert.True(TextFilter.Matches("lady grass", "Ladybug.Grasshopper", null) && !TextFilter.Matches("honey", "Ladybug"));

        [Fact]
        public void Name_key_ignores_years_case_and_punctuation() =>
            Assert.Equal(NameKey.For("Pufferfish 3.0"), NameKey.For("pufferfish3-0"));

        [Fact]
        public void Atomic_file_replaces_in_one_step()
        {
            using (var t = new TempTree())
            {
                string file = t.Write("a.json", "old");
                string temp = AtomicFile.TempFor(file);
                File.WriteAllText(temp, "new");
                AtomicFile.ReplaceWith(temp, file);
                Assert.Equal("new", File.ReadAllText(file));
                Assert.False(File.Exists(temp));
            }
        }

        [Fact]
        public void Ops_file_round_trips()
        {
            using (var t = new TempTree())
            {
                string path = OpsFile.NewPath(t.Dir);
                var ops = new List<FileOp>
                {
                    new FileOp(OpKind.Rename, @"C:\a\X.rhp", @"C:\a\X.rhp.disabled"), new FileOp(OpKind.Delete, @"C:\a\X.no9"),
                    new FileOp(OpKind.CreateMarker, @"C:\a\Y.no8"),
                };
                OpsFile.Write(path, ops);
                List<FileOp> back = OpsFile.Read(path);
                Assert.True(OpsFile.IsValidOpsPath(path));
                Assert.Equal(ops.Select(o => o.ToString()), back.Select(o => o.ToString()));
            }
        }

        static PluginEntry Entry(string key, PluginState s9) =>
            new PluginEntry { Key = key, Name = key, States = { [9] = s9 } };

        [Fact]
        public void Change_runner_sends_denied_operations_to_the_elevator_once()
        {
            using (var t = new TempTree())
            {
                var elevator = new FakeElevator();
                var runner = new ChangeRunner(elevator, new ChangeLog(Path.Combine(t.Dir, "changes.log")), Path.Combine(t.Dir, "backup"),
                    c => new[] { new FileOp(OpKind.Delete, c.Entry.Key) },
                    (op, backup) => op.Source.StartsWith("admin") ? OpResult.Denied(op) : OpResult.Ok(op));

                ApplyReport report = runner.Apply(new[]
                {
                    new StagedChange(Entry("user1", PluginState.Off), 9, true),
                    new StagedChange(Entry("admin1", PluginState.Off), 9, true),
                    new StagedChange(Entry("admin2", PluginState.On), 9, false),
                });

                Assert.Equal(1, elevator.Calls);
                Assert.Equal(3, report.Done.Count);
                Assert.Contains("admin1 (Rhino 9)", report.Done);
                Assert.True(File.Exists(Path.Combine(t.Dir, "changes.log")));
            }
        }

        [Fact]
        public void Profiles_compare_per_rhino_and_round_trip()
        {
            using (var t = new TempTree())
            {
                PluginEntry a = Entry("a", PluginState.On);
                PluginEntry b = Entry("b", PluginState.Off);
                Profile p = ProfileLogic.Capture("Light", new[] { new StagedChange(a, 9, false), new StagedChange(b, 9, false),
                    new StagedChange(Entry("gone", PluginState.On), 9, true) }, new DateTime(2026, 12, 10, 9, 0, 0));
                var store = new ProfileStore(Path.Combine(t.Dir, @"Roaming\profiles.json"));
                store.Save(new[] { p });
                store.Save(new[] { p });

                Profile back = store.Load().Single();
                ProfileDiff diff = ProfileLogic.Compare(back, new[] { a, b });

                Assert.Equal("3 plug-ins · Rhino 9 · 2026-12-10 09:00", back.Summary);
                Assert.Equal(2, diff.Matched);
                Assert.Equal(1, diff.NotInstalled);
                Assert.Equal("a", diff.Changes.Single().Entry.Key);
            }
        }

        sealed class FakeElevator : IElevator
        {
            public int Calls { get; private set; }

            public IReadOnlyList<OpResult> Run(IReadOnlyList<FileOp> ops)
            {
                Calls++;
                return ops.Select(OpResult.Ok).ToList();
            }
        }
    }
}
