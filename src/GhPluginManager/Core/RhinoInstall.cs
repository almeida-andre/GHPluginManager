using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Grid.GhPluginManager.Core
{
    /// <summary>One installed Rhino (7, 8 or 9), read from HKLM\SOFTWARE\McNeel\Rhinoceros\&lt;v&gt;.0\Install.</summary>
    public sealed class RhinoInstall
    {
        public static readonly int[] Supported = { 7, 8, 9 };

        public int Major { get; set; }

        /// <summary>"9.1.26315.13001", from Rhino.exe (or the registry when the exe has no version).</summary>
        public string Version { get; set; }

        public string InstallDir { get; set; }
        public string ExePath { get; set; }

        /// <summary>Where relative .rhp paths in the registry point ("Default Plug-ins Folder").</summary>
        public string PluginsFolder { get; set; }

        public int Minor
        {
            get
            {
                string[] parts = (Version ?? "").Split('.');
                return parts.Length > 1 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) ? m : -1;
            }
        }

        /// <summary>
        /// The file next to X.gha that makes this Rhino's Grasshopper skip it: X.no6 for Rhino 7 and Rhino 8.0 to 8.7,
        /// X.no8 for Rhino 8.8 and later, X.no9 for Rhino 9. A Rhino 8 of unknown minor version counts as 8.8+.
        /// </summary>
        public string MarkerExtension =>
            Major == 7 ? ".no6"
            : Major == 8 ? (Minor >= 0 && Minor < 8 ? ".no6" : ".no8")
            : ".no" + Major;

        public string Label => "Rhino " + Major;

        public override string ToString() => Label + " (" + Version + ")";

        /// <summary>
        /// The Rhinos whose Install key points at a Rhino.exe of the same major version. Uninstalling Rhino 8 after
        /// installing 9 can leave the 8.0 key pointing at Rhino 9's exe: that key is not an install of Rhino 8.
        /// </summary>
        /// <param name="fileVersion">Rhino.exe's file version, or null; FileVersionInfo unless a test replaces it.</param>
        public static List<RhinoInstall> Find(IRegistryReader registry, Func<string, string> fileVersion)
        {
            var found = new List<RhinoInstall>();
            foreach (int major in Supported)
            {
                string key = @"SOFTWARE\McNeel\Rhinoceros\" + major + @".0\Install";
                string exe = registry.Value(RegHive.LocalMachine, key, "ExePath") as string;
                string installDir = (registry.Value(RegHive.LocalMachine, key, "InstallPath") as string)
                    ?? (registry.Value(RegHive.LocalMachine, key, "InstallDir") as string);
                if (string.IsNullOrWhiteSpace(exe))
                {
                    string system = registry.Value(RegHive.LocalMachine, key, "Path") as string;
                    if (!string.IsNullOrWhiteSpace(system))
                        exe = Path.Combine(system, "Rhino.exe");
                }
                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                    continue;

                string version = fileVersion(exe);
                if (string.IsNullOrWhiteSpace(version))
                    version = registry.Value(RegHive.LocalMachine, key, "Version") as string;
                if (MajorOf(version) != major)
                    continue;

                if (string.IsNullOrWhiteSpace(installDir))
                    installDir = Path.GetDirectoryName(Path.GetDirectoryName(exe));
                string plugins = registry.Value(RegHive.LocalMachine, key, "Default Plug-ins Folder") as string;
                found.Add(new RhinoInstall
                {
                    Major = major,
                    Version = version,
                    InstallDir = PathUtil.Normalize(installDir),
                    ExePath = exe,
                    PluginsFolder = PathUtil.Normalize(string.IsNullOrWhiteSpace(plugins) ? Path.Combine(installDir, "Plug-ins") : plugins),
                });
            }
            return found;
        }

        static int MajorOf(string version) =>
            int.TryParse((version ?? "").Split('.')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) ? m : -1;
    }
}
