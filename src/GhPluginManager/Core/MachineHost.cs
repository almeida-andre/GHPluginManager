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

        /// <summary>Turns staged changes into operations (set by <see cref="Scan"/>).</summary>
        ChangePlanner Planner { get; }

        /// <summary>Writes the changes: markers as the user (one administrator prompt for the rest), .rhp settings in HKCU.</summary>
        ApplyReport Apply(IReadOnlyList<StagedChange> changes);

        /// <summary>Package versions on yak.rhino3d.com (cached for a day); null when the host has none.</summary>
        YakUpdateChecker Updates { get; }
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
        public static string YakCacheFile => Path.Combine(LocalData, "yak-cache.json");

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
        readonly IRegistryWriter _writer;
        readonly IElevator _elevator;
        readonly string _dataFolder;

        /// <param name="writer">HKCU writes (.rhp load protection).</param>
        /// <param name="elevator">Runs denied file operations as administrator.</param>
        /// <param name="dataFolder">Holds changes.log and backup\ (the app's LocalData folder unless the sandbox moves it).</param>
        public MachineHost(PluginPaths paths, IRegistryReader registry, Func<string, string> fileVersion,
            Func<IReadOnlyList<int>> running, ProfileStore profiles, IRegistryWriter writer, IElevator elevator, string dataFolder,
            YakUpdateChecker updates = null)
        {
            Updates = updates;
            _paths = paths;
            _registry = registry;
            _fileVersion = fileVersion;
            _running = running;
            Profiles = profiles;
            _writer = writer;
            _elevator = elevator;
            _dataFolder = dataFolder;
        }

        /// <param name="elevator">The App's ProcessElevator (Core holds no process code).</param>
        public static MachineHost ForThisMachine(IElevator elevator = null)
        {
            var registry = new WindowsRegistry();
            return new MachineHost(PluginPaths.ForThisMachine(), registry, FileVersionOf, RunningRhinoVersions,
                new ProfileStore(AppPaths.ProfilesFile), registry, elevator, AppPaths.LocalData,
                new YakUpdateChecker(AppPaths.YakCacheFile, YakUpdateChecker.FetchFromServer));
        }

        public ProfileStore Profiles { get; }

        public ChangePlanner Planner { get; private set; }

        public YakUpdateChecker Updates { get; }

        public ScanResult Scan()
        {
            ScanResult scan = PluginScanner.Scan(_paths, _registry, _fileVersion);
            scan.Entries.RemoveAll(LoadedSessions.IsLoadCheck);
            foreach (var s in LoadedSessions.Read(Path.Combine(_dataFolder, "loaded"), scan.Installs.Select(i => i.Major)))
                scan.Sessions[s.Key] = s.Value;
            LoadedSessions.Apply(scan.Entries, scan.Sessions);
            Planner = new ChangePlanner(scan.Installs, _writer);
            return scan;
        }

        public ApplyReport Apply(IReadOnlyList<StagedChange> changes)
        {
            if (Planner == null)
                Scan();
            IReadOnlyList<int> running = _running();
            var runner = new ChangeRunner(_elevator ?? new NoElevator(), new ChangeLog(Path.Combine(_dataFolder, "changes.log")),
                Path.Combine(_dataFolder, "backup"), Planner.Plan, Planner.Execute,
                c => ChangePlanner.TouchesRhp(c) && (running.Contains(c.Rhino) || running.Contains(0))
                    ? "Rhino " + c.Rhino + " is running. Close it first: Rhino writes its plug-in settings when it closes."
                    : null);
            return runner.Apply(changes);
        }

        /// <summary>Used when no elevator is given (tests): administrator steps fail with a clear reason.</summary>
        sealed class NoElevator : IElevator
        {
            public IReadOnlyList<OpResult> Run(IReadOnlyList<FileOp> ops) =>
                ops.Select(op => OpResult.Fail(op, "Needs administrator rights.")).ToList();
        }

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
