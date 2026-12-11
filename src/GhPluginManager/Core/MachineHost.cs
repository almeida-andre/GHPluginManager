using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>Everything the window asks of the computer. The sandbox gives it fake folders and a fake registry.</summary>
    public interface IPluginHost
    {
        ScanResult Scan();

        /// <summary>Major versions of the Rhino.exe processes running now (0 = running, version unknown).</summary>
        IReadOnlyList<int> RunningRhinos();

        ProfileStore Profiles { get; }
    }

    /// <summary>Where the app keeps its own files.</summary>
    public static class AppPaths
    {
        public static string LocalData =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Grid\GhPluginManager");

        public static string RoamingData =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Grid\GhPluginManager");

        public static string ChangeLogFile => Path.Combine(LocalData, "changes.log");
        public static string BackupRoot => Path.Combine(LocalData, "backup");
        public static string ErrorLogFile => Path.Combine(LocalData, "errors.log");
        public static string ProfilesFile => Path.Combine(RoamingData, "profiles.json");

        /// <summary>Operations handed to the elevated copy of the app (Phase 2; deleted after each Apply).</summary>
        public static string TempFolder => Path.Combine(Path.GetTempPath(), "Grid.GhPluginManager");
    }

    /// <summary>The real computer, or the sandbox's fake one (other paths, a fake registry).</summary>
    public sealed class MachineHost : IPluginHost
    {
        readonly PluginPaths _paths;
        readonly IRegistryReader _registry;
        readonly Func<string, string> _fileVersion;
        readonly Func<IReadOnlyList<int>> _running;

        public MachineHost(PluginPaths paths, IRegistryReader registry, Func<string, string> fileVersion,
            Func<IReadOnlyList<int>> running, ProfileStore profiles)
        {
            _paths = paths;
            _registry = registry;
            _fileVersion = fileVersion;
            _running = running;
            Profiles = profiles;
        }

        public static MachineHost ForThisMachine() =>
            new MachineHost(PluginPaths.ForThisMachine(), new WindowsRegistry(), FileVersionOf, RunningRhinoVersions,
                new ProfileStore(AppPaths.ProfilesFile));

        public ProfileStore Profiles { get; }

        public ScanResult Scan() => PluginScanner.Scan(_paths, _registry, _fileVersion);

        public IReadOnlyList<int> RunningRhinos() => _running();

        /// <summary>The file's version ("1.5.3.0"), or null.</summary>
        public static string FileVersionOf(string file)
        {
            try
            {
                string v = FileVersionInfo.GetVersionInfo(file).FileVersion;
                return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Major versions of running Rhino.exe processes, from their file version; 0 when it cannot be read.</summary>
        public static IReadOnlyList<int> RunningRhinoVersions()
        {
            var majors = new List<int>();
            foreach (Process p in Process.GetProcessesByName("Rhino"))
            {
                using (p)
                {
                    int major = 0;
                    try
                    {
                        string v = p.MainModule?.FileVersionInfo.FileVersion;
                        if (v != null && int.TryParse(v.Split('.')[0], out int m))
                            major = m;
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                    {
                    }
                    if (!majors.Contains(major))
                        majors.Add(major);
                }
            }
            majors.Sort();
            return majors;
        }
    }
}
