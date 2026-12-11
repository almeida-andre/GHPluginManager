using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace Grid.GhPluginManager.Core
{
    public enum RegHive { CurrentUser, LocalMachine }

    /// <summary>Read-only access to the registry. Tests and the sandbox give a fake one.</summary>
    public interface IRegistryReader
    {
        /// <summary>Names of the subkeys; empty when the key does not exist.</summary>
        IReadOnlyList<string> SubKeys(RegHive hive, string path);

        /// <summary>The value, or null when the key or the value does not exist.</summary>
        object Value(RegHive hive, string path, string name);
    }

    /// <summary>
    /// Writes string values under HKCU only: the one thing this app changes in the registry is Rhino's per-user load
    /// protection of an .rhp.
    /// </summary>
    public interface IRegistryWriter
    {
        /// <summary>Creates the key when needed.</summary>
        void SetString(string path, string name, string value);

        /// <summary>Nothing happens when the key or the value does not exist.</summary>
        void DeleteValue(string path, string name);
    }

    /// <summary>The real registry, 64-bit view (Rhino 7, 8 and 9 are 64-bit only).</summary>
    public sealed class WindowsRegistry : IRegistryReader, IRegistryWriter
    {
        static RegistryKey CurrentUser => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);

        public void SetString(string path, string name, string value)
        {
            using (RegistryKey key = CurrentUser.CreateSubKey(path, true))
                key.SetValue(name, value, RegistryValueKind.String);
        }

        public void DeleteValue(string path, string name)
        {
            using (RegistryKey key = CurrentUser.OpenSubKey(path, true))
                key?.DeleteValue(name, false);
        }

        static RegistryKey Open(RegHive hive, string path)
        {
            try
            {
                RegistryKey root = RegistryKey.OpenBaseKey(
                    hive == RegHive.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64);
                return root.OpenSubKey(path, false);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                return null;
            }
        }

        public IReadOnlyList<string> SubKeys(RegHive hive, string path)
        {
            using (RegistryKey key = Open(hive, path))
                return key?.GetSubKeyNames() ?? new string[0];
        }

        public object Value(RegHive hive, string path, string name)
        {
            using (RegistryKey key = Open(hive, path))
                return key?.GetValue(name);
        }
    }

    /// <summary>A registry made of dictionaries, for the tests and the sandbox: "HKCU\path" → values and subkeys.</summary>
    public sealed class MemoryRegistry : IRegistryReader, IRegistryWriter
    {
        public void SetString(string path, string name, string value) => Set(RegHive.CurrentUser, path, (name, value));

        public void DeleteValue(string path, string name)
        {
            if (_keys.TryGetValue(Id(RegHive.CurrentUser, path), out var values))
                values.Remove(name);
        }

        readonly Dictionary<string, Dictionary<string, object>> _keys =
            new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);

        static string Id(RegHive hive, string path) => (hive == RegHive.CurrentUser ? "HKCU\\" : "HKLM\\") + path.Trim('\\');

        /// <summary>Creates the key (and its parents) and sets the values.</summary>
        public MemoryRegistry Set(RegHive hive, string path, params (string Name, object Value)[] values)
        {
            string id = Id(hive, path);
            for (string k = id; k.Contains("\\"); k = k.Substring(0, k.LastIndexOf('\\')))
                if (!_keys.ContainsKey(k))
                    _keys[k] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (var v in values)
                _keys[id][v.Name] = v.Value;
            return this;
        }

        public IReadOnlyList<string> SubKeys(RegHive hive, string path)
        {
            string prefix = Id(hive, path) + "\\";
            var names = new List<string>();
            foreach (string k in _keys.Keys)
                if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && k.IndexOf('\\', prefix.Length) < 0)
                    names.Add(k.Substring(prefix.Length));
            return names;
        }

        public object Value(RegHive hive, string path, string name) =>
            _keys.TryGetValue(Id(hive, path), out var values) && values.TryGetValue(name, out object v) ? v : null;
    }

    /// <summary>The folders this app reads. The sandbox and the tests point them at temporary folders.</summary>
    public sealed class PluginPaths
    {
        /// <summary>%APPDATA%\McNeel\Rhinoceros: holds packages\ (Yak) and &lt;v&gt;.0\Plug-ins\ (.rhi installs).</summary>
        public string RhinoAppData { get; set; }

        /// <summary>%APPDATA%\Grasshopper: Libraries\ and grasshopper_kernel.xml (shared by Rhino 7, 8 and 9).</summary>
        public string GrasshopperFolder { get; set; }

        /// <summary>Program Files, Program Files (x86), ProgramData: a plug-in found there came from an installer.</summary>
        public IReadOnlyList<string> SystemFolders { get; set; } = new string[0];

        public string PackagesRoot => Path.Combine(RhinoAppData, "packages");
        public string LibrariesFolder => Path.Combine(GrasshopperFolder, "Libraries");
        public string KernelSettingsFile => Path.Combine(GrasshopperFolder, "grasshopper_kernel.xml");

        /// <summary>%APPDATA%\McNeel\Rhinoceros\&lt;v&gt;.0\Plug-ins: where .rhi installers put plug-ins.</summary>
        public string RhiFolder(int rhino) => Path.Combine(RhinoAppData, rhino + ".0", "Plug-ins");

        public static PluginPaths ForThisMachine()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var system = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            };
            system.RemoveAll(string.IsNullOrEmpty);
            return new PluginPaths
            {
                RhinoAppData = Path.Combine(appData, @"McNeel\Rhinoceros"),
                GrasshopperFolder = Path.Combine(appData, "Grasshopper"),
                SystemFolders = system,
            };
        }
    }

    public static class PathUtil
    {
        /// <summary>The path is the folder itself or inside it (ignoring case and trailing slashes).</summary>
        public static bool IsUnder(string path, string folder)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(folder))
                return false;
            string p = Normalize(path);
            string f = Normalize(folder);
            return p.Equals(f, StringComparison.OrdinalIgnoreCase)
                || p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public static bool Same(string a, string b) =>
            a != null && b != null && Normalize(a).Equals(Normalize(b), StringComparison.OrdinalIgnoreCase);

        /// <summary>Full path without a trailing slash; the input unchanged when it is not a valid path.</summary>
        public static string Normalize(string path)
        {
            try
            {
                return Path.GetFullPath(path).TrimEnd('\\', '/');
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return path.TrimEnd('\\', '/');
            }
        }

        /// <summary>The path relative to the folder ("" for the folder itself).</summary>
        public static string Relative(string path, string folder)
        {
            string p = Normalize(path);
            string f = Normalize(folder);
            return p.Length <= f.Length ? "" : p.Substring(f.Length + 1);
        }
    }
}
