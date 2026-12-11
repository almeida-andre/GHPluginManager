using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Grid.GhPluginManager.Core
{
    /// <summary>One version of a package on yak.rhino3d.com, with the Rhinos and platforms it was built for.</summary>
    [DataContract]
    public sealed class YakRelease
    {
        [DataMember(Name = "version", Order = 1)] public string Version { get; set; }
        [DataMember(Name = "prerelease", Order = 2)] public bool Prerelease { get; set; }
        [DataMember(Name = "distributions", Order = 3)] public List<YakDistribution> Distributions { get; set; } = new List<YakDistribution>();
    }

    [DataContract]
    public sealed class YakDistribution
    {
        /// <summary>"rh8_12" (Rhino 8.12 and later), "rh7_0", or "any".</summary>
        [DataMember(Name = "rhino_version", Order = 1)] public string RhinoVersion { get; set; }

        /// <summary>"win", "mac" or "any".</summary>
        [DataMember(Name = "platform", Order = 2)] public string Platform { get; set; }
    }

    [DataContract]
    sealed class YakCacheEntry
    {
        [DataMember(Order = 1)] public string Name { get; set; }

        /// <summary>When it was asked, "o" format (UTC).</summary>
        [DataMember(Order = 2)] public string Checked { get; set; }

        /// <summary>Empty when the server does not know the package.</summary>
        [DataMember(Order = 3)] public List<YakRelease> Releases { get; set; } = new List<YakRelease>();
    }

    [DataContract]
    sealed class YakCacheFile
    {
        [DataMember(Order = 1)] public int Version { get; set; } = 1;
        [DataMember(Order = 2)] public List<YakCacheEntry> Packages { get; set; } = new List<YakCacheEntry>();
    }

    /// <summary>What the server offers a package installed for one Rhino.</summary>
    public sealed class YakUpdate
    {
        public string Current { get; set; }

        /// <summary>The newest version this Rhino can install, when newer than <see cref="Current"/>; null otherwise.</summary>
        public string Newer { get; set; }

        /// <summary>The newest version of all, when it needs a newer Rhino than this one (for the tooltip).</summary>
        public string NeedsNewerRhino { get; set; }

        public bool NotOnServer { get; set; }
        public DateTime Checked { get; set; }
    }

    /// <summary>
    /// Asks yak.rhino3d.com (GET /versions/&lt;name&gt;, public, no account) which versions a package has, keeps the
    /// answers in a cache file for a day, and tells which installed packages have a newer version for their Rhino.
    /// Only package names are sent. Installing stays with Rhino's Package Manager.
    /// </summary>
    public sealed class YakUpdateChecker
    {
        public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

        readonly string _cacheFile;
        readonly Func<string, string> _fetch;
        readonly Func<DateTime> _now;
        readonly Dictionary<string, YakCacheEntry> _cache;
        readonly object _lock = new object();

        /// <param name="fetch">The JSON for a package name; null when the server does not know it. Throws on a network error.</param>
        public YakUpdateChecker(string cacheFile, Func<string, string> fetch, Func<DateTime> now = null)
        {
            _cacheFile = cacheFile;
            _fetch = fetch;
            _now = now ?? (() => DateTime.UtcNow);
            _cache = Load(cacheFile).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Some of these names were never asked, or were asked more than a day ago.</summary>
        public bool AnyStale(IEnumerable<string> names)
        {
            lock (_lock)
                return names.Any(n => !_cache.TryGetValue(n, out YakCacheEntry e) || IsStale(e));
        }

        bool IsStale(YakCacheEntry e) =>
            !DateTime.TryParse(e.Checked, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime t)
            || _now() - t > MaxAge;

        /// <summary>
        /// Asks the server about each name (only the stale ones unless <paramref name="force"/>), then saves the cache.
        /// Returns the names that could not be asked, with the reason.
        /// </summary>
        public List<string> Refresh(IEnumerable<string> names, bool force)
        {
            var failed = new List<string>();
            foreach (string name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                lock (_lock)
                    if (!force && _cache.TryGetValue(name, out YakCacheEntry e) && !IsStale(e))
                        continue;
                try
                {
                    string json = _fetch(name);
                    var entry = new YakCacheEntry
                    {
                        Name = name,
                        Checked = _now().ToString("o", CultureInfo.InvariantCulture),
                        Releases = json == null ? new List<YakRelease>() : Parse(json),
                    };
                    lock (_lock)
                        _cache[name] = entry;
                }
                catch (Exception ex) when (ex is WebException || ex is IOException || ex is SerializationException
                                           || ex is InvalidOperationException || ex is UriFormatException)
                {
                    failed.Add(name + ": " + ex.Message);
                }
            }
            Save();
            return failed;
        }

        /// <summary>What the cache knows for a package installed for this Rhino; null when it was never asked.</summary>
        public YakUpdate For(string name, string current, RhinoInstall install)
        {
            YakCacheEntry e;
            lock (_lock)
                if (string.IsNullOrEmpty(name) || !_cache.TryGetValue(name, out e))
                    return null;
            DateTime.TryParse(e.Checked, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime t);
            var update = new YakUpdate { Current = current, Checked = t, NotOnServer = e.Releases.Count == 0 };
            if (update.NotOnServer || current == null)
                return update;
            bool wantPre = current.Contains("-");
            List<YakRelease> offered = e.Releases.Where(r => wantPre || !r.Prerelease && !(r.Version ?? "").Contains("-"))
                .OrderByDescending(r => r.Version, VersionComparer.Instance).ToList();
            YakRelease fits = offered.FirstOrDefault(r => Fits(r, install));
            if (fits != null && VersionComparer.Instance.Compare(fits.Version, current) > 0)
                update.Newer = fits.Version;
            YakRelease newest = offered.FirstOrDefault(r => r.Distributions.Any(d => IsWindows(d.Platform)));
            if (newest != null && newest != fits && VersionComparer.Instance.Compare(newest.Version, current) > 0)
                update.NeedsNewerRhino = newest.Version;
            return update;
        }

        /// <summary>A Windows (or any-platform) build for this Rhino: "any", an older major, or this major up to its minor.</summary>
        public static bool Fits(YakRelease release, RhinoInstall install) =>
            release.Distributions.Any(d => IsWindows(d.Platform) && FitsRhino(d.RhinoVersion, install.Major, install.Minor));

        static bool IsWindows(string platform) =>
            string.IsNullOrEmpty(platform) || platform.Equals("win", StringComparison.OrdinalIgnoreCase)
                                           || platform.Equals("any", StringComparison.OrdinalIgnoreCase);

        public static bool FitsRhino(string rhinoVersion, int major, int minor)
        {
            if (string.IsNullOrEmpty(rhinoVersion) || rhinoVersion.Equals("any", StringComparison.OrdinalIgnoreCase))
                return true;
            string[] parts = rhinoVersion.TrimStart('r', 'h', 'R', 'H').Split('_');
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m))
                return false;
            int n = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : 0;
            return m < major || m == major && (minor < 0 || n <= minor);
        }

        public static List<YakRelease> Parse(string json)
        {
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return (List<YakRelease>)new DataContractJsonSerializer(typeof(List<YakRelease>)).ReadObject(ms)
                       ?? new List<YakRelease>();
        }

        static List<YakCacheEntry> Load(string file)
        {
            try
            {
                if (file == null || !File.Exists(file))
                    return new List<YakCacheEntry>();
                using (FileStream fs = File.OpenRead(file))
                    return ((YakCacheFile)new DataContractJsonSerializer(typeof(YakCacheFile)).ReadObject(fs))?.Packages
                           ?? new List<YakCacheEntry>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException)
            {
                return new List<YakCacheEntry>();
            }
        }

        void Save()
        {
            if (_cacheFile == null)
                return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile));
                string temp = AtomicFile.TempFor(_cacheFile);
                YakCacheFile data;
                lock (_lock)
                    data = new YakCacheFile { Packages = _cache.Values.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList() };
                using (FileStream fs = File.Create(temp))
                    new DataContractJsonSerializer(typeof(YakCacheFile)).WriteObject(fs, data);
                AtomicFile.ReplaceWith(temp, _cacheFile);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // A cache that cannot be written only means asking again next time.
            }
        }

        /// <summary>The real server: GET https://yak.rhino3d.com/versions/&lt;name&gt;; null on 404.</summary>
        public static string FetchFromServer(string name)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create("https://yak.rhino3d.com/versions/" + Uri.EscapeDataString(name));
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            request.UserAgent = "Grid.GhPluginManager";
            request.Accept = "application/json";
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    return reader.ReadToEnd();
            }
            catch (WebException ex) when ((ex.Response as HttpWebResponse)?.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }
        }
    }
}
