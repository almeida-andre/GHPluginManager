using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>What manifest.yml says about a package.</summary>
    public sealed class YakManifest
    {
        public string Name { get; set; }
        public string Version { get; set; }
        public string Description { get; set; }
        public string Url { get; set; }
        public List<string> Authors { get; } = new List<string>();
        public List<string> Keywords { get; } = new List<string>();

        /// <summary>A plug-in id given as "guid:..." in keywords, when the author added one.</summary>
        public string Guid =>
            Keywords.Select(k => k.StartsWith("guid:", StringComparison.OrdinalIgnoreCase) ? k.Substring(5).Trim() : null)
                .FirstOrDefault(g => g != null && System.Guid.TryParse(g, out _));

        /// <summary>
        /// Reads the flat YAML Yak writes: "key: value" lines, "- item" lists under a key, and "|" or "&gt;" blocks.
        /// Unknown keys are ignored.
        /// </summary>
        public static YakManifest Parse(string text)
        {
            var m = new YakManifest();
            string listKey = null;
            string blockKey = null;
            var block = new List<string>();
            foreach (string raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (line.Trim() == "---" || line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                    continue;
                bool indented = line.Length > 0 && char.IsWhiteSpace(line[0]);
                if (blockKey != null)
                {
                    if (indented || line.Length == 0)
                    {
                        block.Add(line.Trim());
                        continue;
                    }
                    Set(m, blockKey, string.Join(" ", block.Where(b => b.Length > 0)));
                    blockKey = null;
                    block.Clear();
                }
                string trimmed = line.Trim();
                if (trimmed.Length == 0)
                    continue;
                if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed == "-")
                {
                    string item = Unquote(trimmed.Substring(1).Trim());
                    if (listKey == "authors")
                        m.Authors.Add(item);
                    else if (listKey == "keywords")
                        m.Keywords.Add(item);
                    continue;
                }
                if (indented)
                    continue;
                int colon = trimmed.IndexOf(':');
                if (colon <= 0)
                    continue;
                string key = trimmed.Substring(0, colon).Trim().ToLowerInvariant();
                string value = trimmed.Substring(colon + 1).Trim();
                listKey = key;
                if (value == "|" || value == ">" || value == "|-" || value == ">-")
                    blockKey = key;
                else if (value.Length > 0)
                    Set(m, key, Unquote(value));
            }
            if (blockKey != null)
                Set(m, blockKey, string.Join(" ", block.Where(b => b.Length > 0)));
            return m;
        }

        static void Set(YakManifest m, string key, string value)
        {
            switch (key)
            {
                case "name": m.Name = value; break;
                case "version": m.Version = value; break;
                case "description": m.Description = value; break;
                case "url": m.Url = value; break;
                case "authors": m.Authors.Add(value); break;
            }
        }

        static string Unquote(string s) =>
            s.Length >= 2 && (s[0] == '"' && s[s.Length - 1] == '"' || s[0] == '\'' && s[s.Length - 1] == '\'')
                ? s.Substring(1, s.Length - 2) : s;
    }

    /// <summary>
    /// Yak packages of one Rhino version: packages\&lt;v&gt;.0\&lt;Name&gt;\&lt;version&gt;\. The package's manifest.txt
    /// names the version Rhino loads; other version folders are old copies Rhino ignores.
    /// </summary>
    public static class YakPackageScanner
    {
        public static List<PluginEntry> Scan(PluginRoot root, RhinoInstall install)
        {
            var entries = new List<PluginEntry>();
            foreach (string packageDir in SafeDirectories(root.Path))
                entries.Add(ScanPackage(packageDir, install));
            return entries;
        }

        public static PluginEntry ScanPackage(string packageDir, RhinoInstall install)
        {
            string dirName = Path.GetFileName(packageDir);
            var entry = new PluginEntry
            {
                Key = "yak:" + install.Major + ":" + dirName.ToLowerInvariant(),
                Name = dirName,
                Origin = PluginOrigin.Yak,
                Source = PluginSource.YakPackage,
                YakName = dirName,
            };
            List<string> versions = SafeDirectories(packageDir).Select(Path.GetFileName).ToList();
            string active = ActiveVersion(packageDir, versions, out string note);
            if (note != null)
                entry.Notes.Add(note);
            List<string> old = versions.Where(v => !v.Equals(active, StringComparison.OrdinalIgnoreCase)).ToList();
            if (old.Count > 0)
                entry.Notes.Add("Older versions left on disk (Rhino ignores them): " + string.Join(", ", old));

            if (active == null)
            {
                entry.Folder = packageDir;
                entry.Location = packageDir;
                entry.States[install.Major] = PluginState.Missing;
                entry.Notes.Add("No version folder inside the package.");
                return entry;
            }
            string activeDir = Path.Combine(packageDir, active);
            entry.Version = active;
            entry.Folder = activeDir;
            entry.Location = activeDir;
            if (!Directory.Exists(activeDir))
            {
                entry.States[install.Major] = PluginState.Missing;
                entry.Notes.Add("manifest.txt names version " + active + ", but that folder is missing.");
                return entry;
            }

            string yml = Path.Combine(activeDir, "manifest.yml");
            if (File.Exists(yml))
            {
                YakManifest m = YakManifest.Parse(SafeRead(yml));
                if (!string.IsNullOrWhiteSpace(m.Name))
                {
                    entry.Name = m.Name;
                    entry.YakName = m.Name;
                }
                entry.Description = m.Description;
                entry.Url = m.Url;
                entry.Authors = string.Join(", ", m.Authors);
            }

            List<string> files = SafeFilesRecursive(activeDir);
            entry.GhaFiles.AddRange(files.Where(f => f.EndsWith(".gha", StringComparison.OrdinalIgnoreCase)));
            bool hasRhp = files.Any(f => f.EndsWith(".rhp", StringComparison.OrdinalIgnoreCase));
            bool hasObjects = files.Any(GhaScanner.IsAnyUserObject);
            entry.Kinds = (entry.GhaFiles.Count > 0 ? PluginKinds.Gha : PluginKinds.None)
                          | (hasRhp ? PluginKinds.Rhp : PluginKinds.None)
                          | (hasObjects ? PluginKinds.Objects : PluginKinds.None);
            if (entry.Kinds == PluginKinds.None)
                entry.Notes.Add("No .gha, .rhp, .ghuser or .ghpy file in the package.");
            else if (entry.Kinds == PluginKinds.Objects)
                entry.ObjectFiles.AddRange(GhaScanner.ObjectFilesIn(files));
            entry.Markers.AddRange(GhaScanner.MarkersNextTo(entry.GhaFiles));
            entry.States[install.Major] = entry.GhaFiles.Count > 0 ? GhaScanner.StateOf(entry.GhaFiles, install.MarkerExtension)
                : entry.ObjectFiles.Count > 0 ? GhaScanner.ObjectState(entry.ObjectFiles)
                : PluginState.On;

            // Turned off, then updated: the new version folder came without the marker the old one has.
            if (entry.GhaFiles.Count > 0 && entry.States[install.Major] == PluginState.On)
            {
                string offIn = old.FirstOrDefault(v => SafeFilesRecursive(Path.Combine(packageDir, v))
                    .Any(f => f.EndsWith(".gha", StringComparison.OrdinalIgnoreCase)
                              && File.Exists(Path.ChangeExtension(f, install.MarkerExtension))));
                if (offIn != null)
                {
                    entry.OffBeforeUpdate.Add(install.Major);
                    entry.Notes.Add("Was off in version " + offIn + "; the update to " + active + " turned it back on.");
                }
            }
            return entry;
        }

        /// <summary>
        /// The first line of manifest.txt. Without one (or when it is empty), the only version folder, or the newest.
        /// </summary>
        public static string ActiveVersion(string packageDir, IReadOnlyList<string> versions, out string note)
        {
            note = null;
            string txt = Path.Combine(packageDir, "manifest.txt");
            if (File.Exists(txt))
            {
                string first = SafeRead(txt).Replace("\r", "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                if (!string.IsNullOrEmpty(first))
                    return first;
            }
            if (versions.Count == 0)
                return null;
            if (versions.Count > 1)
                note = "No manifest.txt: assumed the newest version folder is the active one.";
            return versions.OrderByDescending(v => v, VersionComparer.Instance).First();
        }

        static string SafeRead(string file)
        {
            try
            {
                return File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return "";
            }
        }

        internal static List<string> SafeDirectories(string folder)
        {
            try
            {
                return Directory.GetDirectories(folder).OrderBy(d => d, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }

        /// <summary>.gha, .rhp, .ghuser and .ghpy files, any depth (packages put them in net48\, net7.0\, net8.0\ folders).</summary>
        internal static List<string> SafeFilesRecursive(string folder)
        {
            var found = new List<string>();
            var stack = new Stack<string>();
            stack.Push(folder);
            while (stack.Count > 0)
            {
                string dir = stack.Pop();
                try
                {
                    foreach (string f in Directory.EnumerateFiles(dir))
                    {
                        string ext = Path.GetExtension(f);
                        if (ext.Equals(".gha", StringComparison.OrdinalIgnoreCase) || ext.Equals(".rhp", StringComparison.OrdinalIgnoreCase)
                            || GhaScanner.IsAnyUserObject(f))
                            found.Add(f);
                    }
                    foreach (string d in Directory.EnumerateDirectories(dir))
                        if ((new DirectoryInfo(d).Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(d);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
            found.Sort(StringComparer.OrdinalIgnoreCase);
            return found;
        }
    }

    /// <summary>Compares "2.4.35", "2.10.0", "0.9.1-alpha" by their numbers; falls back to text.</summary>
    public sealed class VersionComparer : IComparer<string>
    {
        public static readonly VersionComparer Instance = new VersionComparer();

        public int Compare(string a, string b)
        {
            string[] pa = (a ?? "").Split('.', '-', '+');
            string[] pb = (b ?? "").Split('.', '-', '+');
            for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
            {
                string x = i < pa.Length ? pa[i] : "";
                string y = i < pb.Length ? pb[i] : "";
                bool nx = long.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out long ix);
                bool ny = long.TryParse(y, NumberStyles.Integer, CultureInfo.InvariantCulture, out long iy);
                int c = nx && ny ? ix.CompareTo(iy) : string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
                if (c != 0)
                    return c;
            }
            return 0;
        }
    }
}
