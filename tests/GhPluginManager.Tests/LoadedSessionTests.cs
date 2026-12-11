using System.Collections.Generic;
using System.IO;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    /// <summary>Phase 3b: what the load-check plug-in saw, put on the scanned plug-ins.</summary>
    public class LoadedSessionTests
    {
        const string When = "2026-12-10T18:02:00.0000000Z";

        static PluginEntry Gha(string name, string path, PluginState s9)
        {
            var e = new PluginEntry { Key = name, Name = name, Kinds = PluginKinds.Gha, States = { [9] = s9 } };
            e.GhaFiles.Add(path);
            return e;
        }

        static PluginEntry Rhp(string name, string guid, PluginState s9)
        {
            var e = new PluginEntry { Key = name, Name = name, Kinds = PluginKinds.Rhp, States = { [9] = s9 } };
            e.Rhps.Add(new RhpRecord { Guid = guid, Rhino = 9, Name = name });
            return e;
        }

        [Fact]
        public void Gha_is_loaded_when_its_path_is_in_the_list_and_on_but_missing_gets_a_note()
        {
            PluginEntry heron = Gha("Heron", @"C:\p\9.0\Heron\0.5.2\Heron.gha", PluginState.On);
            PluginEntry bio = Gha("Biomorpher", @"C:\p\9.0\Biomorpher\0.7.1\Biomorpher.gha", PluginState.On);
            var s = new LoadedSession
            {
                Major = 9, Captured = When, GhCaptured = When,
                Ghas = { new LoadedGha { Name = "Heron", Path = @"c:\P\9.0\Heron\0.5.2\HERON.gha" } },
            };

            LoadedSessions.Apply(new[] { heron, bio }, new Dictionary<int, LoadedSession> { [9] = s });

            Assert.True(heron.Loaded[9]);
            Assert.Empty(heron.Notes);
            Assert.False(bio.Loaded[9]);
            Assert.Contains(bio.Notes, n => n.Contains("did not load"));
        }

        [Fact]
        public void Without_a_grasshopper_session_gha_state_stays_unknown()
        {
            PluginEntry heron = Gha("Heron", @"C:\p\Heron.gha", PluginState.On);
            LoadedSessions.Apply(new[] { heron },
                new Dictionary<int, LoadedSession> { [9] = new LoadedSession { Major = 9, Captured = When } });
            Assert.Empty(heron.Loaded);
        }

        [Fact]
        public void Rhp_matches_by_guid_and_off_but_loaded_gets_a_note()
        {
            PluginEntry lat = Rhp("LandArchTools", "{0F3A5D6C-1111-2222-3333-444455556666}", PluginState.Off);
            var s = new LoadedSession
            {
                Major = 9, Captured = When,
                Rhps = { new LoadedRhp { Guid = "0f3a5d6c-1111-2222-3333-444455556666", Loaded = true } },
            };

            LoadedSessions.Apply(new[] { lat }, new Dictionary<int, LoadedSession> { [9] = s });

            Assert.True(lat.Loaded[9]);
            Assert.Contains(lat.Notes, n => n.Contains("although it is off"));
        }

        [Fact]
        public void The_load_check_hides_itself_and_its_report_round_trips()
        {
            Assert.True(LoadedSessions.IsLoadCheck(new PluginEntry { YakName = LoadedSession.PackageName }));
            Assert.True(LoadedSessions.IsLoadCheck(Rhp("x", "{" + LoadedSession.PlugInGuid.ToUpperInvariant() + "}", PluginState.On)));

            using (var t = new TempTree())
            {
                string file = LoadedSession.FileFor(Path.Combine(t.Dir, "loaded"), 9);
                new LoadedSession { Major = 9, Captured = When, Ghas = { new LoadedGha { Name = "A", Path = @"C:\a.gha" } } }.Write(file);
                Dictionary<int, LoadedSession> read = LoadedSessions.Read(Path.Combine(t.Dir, "loaded"), new[] { 7, 9 });
                Assert.Single(read);
                Assert.Equal(@"C:\a.gha", read[9].Ghas[0].Path);
                Assert.NotNull(read[9].CapturedTime);
            }
        }
    }
}
