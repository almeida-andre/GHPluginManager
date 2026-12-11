using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Grid.GhPluginManager.Core;

namespace Grid.GhPluginManager.UI
{
    /// <summary>One Rhino version of a row: "9", greyed and struck through when the plug-in is off there.</summary>
    public sealed class RhinoCell
    {
        public RhinoCell(int rhino, PluginState state, string marker)
        {
            Rhino = rhino;
            State = state;
            ToolTip = "Rhino " + rhino + ": " + Describe(state, marker);
        }

        public int Rhino { get; }
        public PluginState State { get; }
        public string Text => Rhino.ToString();
        public string ToolTip { get; }
        public bool IsOff => State == PluginState.Off;
        public bool IsPartial => State == PluginState.Partial;
        public bool IsMissing => State == PluginState.Missing;

        static string Describe(PluginState state, string marker)
        {
            switch (state)
            {
                case PluginState.Off: return "off (" + marker + " marker next to every .gha)";
                case PluginState.Partial: return "partly off (" + marker + " next to some of its .gha files)";
                case PluginState.Missing: return "registered, but the file is not on disk";
                default: return "loads";
            }
        }
    }

    /// <summary>One plug-in in the list. Read-only in this version.</summary>
    public sealed class PluginRow : ObservableObject
    {
        public PluginRow(PluginEntry entry, IReadOnlyList<RhinoInstall> installs)
        {
            Entry = entry;
            Cells = entry.States.Select(s => new RhinoCell(s.Key, s.Value,
                installs.FirstOrDefault(i => i.Major == s.Key)?.MarkerExtension ?? ".no" + s.Key)).ToList();
        }

        public PluginEntry Entry { get; }
        public IReadOnlyList<RhinoCell> Cells { get; }

        public string Name => Entry.Name;
        public string KindLabel => Entry.KindLabel;
        public string OriginLabel => Entry.OriginLabel;
        public string Version => Entry.Version ?? "";
        public bool IsYak => Entry.Origin == PluginOrigin.Yak;

        public bool AnyOff => Entry.States.Values.Any(s => s == PluginState.Off);
        public bool AnyPartial => Entry.States.Values.Any(s => s == PluginState.Partial);
        public bool AnyMissing => Entry.States.Values.Any(s => s == PluginState.Missing);
        public bool IsDuplicate => Entry.Duplicates.Count > 0;
        public bool HasNotes => Entry.Notes.Count > 0;
        public bool NeedsAttention => IsDuplicate || AnyMissing || HasNotes || AnyPartial;

        public bool HasExamples => Entry.Examples.Any;
        public string ExamplesLabel => Entry.Examples.Label;
        public int ExampleCount => Entry.Examples.Files.Count + (Entry.Examples.Folders.Count > 0 ? 1 : 0);

        public bool HasWebsite => WebsiteUrl != null;
        public string WebsiteUrl => PluginEntry.IsWebLink(Entry.Url) ? Entry.Url : Entry.UpdateUrl;

        public string LocationText => ShortPath(Entry.ShortLocation ?? Entry.Location);

        public string NameToolTip
        {
            get
            {
                var lines = new List<string> { Entry.Name + (Entry.Version != null ? "  " + Entry.Version : "") };
                if (!string.IsNullOrWhiteSpace(Entry.Description))
                    lines.Add(Wrap(Entry.Description));
                if (!string.IsNullOrWhiteSpace(Entry.Authors))
                    lines.Add("By " + Entry.Authors);
                lines.Add("");
                lines.Add("Type: " + KindLabel + (Entry.GhaFiles.Count > 1 ? " (" + Entry.GhaFiles.Count + " .gha files)" : ""));
                lines.Add("Found in: " + SourceLabel);
                if (Entry.LoadModeLabel.Length > 0)
                    lines.Add("Rhino loads it: " + Entry.LoadModeLabel);
                if (Entry.Guid.Length > 0)
                    lines.Add("Plug-in id: " + Entry.Guid);
                if (Entry.YakName != null)
                    lines.Add("Package: " + Entry.YakName);
                return string.Join("\n", lines);
            }
        }

        string SourceLabel
        {
            get
            {
                switch (Entry.Source)
                {
                    case PluginSource.YakPackage: return "Package Manager folder";
                    case PluginSource.GhLibraries: return "Grasshopper Libraries folder";
                    case PluginSource.GhLink: return "folder named in " + Path.GetFileName(Entry.SourceFile);
                    case PluginSource.GhDeveloperFolder: return "Grasshopper developer folder (Developer Settings)";
                    default: return "Rhino's plug-in list (registry, " + string.Join(", ", Entry.Rhps.Select(r => r.Hive).Distinct()) + ")";
                }
            }
        }

        public string OriginToolTip
        {
            get
            {
                switch (Entry.Origin)
                {
                    case PluginOrigin.Yak: return "Installed with Rhino's Package Manager (Yak)";
                    case PluginOrigin.Manual: return "Copied by hand (not from the Package Manager)";
                    case PluginOrigin.Installer: return "Installed by the vendor's installer";
                    default: return "Ships with Rhino";
                }
            }
        }

        public string StatusToolTip
        {
            get
            {
                var lines = new List<string>();
                lines.AddRange(Cells.Where(c => c.State != PluginState.On).Select(c => c.ToolTip));
                lines.AddRange(Entry.Duplicates.Select(d => "Duplicate: " + d));
                lines.AddRange(Entry.Notes);
                if (Entry.Markers.Count > 0)
                    lines.Add("Markers: " + string.Join(", ", Entry.Markers.Select(Path.GetFileName)));
                return lines.Count > 0 ? string.Join("\n", lines) : null;
            }
        }

        public string LocationToolTip => Entry.Location;

        public string ExamplesToolTip
        {
            get
            {
                ExampleSet ex = Entry.Examples;
                if (!ex.Any)
                    return null;
                var lines = new List<string> { "Open " + ex.OpenFolder };
                if (ex.Folders.Count > 0)
                    lines.Add(ex.Folders.Count + (ex.Folders.Count == 1 ? " examples folder" : " examples folders"));
                foreach (string f in ex.Files.Take(8))
                    lines.Add("  " + PathUtil.Relative(f, Entry.Folder));
                if (ex.Files.Count > 8)
                    lines.Add("  … and " + (ex.Files.Count - 8) + " more");
                return string.Join("\n", lines);
            }
        }

        /// <summary>Shows the user's folders as %APPDATA% so the useful end of the path fits.</summary>
        static string ShortPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return "";
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(appData) && path.StartsWith(appData, StringComparison.OrdinalIgnoreCase))
                return "%APPDATA%" + path.Substring(appData.Length);
            return path;
        }

        static string Wrap(string text)
        {
            string t = text.Trim();
            return t.Length > 300 ? t.Substring(0, 300) + "…" : t;
        }
    }
}
