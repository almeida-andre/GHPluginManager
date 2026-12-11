using System;
using System.Collections.Generic;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>Where a plug-in came from.</summary>
    public enum PluginOrigin
    {
        /// <summary>Rhino's Package Manager: %APPDATA%\McNeel\Rhinoceros\packages.</summary>
        Yak,

        /// <summary>Copied by hand: Grasshopper Libraries, a .ghlink, a developer folder, any other user folder.</summary>
        Manual,

        /// <summary>A vendor's installer: Program Files, ProgramData, an .rhi in AppData\...\&lt;v&gt;\Plug-ins.</summary>
        Installer,

        /// <summary>Ships with Rhino.</summary>
        McNeel,
    }

    /// <summary>State of a plug-in in one Rhino version.</summary>
    public enum PluginState
    {
        On,

        /// <summary>Every .gha of the plug-in has this Rhino's .noN marker next to it.</summary>
        Off,

        /// <summary>Some of its .gha files have the marker, some do not.</summary>
        Partial,

        /// <summary>The registry names an .rhp file that is not on disk.</summary>
        Missing,
    }

    [Flags]
    public enum PluginKinds
    {
        None = 0,
        Gha = 1,
        Rhp = 2,

        /// <summary>.ghuser or .ghpy files: no marker stops them; turned off by renaming to .disabled.</summary>
        Objects = 4,
    }

    /// <summary>Where the scanner found the plug-in.</summary>
    public enum PluginSource { YakPackage, GhLibraries, GhDeveloperFolder, GhLink, Registry }

    /// <summary>One .rhp as Rhino registered it under Plug-Ins\&lt;guid&gt; for one Rhino version.</summary>
    public sealed class RhpRecord
    {
        public string Guid { get; set; }
        public int Rhino { get; set; }
        public string Name { get; set; }

        /// <summary>1 = at startup, 2 = when needed, 10 = when needed or from Options (as McNeel names them).</summary>
        public int? LoadMode { get; set; }

        /// <summary>1 when Rhino loads it from a Yak package folder.</summary>
        public bool DirectoryInstall { get; set; }

        public string UpdateUrl { get; set; }

        /// <summary>PlugIn\FileName as written, possibly relative to Rhino's Plug-ins folder.</summary>
        public string RawFileName { get; set; }

        /// <summary>Full path.</summary>
        public string FileName { get; set; }

        public bool FileExists { get; set; }

        /// <summary>"HKCU", "HKLM" or "HKCU+HKLM".</summary>
        public string Hive { get; set; }

        /// <summary>
        /// Global Options\Plug-ins\&lt;guid&gt;\LoadProtection (a string): "2" = Rhino does not load it (what Options ›
        /// Plug-ins writes when you disable one), "1" = load without asking, null = Rhino's default. "3" seen on Rhino
        /// 7/8, meaning not tested (likely "ask").
        /// </summary>
        public string LoadProtection { get; set; }

        public const string Disabled = "2";

        public bool IsDisabled => LoadProtection == Disabled;

        /// <summary>The key under HKCU that holds LoadProtection for this plug-in and Rhino version.</summary>
        public static string ProtectionKey(int rhino, string guid) =>
            @"SOFTWARE\McNeel\Rhinoceros\" + rhino + @".0\Global Options\Plug-ins\" + guid;

        public string ProtectionKeyPath => ProtectionKey(Rhino, Guid);

        public static string LoadModeLabel(int? mode)
        {
            switch (mode)
            {
                case null: return "";
                case 1: return "At startup";
                case 2: return "When needed";
                case 10: return "When needed (Options)";
                default: return "Mode " + mode;
            }
        }
    }

    /// <summary>
    /// One plug-in as the user thinks of it: a Yak package (for one Rhino version), a Grasshopper Libraries folder
    /// (for every Rhino), or an .rhp from the registry.
    /// </summary>
    public sealed class PluginEntry
    {
        /// <summary>Stable id: survives package updates and on/off changes. Used by profiles.</summary>
        public string Key { get; set; }

        public string Name { get; set; }
        public PluginKinds Kinds { get; set; }
        public PluginOrigin Origin { get; set; }
        public PluginSource Source { get; set; }

        /// <summary>"0.7.1" for a package (the active one), the assembly's file version otherwise.</summary>
        public string Version { get; set; }

        public string Authors { get; set; }
        public string Description { get; set; }

        /// <summary>The website in manifest.yml.</summary>
        public string Url { get; set; }

        /// <summary>The package name to ask yak.rhino3d.com about (null when not from Yak).</summary>
        public string YakName { get; set; }

        /// <summary>The plug-in's own folder (a package's active version, a Libraries subfolder); null when shared.</summary>
        public string Folder { get; set; }

        /// <summary>The full path: the main file, or the folder.</summary>
        public string Location { get; set; }

        /// <summary>
        /// <see cref="Location"/> from a known place: "Packages 9.0\Heron\0.5.2", "Libraries\Elk", "Rhino 9\Plug-ins\X.rhp".
        /// </summary>
        public string ShortLocation { get; set; }

        /// <summary>For a .ghlink: the .ghlink file. For a developer folder: grasshopper_kernel.xml.</summary>
        public string SourceFile { get; set; }

        public List<string> GhaFiles { get; } = new List<string>();

        /// <summary>
        /// For a plug-in made only of .ghuser / .ghpy files: those files by their on name (X.ghuser). Off = renamed to
        /// X.ghuser.disabled. Empty when the plug-in also has a .gha or .rhp (those are switched instead).
        /// </summary>
        public List<string> ObjectFiles { get; } = new List<string>();

        /// <summary>
        /// The object files sit in a folder every Rhino reads (Libraries, a .ghlink or developer folder): renaming them
        /// switches the plug-in in all those Rhinos at once. Package folders belong to one Rhino.
        /// </summary>
        public bool SwitchesAllRhinos => ObjectFiles.Count > 0 && Source != PluginSource.YakPackage;
        public List<RhpRecord> Rhps { get; } = new List<RhpRecord>();

        /// <summary>.noN files found next to its .gha files (by this app, Cigarra or by hand).</summary>
        public List<string> Markers { get; } = new List<string>();

        /// <summary>State per Rhino major version; its keys are the Rhinos that load (or would load) it.</summary>
        public SortedDictionary<int, PluginState> States { get; } = new SortedDictionary<int, PluginState>();

        /// <summary>Things worth telling: an old copy registered, no manifest.txt, other versions left on disk.</summary>
        public List<string> Notes { get; } = new List<string>();

        /// <summary>Other places with a .gha of the same name loaded by the same Rhino: Grasshopper warns and loads one.</summary>
        public List<string> Duplicates { get; } = new List<string>();

        public ExampleSet Examples { get; set; } = ExampleSet.None;

        /// <summary>
        /// Rhinos where a Yak package is on only because an update brought a new version folder without the marker the
        /// older version had. The window stages it off again (the user still clicks Apply).
        /// </summary>
        public SortedSet<int> OffBeforeUpdate { get; } = new SortedSet<int>();

        /// <summary>Per Rhino: did the last session load it (from the load-check plug-in)? No key = not known.</summary>
        public SortedDictionary<int, bool> Loaded { get; } = new SortedDictionary<int, bool>();

        /// <summary>Something here can be turned on or off: a .gha or a registered .rhp whose file is on disk.</summary>
        public bool CanToggle(int rhino) =>
            States.TryGetValue(rhino, out PluginState s) && s != PluginState.Missing
            && (GhaFiles.Count > 0 || ObjectFiles.Count > 0 || Rhps.Any(r => r.Rhino == rhino));

        /// <summary>On, Off or Partial from the parts that can be switched: each .gha (its marker) and each .rhp.</summary>
        public static PluginState Combine(int offCount, int total) =>
            offCount == 0 ? PluginState.On : offCount >= total ? PluginState.Off : PluginState.Partial;

        public IReadOnlyList<int> Rhinos => States.Keys.ToList();

        public bool IsOn(int rhino) => States.TryGetValue(rhino, out PluginState s) && s != PluginState.Off;

        public bool HasGha => (Kinds & PluginKinds.Gha) != 0;
        public bool HasRhp => (Kinds & PluginKinds.Rhp) != 0;

        public bool HasObjects => (Kinds & PluginKinds.Objects) != 0;

        /// <summary>Has Grasshopper content: .gha files or user objects.</summary>
        public bool IsGrasshopper => HasGha || HasObjects;

        public string KindLabel =>
            HasGha && HasRhp ? "GH + Rhino" : HasGha ? "GH" : HasRhp && HasObjects ? "GH + Rhino" : HasRhp ? "Rhino"
            : HasObjects ? "GH objects" : "—";

        public string OriginLabel => Origin == PluginOrigin.Yak ? "Package Manager" : Origin.ToString();

        public string RhinoLabel => string.Join(" ", States.Keys);

        /// <summary>"7:on 9:off" (for the report).</summary>
        public string StateLabel => string.Join(" ", States.Select(s => s.Key + ":" + s.Value.ToString().ToLowerInvariant()));

        public string LoadModeLabel =>
            string.Join(", ", Rhps.Select(r => RhpRecord.LoadModeLabel(r.LoadMode)).Where(t => t.Length > 0).Distinct());

        public string UpdateUrl => Rhps.Select(r => r.UpdateUrl).FirstOrDefault(IsWebLink);

        public string Guid => string.Join(", ", Rhps.Select(r => r.Guid).Distinct(StringComparer.OrdinalIgnoreCase));

        public static bool IsWebLink(string url) =>
            !string.IsNullOrWhiteSpace(url) && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                                                 || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        public override string ToString() => Name + " [" + KindLabel + ", " + Origin + ", Rhino " + RhinoLabel + "]";
    }
}
