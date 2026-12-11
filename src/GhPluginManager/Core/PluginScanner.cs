using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    public sealed class ScanResult
    {
        public List<RhinoInstall> Installs { get; } = new List<RhinoInstall>();
        public List<PluginRoot> Roots { get; } = new List<PluginRoot>();
        public List<PluginEntry> Entries { get; } = new List<PluginEntry>();
        public List<string> Problems { get; } = new List<string>();

        /// <summary>The last session of each Rhino that has the load-check plug-in.</summary>
        public Dictionary<int, LoadedSession> Sessions { get; } = new Dictionary<int, LoadedSession>();
    }

    /// <summary>
    /// Puts the scanners together: the installed Rhinos, their Yak packages, the hand-copied .gha folders and the
    /// registered .rhp files. An .rhp inside a Yak package joins that package's entry; Rhino's own plug-ins are McNeel.
    /// </summary>
    public static class PluginScanner
    {
        static readonly string[] McNeelHosts = { "mcneel.com", "rhino3d.com", "grasshopper3d.com" };

        public static ScanResult Scan(PluginPaths paths, IRegistryReader registry, Func<string, string> fileVersion)
        {
            var result = new ScanResult();
            result.Installs.AddRange(RhinoInstall.Find(registry, fileVersion));
            if (result.Installs.Count == 0)
            {
                result.Problems.Add("No Rhino 7, 8 or 9 found (HKLM\\SOFTWARE\\McNeel\\Rhinoceros\\<v>\\Install).");
                return result;
            }
            result.Roots.AddRange(PluginRoot.For(paths, result.Installs, result.Problems));

            var yak = new List<PluginEntry>();
            foreach (PluginRoot root in result.Roots)
            {
                if (root.Kind == PluginSource.YakPackage)
                    yak.AddRange(YakPackageScanner.Scan(root, result.Installs.Single(i => i.Major == root.Rhinos[0])));
                else
                    result.Entries.AddRange(GhaScanner.Scan(root, result.Installs, fileVersion));
            }
            result.Entries.AddRange(yak);

            var registered = new List<RhpRecord>();
            foreach (RhinoInstall install in result.Installs)
                registered.AddRange(RhpRegistryScanner.Scan(registry, install));
            result.Entries.AddRange(MergeRhps(registered, yak, paths, result.Installs, fileVersion));
            foreach (PluginEntry package in yak.Where(e => e.Rhps.Count > 0))
                PackageStates(package, result.Installs);

            MarkDuplicates(result.Entries);
            foreach (PluginEntry entry in result.Entries)
            {
                entry.ShortLocation = Shorten(entry.Location, paths, result.Installs);
                if (OwnsFolder(entry, paths, result.Installs))
                    entry.Examples = ExampleFinder.Find(entry.Folder);
            }

            result.Entries.Sort((a, b) =>
            {
                int c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
                return c != 0 ? c : string.Compare(a.RhinoLabel, b.RhinoLabel, StringComparison.Ordinal);
            });
            return result;
        }

        /// <summary>
        /// Adds each .rhp to the Yak entry whose package holds it. The rest become entries of their own, one per plug-in
        /// id and file (the same file registered for several Rhinos is one entry).
        /// </summary>
        static List<PluginEntry> MergeRhps(List<RhpRecord> records, List<PluginEntry> yak, PluginPaths paths,
            IReadOnlyList<RhinoInstall> installs, Func<string, string> fileVersion)
        {
            var own = new List<PluginEntry>();
            foreach (RhpRecord r in records)
            {
                PluginEntry package = r.FileName != null && PathUtil.IsUnder(r.FileName, paths.PackagesRoot)
                    ? yak.FirstOrDefault(e => e.States.ContainsKey(r.Rhino) && PathUtil.IsUnder(r.FileName, PackageDirOf(e)))
                    : null;
                if (package != null)
                {
                    package.Rhps.Add(r);
                    package.Kinds |= PluginKinds.Rhp;
                    if (!PathUtil.IsUnder(r.FileName, package.Folder))
                        package.Notes.Add("Rhino " + r.Rhino + " has " + Path.GetFileName(r.FileName) + " registered from an older copy: "
                                          + r.FileName);
                    else if (!r.FileExists)
                        package.Notes.Add("The registered " + Path.GetFileName(r.FileName) + " is not on disk.");
                    continue;
                }

                PluginEntry same = own.FirstOrDefault(e => e.Rhps.Any(x =>
                    x.Guid.Equals(r.Guid, StringComparison.OrdinalIgnoreCase) && PathUtil.Same(x.FileName ?? "", r.FileName ?? "")));
                if (same == null)
                {
                    same = new PluginEntry
                    {
                        Name = r.Name,
                        Kinds = PluginKinds.Rhp,
                        Origin = OriginOf(r, paths, installs),
                        Source = PluginSource.Registry,
                        Location = r.FileName ?? "(no file registered)",
                        Folder = r.FileName != null ? Path.GetDirectoryName(r.FileName) : null,
                    };
                    if (same.Origin == PluginOrigin.Yak)
                        same.Notes.Add("Registered from a package folder that is no longer installed.");
                    own.Add(same);
                }
                same.Rhps.Add(r);
                same.States[r.Rhino] = !r.FileExists ? PluginState.Missing
                    : PluginEntry.Combine(same.Rhps.Count(x => x.Rhino == r.Rhino && x.IsDisabled), same.Rhps.Count(x => x.Rhino == r.Rhino));
                same.Key = "rhp:" + r.Guid.ToLowerInvariant() + ":" + same.RhinoLabel.Replace(' ', ',');
            }
            foreach (PluginEntry e in own)
            {
                if (e.States.Values.Any(s => s == PluginState.Missing))
                    e.Notes.Add(e.Rhps.Any(r => r.FileName == null) ? "No file is registered." : "The registered file is not on disk.");
                e.Version = e.Rhps.Where(r => r.FileExists).Select(r => fileVersion(r.FileName)).FirstOrDefault(v => v != null);
            }
            return own;
        }

        /// <summary>A package with .rhp files: its state counts the .gha markers and the .rhp load protection together.</summary>
        static void PackageStates(PluginEntry package, IReadOnlyList<RhinoInstall> installs)
        {
            foreach (int rhino in package.States.Keys.ToList())
            {
                if (package.States[rhino] == PluginState.Missing)
                    continue;
                string marker = installs.First(i => i.Major == rhino).MarkerExtension;
                List<RhpRecord> rhps = package.Rhps.Where(r => r.Rhino == rhino).ToList();
                int off = package.GhaFiles.Count(g => File.Exists(Path.ChangeExtension(g, marker))) + rhps.Count(r => r.IsDisabled);
                package.States[rhino] = PluginEntry.Combine(off, package.GhaFiles.Count + rhps.Count);
            }
        }

        /// <summary>The path from the known folder it is in (the longest match), or the path itself.</summary>
        public static string Shorten(string path, PluginPaths paths, IReadOnlyList<RhinoInstall> installs)
        {
            if (string.IsNullOrEmpty(path))
                return path;
            var places = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(paths.LibrariesFolder, "Libraries"),
                new KeyValuePair<string, string>(paths.GrasshopperFolder, "Grasshopper"),
            };
            foreach (RhinoInstall i in installs)
            {
                places.Add(new KeyValuePair<string, string>(System.IO.Path.Combine(paths.PackagesRoot, i.Major + ".0"), "Packages " + i.Major + ".0"));
                places.Add(new KeyValuePair<string, string>(paths.RhiFolder(i.Major), "AppData Rhino " + i.Major + " Plug-ins"));
                places.Add(new KeyValuePair<string, string>(i.InstallDir, "Rhino " + i.Major));
            }
            places.Add(new KeyValuePair<string, string>(paths.PackagesRoot, "Packages"));
            KeyValuePair<string, string> best = places
                .Where(p => !string.IsNullOrEmpty(p.Key) && PathUtil.IsUnder(path, p.Key))
                .OrderByDescending(p => PathUtil.Normalize(p.Key).Length)
                .FirstOrDefault();
            if (best.Key == null)
                return path;
            string rest = PathUtil.Relative(path, best.Key);
            return rest.Length == 0 ? best.Value : best.Value + " › " + rest;
        }

        /// <summary>packages\&lt;v&gt;.0\&lt;Name&gt; of a Yak entry (its folder is the active version inside it).</summary>
        static string PackageDirOf(PluginEntry yakEntry) =>
            yakEntry.Folder != null && yakEntry.Version != null ? Path.GetDirectoryName(PathUtil.Normalize(yakEntry.Folder)) : yakEntry.Folder;

        /// <summary>
        /// Rhino's folder: McNeel, unless the plug-in's update link is someone else's (a vendor installer that drops
        /// its .rhp into Rhino's Plug-ins folder). AppData\McNeel\Rhinoceros\&lt;v&gt;.0\Plug-ins (.rhi), Program Files
        /// and ProgramData: Installer. Anything else: Manual.
        /// </summary>
        public static PluginOrigin OriginOf(RhpRecord r, PluginPaths paths, IReadOnlyList<RhinoInstall> installs)
        {
            if (r.FileName == null)
                return PluginOrigin.Manual;
            if (PathUtil.IsUnder(r.FileName, paths.PackagesRoot))
                return PluginOrigin.Yak;
            if (installs.Any(i => PathUtil.IsUnder(r.FileName, i.InstallDir)))
                return IsMcNeelLink(r.UpdateUrl) ? PluginOrigin.McNeel : PluginOrigin.Installer;
            if (installs.Any(i => PathUtil.IsUnder(r.FileName, paths.RhiFolder(i.Major))))
                return PluginOrigin.Installer;
            if (paths.SystemFolders.Any(f => PathUtil.IsUnder(r.FileName, f)))
                return PluginOrigin.Installer;
            return PluginOrigin.Manual;
        }

        static bool IsMcNeelLink(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || url.Trim() == "-")
                return true;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri uri))
                return true;
            return McNeelHosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase)
                                        || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Two entries that give the same Rhino a .gha of the same file name: Grasshopper loads only one of them and
        /// warns about the other.
        /// </summary>
        static void MarkDuplicates(List<PluginEntry> entries)
        {
            var rhinos = entries.SelectMany(e => e.States.Keys).Distinct();
            foreach (int rhino in rhinos)
            {
                var byName = entries.Where(e => e.States.ContainsKey(rhino))
                    .SelectMany(e => e.GhaFiles.Select(g => new { Entry = e, Name = Path.GetFileName(g) }))
                    .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase);
                foreach (var group in byName)
                {
                    List<PluginEntry> owners = group.Select(x => x.Entry).Distinct().ToList();
                    if (owners.Count < 2)
                        continue;
                    foreach (PluginEntry e in owners)
                        foreach (PluginEntry other in owners.Where(o => o != e))
                        {
                            string text = group.Key + " (Rhino " + rhino + ") also in " + other.Location;
                            if (!e.Duplicates.Contains(text))
                                e.Duplicates.Add(text);
                        }
                }
            }
        }

        /// <summary>
        /// The entry's folder is its own, so searching it for examples is meaningful: not Libraries itself, not
        /// Rhino's Plug-ins folder, not Program Files or a whole .rhi folder.
        /// </summary>
        static bool OwnsFolder(PluginEntry e, PluginPaths paths, IReadOnlyList<RhinoInstall> installs)
        {
            if (e.Folder == null || e.Origin == PluginOrigin.McNeel || !Directory.Exists(e.Folder))
                return false;
            var shared = new List<string> { paths.LibrariesFolder, paths.RhinoAppData, paths.PackagesRoot };
            shared.AddRange(paths.SystemFolders);
            foreach (RhinoInstall i in installs)
            {
                shared.Add(i.InstallDir);
                shared.Add(i.PluginsFolder);
                shared.Add(paths.RhiFolder(i.Major));
            }
            if (shared.Any(s => PathUtil.Same(s, e.Folder)))
                return false;
            // Inside Rhino's own folder (a vendor .rhp dropped into Rhino 9\Plug-ins\X\ is fine, Rhino 9\System is not).
            return !installs.Any(i => PathUtil.IsUnder(e.Folder, i.InstallDir) && !PathUtil.IsUnder(e.Folder, i.PluginsFolder));
        }
    }
}
