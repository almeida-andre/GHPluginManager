using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// The .rhp plug-ins Rhino knows, from SOFTWARE\McNeel\Rhinoceros\&lt;v&gt;.0\Plug-Ins\&lt;guid&gt; in HKLM and HKCU.
    /// Rhino reads both; a value under HKCU wins over the same value under HKLM. The file is in the PlugIn subkey
    /// (FileName), sometimes relative to Rhino's own Plug-ins folder.
    /// </summary>
    public static class RhpRegistryScanner
    {
        public static List<RhpRecord> Scan(IRegistryReader registry, RhinoInstall install)
        {
            string root = @"SOFTWARE\McNeel\Rhinoceros\" + install.Major + @".0\Plug-Ins";
            var guids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string g in registry.SubKeys(RegHive.LocalMachine, root))
                guids[g] = "HKLM";
            foreach (string g in registry.SubKeys(RegHive.CurrentUser, root))
                guids[g] = guids.ContainsKey(g) ? "HKCU+HKLM" : "HKCU";

            var records = new List<RhpRecord>();
            foreach (var pair in guids.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                string key = root + "\\" + pair.Key;
                string name = Read(registry, key, "Name") as string;
                string raw = Read(registry, key + @"\PlugIn", "FileName") as string;
                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(raw))
                    continue;
                string full = Resolve(raw, install.PluginsFolder);
                records.Add(new RhpRecord
                {
                    Guid = pair.Key,
                    Rhino = install.Major,
                    Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(full) : name.Trim(),
                    LoadMode = ToInt(Read(registry, key, "LoadMode")),
                    DirectoryInstall = ToInt(Read(registry, key, "DirectoryInstall")) == 1,
                    UpdateUrl = (Read(registry, key, "UpdateURL") as string)?.Trim(),
                    RawFileName = raw,
                    FileName = full,
                    FileExists = full != null && File.Exists(full),
                    Hive = pair.Value,
                    LoadProtection = ReadProtection(registry, install.Major, pair.Key),
                });
            }
            return records;
        }

        /// <summary>LoadProtection as text ("2" = disabled), HKCU first, then HKLM; null when not set.</summary>
        static string ReadProtection(IRegistryReader registry, int rhino, string guid)
        {
            object value = Read(registry, RhpRecord.ProtectionKey(rhino, guid), "LoadProtection");
            string text = value?.ToString().Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>HKCU first, then HKLM.</summary>
        static object Read(IRegistryReader registry, string key, string name) =>
            registry.Value(RegHive.CurrentUser, key, name) ?? registry.Value(RegHive.LocalMachine, key, name);

        /// <summary>Full path; a relative one is taken from Rhino's Plug-ins folder. Null when empty or not a path.</summary>
        public static string Resolve(string raw, string pluginsFolder)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            string path = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            try
            {
                if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(pluginsFolder))
                    path = Path.Combine(pluginsFolder, path);
                return Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return null;
            }
        }

        static int? ToInt(object value)
        {
            switch (value)
            {
                case int i: return i;
                case long l: return (int)l;
                case string s when int.TryParse(s, out int p): return p;
                default: return null;
            }
        }
    }
}
