using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// .gha files copied by hand: Grasshopper's Libraries folder, the folders .ghlink files point to, and developer
    /// folders. Every Rhino reads these. Each top-level subfolder is one plug-in; a .gha lying directly in the root is
    /// one plug-in by itself. Grasshopper skips X.gha when X.no6 / X.no8 / X.no9 sits next to it (see
    /// <see cref="RhinoInstall.MarkerExtension"/>). A subfolder with only .ghuser / .ghpy files is listed too: no marker
    /// stops those (proven for .ghpy on Rhino 9.1), so they are turned off by renaming them to X.ghuser.disabled, which
    /// counts for every Rhino that reads the folder.
    /// </summary>
    public static class GhaScanner
    {
        public static readonly string[] MarkerExtensions = { ".no6", ".no7", ".no8", ".no9" };

        /// <summary>Added to a .ghuser / .ghpy name to turn it off: Grasshopper no longer recognises the file.</summary>
        public const string DisabledExtension = ".disabled";

        public static bool IsUserObject(string file) =>
            file.EndsWith(".ghuser", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".ghpy", StringComparison.OrdinalIgnoreCase);

        /// <summary>X.ghuser.disabled or X.ghpy.disabled.</summary>
        public static bool IsDisabledUserObject(string file) =>
            file.EndsWith(DisabledExtension, StringComparison.OrdinalIgnoreCase)
            && IsUserObject(file.Substring(0, file.Length - DisabledExtension.Length));

        public static bool IsAnyUserObject(string file) => IsUserObject(file) || IsDisabledUserObject(file);

        /// <summary>The on name of a user object (without .disabled).</summary>
        public static string EnabledName(string file) =>
            IsDisabledUserObject(file) ? file.Substring(0, file.Length - DisabledExtension.Length) : file;

        /// <summary>The on names of the user objects among these files, once each.</summary>
        public static List<string> ObjectFilesIn(IEnumerable<string> files) =>
            files.Where(IsAnyUserObject).Select(EnabledName).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Off when every object is renamed to .disabled, Partial when some are, On otherwise.</summary>
        public static PluginState ObjectState(IReadOnlyList<string> objects) => PartsState(new string[0], null, objects);

        public static int ObjectsOff(IEnumerable<string> objects) =>
            objects.Count(o => !File.Exists(o) && File.Exists(o + DisabledExtension));

        /// <summary>
        /// One state from every switchable part: each .gha (its marker for this Rhino), each user object (renamed or
        /// not), plus <paramref name="extraOff"/> of <paramref name="extraTotal"/> more parts (the .rhp files).
        /// </summary>
        public static PluginState PartsState(IReadOnlyList<string> ghas, string markerExtension, IReadOnlyList<string> objects,
            int extraOff = 0, int extraTotal = 0)
        {
            int off = (markerExtension == null ? 0 : ghas.Count(g => File.Exists(Path.ChangeExtension(g, markerExtension))))
                      + ObjectsOff(objects) + extraOff;
            return PluginEntry.Combine(off, ghas.Count + objects.Count + extraTotal);
        }

        public static List<PluginEntry> Scan(PluginRoot root, IReadOnlyList<RhinoInstall> installs, Func<string, string> fileVersion)
        {
            var entries = new List<PluginEntry>();
            if (File.Exists(root.Path))
            {
                // A .ghlink line can name one .gha file.
                if (root.Path.EndsWith(".gha", StringComparison.OrdinalIgnoreCase))
                    entries.Add(Build(root, new List<string> { root.Path }, null, installs, fileVersion));
                return entries;
            }

            foreach (string gha in SafeFiles(root.Path))
                entries.Add(Build(root, new List<string> { gha }, null, installs, fileVersion));
            foreach (string dir in YakPackageScanner.SafeDirectories(root.Path))
            {
                List<string> files = YakPackageScanner.SafeFilesRecursive(dir);
                List<string> ghas = files.Where(f => f.EndsWith(".gha", StringComparison.OrdinalIgnoreCase)).ToList();
                if (ghas.Count > 0)
                    entries.Add(Build(root, ghas, dir, installs, fileVersion, ObjectFilesIn(files)));
                else if (files.Any(IsAnyUserObject))
                    entries.Add(BuildObjects(root, dir, files, installs));
            }
            return entries;
        }

        static PluginEntry BuildObjects(PluginRoot root, string folder, IEnumerable<string> files, IReadOnlyList<RhinoInstall> installs)
        {
            var entry = new PluginEntry
            {
                Key = KeyPrefix(root) + PathUtil.Relative(folder, root.Path).ToLowerInvariant(),
                Name = Path.GetFileName(folder),
                Kinds = PluginKinds.Objects,
                Origin = PluginOrigin.Manual,
                Source = root.Kind,
                SourceFile = root.SourceFile,
                Folder = folder,
                Location = folder,
            };
            entry.ObjectFiles.AddRange(ObjectFilesIn(files));
            PluginState state = ObjectState(entry.ObjectFiles);
            foreach (RhinoInstall install in installs)
                if (root.Rhinos.Contains(install.Major))
                    entry.States[install.Major] = state;
            return entry;
        }

        static PluginEntry Build(PluginRoot root, List<string> ghas, string folder, IReadOnlyList<RhinoInstall> installs,
            Func<string, string> fileVersion, List<string> objects = null)
        {
            string main = ghas.Count == 1 ? ghas[0] : null;
            string relative = PathUtil.Relative(folder ?? ghas[0], File.Exists(root.Path) ? Path.GetDirectoryName(root.Path) : root.Path);
            var entry = new PluginEntry
            {
                Key = KeyPrefix(root) + relative.ToLowerInvariant(),
                Name = main != null ? Path.GetFileNameWithoutExtension(main) : Path.GetFileName(folder),
                Kinds = PluginKinds.Gha,
                Origin = PluginOrigin.Manual,
                Source = root.Kind,
                SourceFile = root.SourceFile,
                Folder = folder,
                Location = folder ?? main,
                Version = main != null ? fileVersion(main) : null,
            };
            entry.GhaFiles.AddRange(ghas);
            if (objects != null && objects.Count > 0)
            {
                entry.ObjectFiles.AddRange(objects);
                entry.Kinds |= PluginKinds.Objects;
            }
            entry.Markers.AddRange(MarkersNextTo(ghas));
            foreach (RhinoInstall install in installs)
                if (root.Rhinos.Contains(install.Major))
                    entry.States[install.Major] = PartsState(ghas, install.MarkerExtension, entry.ObjectFiles);
            return entry;
        }

        static string KeyPrefix(PluginRoot root)
        {
            switch (root.Kind)
            {
                case PluginSource.GhLibraries: return "lib:";
                case PluginSource.GhLink: return "link:" + Path.GetFileNameWithoutExtension(root.SourceFile).ToLowerInvariant() + ":";
                default: return "dev:" + PathUtil.Normalize(root.Path).ToLowerInvariant() + ":";
            }
        }

        /// <summary>Off when every .gha has the marker, Partial when some do, On otherwise.</summary>
        public static PluginState StateOf(IReadOnlyList<string> ghas, string markerExtension)
        {
            int off = ghas.Count(g => File.Exists(Path.ChangeExtension(g, markerExtension)));
            return off == 0 ? PluginState.On : off == ghas.Count ? PluginState.Off : PluginState.Partial;
        }

        /// <summary>Every .noN file next to these .gha files.</summary>
        public static IEnumerable<string> MarkersNextTo(IEnumerable<string> ghas) =>
            ghas.SelectMany(g => MarkerExtensions.Select(ext => Path.ChangeExtension(g, ext))).Where(File.Exists);

        static IEnumerable<string> SafeFiles(string folder)
        {
            try
            {
                return Directory.GetFiles(folder, "*.gha").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new string[0];
            }
        }
    }
}
