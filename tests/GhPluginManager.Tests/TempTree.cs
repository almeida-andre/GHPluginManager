using System;
using System.Collections.Generic;
using System.IO;
using Grid.GhPluginManager.Core;

namespace Grid.GhPluginManager.Tests
{
    /// <summary>
    /// A throwaway computer: Program Files with Rhino.exe files, AppData with packages and Grasshopper Libraries, and
    /// a fake registry. Deleted after each test.
    /// </summary>
    public sealed class TempTree : IDisposable
    {
        public TempTree()
        {
            Dir = Path.Combine(Path.GetTempPath(), "GridGhPluginManagerTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
            Paths = new PluginPaths
            {
                RhinoAppData = Path.Combine(Dir, @"AppData\McNeel\Rhinoceros"),
                GrasshopperFolder = Path.Combine(Dir, @"AppData\Grasshopper"),
                SystemFolders = new[] { Path.Combine(Dir, "Program Files"), Path.Combine(Dir, "ProgramData") },
            };
        }

        public string Dir { get; }
        public PluginPaths Paths { get; }
        public MemoryRegistry Registry { get; } = new MemoryRegistry();

        /// <summary>Version of each fake exe, by path.</summary>
        public Dictionary<string, string> Versions { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string FileVersion(string path) => Versions.TryGetValue(path, out string v) ? v : null;

        public string RhinoDir(int major) => Path.Combine(Dir, @"Program Files\Rhino " + major);

        /// <summary>An installed Rhino: its exe on disk and its Install key.</summary>
        public void Rhino(int major, string version)
        {
            string exe = Write(Path.Combine(RhinoDir(major), @"System\Rhino.exe"), "");
            Versions[exe] = version;
            Registry.Set(RegHive.LocalMachine, @"SOFTWARE\McNeel\Rhinoceros\" + major + @".0\Install",
                ("ExePath", exe), ("InstallPath", RhinoDir(major) + "\\"), ("Version", version),
                ("Default Plug-ins Folder", Path.Combine(RhinoDir(major), "Plug-ins") + "\\"));
        }

        public string Package(int rhino, string name, string version, params string[] files)
        {
            string dir = Path.Combine(Paths.PackagesRoot, rhino + ".0", name, version);
            Write(Path.Combine(dir, "manifest.yml"), "---\nname: " + name + "\nversion: " + version + "\nauthors:\n- ACME\nurl: https://acme.test\n");
            foreach (string f in files)
                Write(Path.Combine(dir, f), "");
            return dir;
        }

        public void Active(int rhino, string name, string version) =>
            Write(Path.Combine(Paths.PackagesRoot, rhino + ".0", name, "manifest.txt"), version + "\n");

        public string Library(string relative) => Write(Path.Combine(Paths.LibrariesFolder, relative), "");

        public void Rhp(RegHive hive, int rhino, string guid, string name, string file, int loadMode = 2, int directoryInstall = 0,
            string updateUrl = null)
        {
            string key = @"SOFTWARE\McNeel\Rhinoceros\" + rhino + @".0\Plug-Ins\" + guid;
            Registry.Set(hive, key, ("Name", name), ("LoadMode", loadMode), ("DirectoryInstall", directoryInstall),
                ("UpdateURL", updateUrl ?? ""));
            if (file != null)
                Registry.Set(hive, key + @"\PlugIn", ("FileName", file));
        }

        public ScanResult Scan() => PluginScanner.Scan(Paths, Registry, FileVersion);

        public string Write(string path, string text)
        {
            string full = Path.IsPathRooted(path) ? path : Path.Combine(Dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, text);
            return full;
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Dir, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
