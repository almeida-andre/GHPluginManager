using System.Collections.Generic;
using System.Linq;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    /// <summary>Profiles: what Save captures and what Load stages, per plug-in and Rhino version.</summary>
    public class ProfileTests
    {
        static PluginEntry Gha(string key, params (int Rhino, PluginState State)[] states)
        {
            var e = new PluginEntry { Key = key, Name = key, Kinds = PluginKinds.Gha };
            e.GhaFiles.Add(@"C:\p\" + key + ".gha");
            foreach (var s in states)
                e.States[s.Rhino] = s.State;
            return e;
        }

        [Fact]
        public void Save_takes_pending_changes_first_only_in_the_chosen_rhinos_and_skips_cells_that_cannot_switch()
        {
            PluginEntry heron = Gha("heron", (7, PluginState.On), (9, PluginState.Off));
            PluginEntry gone = Gha("gone", (9, PluginState.Missing));
            var pending = new Dictionary<(PluginEntry, int), bool> { [(heron, 9)] = true };

            List<StagedChange> states = ProfileLogic.ShownStates(new[] { heron, gone }, new[] { 9 },
                (e, r) => pending.TryGetValue((e, r), out bool on) ? on : (bool?)null).ToList();

            StagedChange only = Assert.Single(states);
            Assert.Same(heron, only.Entry);
            Assert.Equal(9, only.Rhino);
            Assert.True(only.TurnOn);
        }

        [Fact]
        public void Load_counts_differences_against_what_is_shown_and_keeps_unnamed_plugins_alone()
        {
            PluginEntry heron = Gha("heron", (9, PluginState.Off));
            PluginEntry human = Gha("human", (7, PluginState.On), (9, PluginState.On));
            PluginEntry elk = Gha("elk", (9, PluginState.On));
            var profile = new Profile
            {
                Name = "Teaching",
                Items =
                {
                    new ProfileItem { Key = "HERON", Rhino = 9, On = true },
                    new ProfileItem { Key = "human", Rhino = 7, On = false },
                    new ProfileItem { Key = "human", Rhino = 8, On = false },
                    new ProfileItem { Key = "removed", Rhino = 9, On = true },
                },
            };
            // Human 7 is already staged off: no difference left there.
            ProfileLoad load = ProfileLogic.Load(profile, new[] { heron, human, elk },
                (e, r) => e == human && r == 7 ? false : (bool?)null);

            Assert.Equal(1, load.Changed);
            Assert.Equal(2, load.NotInstalled);
            Assert.Equal(new[] { "heron:9:True" }, load.Wanted.Select(c => c.Entry.Key + ":" + c.Rhino + ":" + c.TurnOn));
            Assert.DoesNotContain(load.Wanted, c => c.Entry == elk);
        }

        [Fact]
        public void A_partly_off_plugin_saved_as_on_stays_partly_off()
        {
            PluginEntry bower = Gha("bowerbird", (9, PluginState.Partial));
            var profile = new Profile { Name = "x", Items = { new ProfileItem { Key = "bowerbird", Rhino = 9, On = true } } };
            ProfileLoad load = ProfileLogic.Load(profile, new[] { bower }, (e, r) => null);
            Assert.Equal(0, load.Changed);
            Assert.Empty(load.Wanted);
        }

        [Fact]
        public void Load_reports_cells_that_differ_but_cannot_switch()
        {
            PluginEntry gone = Gha("gone", (9, PluginState.Missing));
            var profile = new Profile { Name = "x", Items = { new ProfileItem { Key = "gone", Rhino = 9, On = false } } };
            ProfileLoad load = ProfileLogic.Load(profile, new[] { gone }, (e, r) => null);
            Assert.Equal(1, load.Locked);
            Assert.Empty(load.Wanted);
        }

        [Fact]
        public void Summary_counts_plugins_not_cells()
        {
            var p = new Profile
            {
                Name = "x", Saved = "2026-12-10 18:00",
                Items = { new ProfileItem { Key = "a", Rhino = 7 }, new ProfileItem { Key = "a", Rhino = 9 }, new ProfileItem { Key = "b", Rhino = 9 } },
            };
            Assert.Equal("2 plug-ins · Rhino 7 9 · 2026-12-10 18:00", p.Summary);
        }
    }
}
