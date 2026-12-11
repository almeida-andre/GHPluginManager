using System;
using System.Collections.Generic;
using System.IO;
using Grid.GhPluginManager.Core;
using Xunit;

namespace Grid.GhPluginManager.Tests
{
    /// <summary>Phase 3: newer versions on yak.rhino3d.com (no network: the server is a dictionary).</summary>
    public class YakUpdateTests
    {
        static readonly RhinoInstall Rhino9 = new RhinoInstall { Major = 9, Version = "9.1.26315.13001" };
        static readonly RhinoInstall Rhino7 = new RhinoInstall { Major = 7, Version = "7.38.24338.17001" };

        // Shape of the real answer (trimmed): GET https://yak.rhino3d.com/versions/Heron
        const string Heron = @"[
            {""authors"":""Brian Washburn"",""distributions"":[{""rhino_version"":""rh9_2"",""platform"":""win""}],""prerelease"":false,""version"":""0.7.0""},
            {""distributions"":[{""rhino_version"":""rh9_0"",""platform"":""mac""}],""prerelease"":false,""version"":""0.6.5""},
            {""distributions"":[{""rhino_version"":""rh8_12"",""platform"":""win""}],""prerelease"":true,""version"":""0.6.1-beta""},
            {""distributions"":[{""rhino_version"":""rh8_12"",""platform"":""win""}],""prerelease"":false,""version"":""0.6.0""},
            {""distributions"":[{""rhino_version"":""rh8_12"",""platform"":""win""}],""prerelease"":false,""version"":""0.5.2""},
            {""distributions"":[{""rhino_version"":""any"",""platform"":""win""}],""prerelease"":false,""version"":""0.4.5""}]";

        [Theory]
        [InlineData("any", 7, 38, true)]
        [InlineData("rh7_0", 9, 1, true)]
        [InlineData("rh8_12", 9, 1, true)]
        [InlineData("rh8_12", 8, 11, false)]
        [InlineData("rh8_12", 8, 25, true)]
        [InlineData("rh9_2", 9, 1, false)]
        [InlineData("rh8_0", 7, 38, false)]
        public void A_distribution_fits_an_older_major_or_this_major_up_to_its_minor(string dist, int major, int minor, bool fits) =>
            Assert.Equal(fits, YakUpdateChecker.FitsRhino(dist, major, minor));

        static YakUpdateChecker Checker(TempTree t, Dictionary<string, string> server, Func<DateTime> now = null) =>
            new YakUpdateChecker(Path.Combine(t.Dir, "yak-cache.json"), n => server.TryGetValue(n, out string j) ? j : null, now);

        [Fact]
        public void Offers_the_newest_windows_release_for_this_rhino_and_names_one_that_needs_a_newer_rhino()
        {
            using (var t = new TempTree())
            {
                YakUpdateChecker c = Checker(t, new Dictionary<string, string> { ["Heron"] = Heron });
                c.Refresh(new[] { "Heron" }, true);

                YakUpdate u9 = c.For("Heron", "0.5.2", Rhino9);
                Assert.Equal("0.6.0", u9.Newer);            // not the beta, not the mac-only 0.6.5
                Assert.Equal("0.7.0", u9.NeedsNewerRhino);  // rh9_2 > Rhino 9.1

                YakUpdate u7 = c.For("Heron", "0.4.5", Rhino7);
                Assert.Null(u7.Newer);                       // everything newer is rh8+
                Assert.Null(c.For("Heron", "0.6.0", Rhino9).Newer);
            }
        }

        [Fact]
        public void A_package_the_server_does_not_know_is_marked_and_never_offered()
        {
            using (var t = new TempTree())
            {
                YakUpdateChecker c = Checker(t, new Dictionary<string, string>());
                c.Refresh(new[] { "eto-gallery" }, true);

                YakUpdate u = c.For("eto-gallery", "0.1.0", Rhino9);
                Assert.True(u.NotOnServer);
                Assert.Null(u.Newer);
                Assert.Null(c.For("never-asked", "1.0", Rhino9));
            }
        }

        [Fact]
        public void Answers_are_kept_for_a_day_and_survive_a_restart()
        {
            using (var t = new TempTree())
            {
                DateTime now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
                int asked = 0;
                var server = new Dictionary<string, string> { ["Heron"] = Heron };
                Func<string, string> fetch = n => { asked++; return server[n]; };
                string cache = Path.Combine(t.Dir, "yak-cache.json");

                var c = new YakUpdateChecker(cache, fetch, () => now);
                c.Refresh(new[] { "Heron" }, false);
                c.Refresh(new[] { "Heron" }, false);
                Assert.Equal(1, asked);

                var again = new YakUpdateChecker(cache, fetch, () => now.AddHours(23));
                Assert.False(again.AnyStale(new[] { "Heron" }));
                Assert.Equal("0.6.0", again.For("Heron", "0.5.2", Rhino9).Newer);

                var later = new YakUpdateChecker(cache, fetch, () => now.AddHours(25));
                Assert.True(later.AnyStale(new[] { "Heron" }));
                later.Refresh(new[] { "Heron" }, false);
                Assert.Equal(2, asked);
            }
        }

        [Fact]
        public void A_network_error_is_reported_and_the_old_answer_stays()
        {
            using (var t = new TempTree())
            {
                string cache = Path.Combine(t.Dir, "yak-cache.json");
                new YakUpdateChecker(cache, n => Heron).Refresh(new[] { "Heron" }, true);

                var offline = new YakUpdateChecker(cache, n => throw new System.Net.WebException("offline"));
                List<string> failed = offline.Refresh(new[] { "Heron" }, true);

                Assert.Single(failed);
                Assert.Equal("0.6.0", offline.For("Heron", "0.5.2", Rhino9).Newer);
            }
        }
    }
}
