using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>Puts the last sessions on the scanned plug-ins (no Rhino needed).</summary>
    public static class LoadedSessions
    {
        public static Dictionary<int, LoadedSession> Read(string folder, IEnumerable<int> majors)
        {
            var sessions = new Dictionary<int, LoadedSession>();
            foreach (int major in majors)
            {
                LoadedSession s = folder == null ? null : LoadedSession.Read(LoadedSession.FileFor(folder, major));
                if (s != null)
                    sessions[major] = s;
            }
            return sessions;
        }

        /// <summary>The load-check plug-in itself: not shown in the list.</summary>
        public static bool IsLoadCheck(PluginEntry e) =>
            string.Equals(e.YakName, LoadedSession.PackageName, StringComparison.OrdinalIgnoreCase)
            || e.Rhps.Any(r => string.Equals(r.Guid?.Trim('{', '}'), LoadedSession.PlugInGuid, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Sets <see cref="PluginEntry.Loaded"/> per Rhino (true/false; no key = not known) and adds a note when the
        /// last session disagrees with the state on disk: on but not loaded, or off but loaded anyway.
        /// </summary>
        public static void Apply(IEnumerable<PluginEntry> entries, IReadOnlyDictionary<int, LoadedSession> sessions)
        {
            foreach (PluginEntry e in entries)
                foreach (int rhino in e.Rhinos)
                {
                    if (!sessions.TryGetValue(rhino, out LoadedSession s))
                        continue;
                    bool? loaded = LoadedIn(e, rhino, s);
                    if (loaded == null)
                        continue;
                    e.Loaded[rhino] = loaded.Value;
                    PluginState state = e.States[rhino];
                    if (state == PluginState.Off && loaded.Value)
                        e.Notes.Add("Rhino " + rhino + " loaded it in the last session although it is off now (turned off since, or the setting did not take).");
                    else if (state == PluginState.On && !loaded.Value && e.HasGha && !e.HasRhp)
                        e.Notes.Add("Grasshopper (Rhino " + rhino + ") did not load it the last time it was open: check GH's loading errors, or it was added since.");
                }
        }

        /// <summary>Null when the session says nothing about this plug-in (GH never opened, .rhp not listed).</summary>
        static bool? LoadedIn(PluginEntry e, int rhino, LoadedSession s)
        {
            bool? result = null;
            List<RhpRecord> rhps = e.Rhps.Where(r => r.Rhino == rhino).ToList();
            foreach (RhpRecord r in rhps)
            {
                LoadedRhp hit = s.Rhps.FirstOrDefault(x => SameGuid(x.Guid, r.Guid));
                if (hit != null)
                    result = (result ?? false) || hit.Loaded;
            }
            if (e.GhaFiles.Count > 0 && s.GhCaptured != null)
            {
                var paths = new HashSet<string>(s.Ghas.Select(g => Normal(g.Path)), StringComparer.OrdinalIgnoreCase);
                result = (result ?? false) || e.GhaFiles.Any(f => paths.Contains(Normal(f)));
            }
            return result;
        }

        static bool SameGuid(string a, string b) =>
            System.Guid.TryParse(a, out Guid x) && System.Guid.TryParse(b, out Guid y) && x == y;

        static string Normal(string path)
        {
            try
            {
                return string.IsNullOrEmpty(path) ? "" : System.IO.Path.GetFullPath(path).TrimEnd('\\');
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return path;
            }
        }
    }
}
