using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Input;
using Grid.GhPluginManager.Core;

namespace Grid.GhPluginManager.UI
{
    /// <summary>
    /// One Rhino version of a row: "9", greyed and struck through when the plug-in is off there. Clicking it stages
    /// the opposite (a black outline until Apply).
    /// </summary>
    public sealed class RhinoCell : ObservableObject
    {
        readonly PluginRow _row;
        readonly string _marker;

        public RhinoCell(PluginRow row, int rhino, PluginState state, string marker, bool present = true)
        {
            _row = row;
            Rhino = rhino;
            State = state;
            _marker = marker;
            IsPresent = present;
            Toggle = new RelayCommand(_ => _row.Click(Rhino), _ => CanToggle);
        }

        /// <summary>False for an empty slot: the plug-in is not installed for this Rhino (keeps the columns lined up).</summary>
        public bool IsPresent { get; }

        public int Rhino { get; }

        /// <summary>The state on disk.</summary>
        public PluginState State { get; }

        public string Text => Rhino.ToString();
        public bool CanToggle => _row.Entry.CanToggle(Rhino);
        public bool? Pending => _row.PendingFor(Rhino);
        public bool IsPending => Pending.HasValue;
        public bool IsOff => Pending.HasValue ? !Pending.Value : State == PluginState.Off;
        public bool IsPartial => !Pending.HasValue && State == PluginState.Partial;
        public bool IsMissing => State == PluginState.Missing;
        public ICommand Toggle { get; }

        public string ToolTip
        {
            get
            {
                if (!IsPresent)
                    return null;
                string text = "Rhino " + Rhino + ": " + Describe();
                if (_row.Entry.Loaded.TryGetValue(Rhino, out bool loaded))
                    text += "\nLast session: " + (loaded ? "loaded" : "not loaded") + ".";
                if (Pending.HasValue)
                    return text + "\nPending: " + _row.Describe(Rhino) + "\nClick again to undo. Nothing is written until Apply.";
                if (CanToggle)
                    return text + "\nClick to turn it " + (State == PluginState.On ? "off" : "on") + " (written when you click Apply).";
                return text;
            }
        }

        /// <summary>The state on disk in words.</summary>
        public string Describe()
        {
            bool rhp = _row.Entry.Rhps.Any(r => r.Rhino == Rhino);
            bool gha = _row.Entry.GhaFiles.Count > 0;
            var parts = new List<string>();
            if (gha)
                parts.Add(_marker + " marker next to every .gha");
            if (rhp)
                parts.Add("Rhino's plug-in setting (Options › Plug-ins)");
            if (_row.Entry.ObjectFiles.Count > 0)
                parts.Add(".ghuser/.ghpy renamed to *.disabled");
            string how = string.Join(" + ", parts)
                         + (_row.Entry.SwitchesAllRhinos ? "; switches every Rhino that reads this folder together" : "");
            switch (State)
            {
                case PluginState.Off: return "off (" + how + ")";
                case PluginState.Partial: return "partly off (only some parts are off: " + how + ")";
                case PluginState.Missing: return "registered, but the file is not on disk";
                default: return "loads";
            }
        }

        public void Changed()
        {
            Raise(nameof(Pending));
            Raise(nameof(IsPending));
            Raise(nameof(IsOff));
            Raise(nameof(IsPartial));
            Raise(nameof(ToolTip));
        }
    }

    /// <summary>One plug-in in the list, with the on/off changes staged for it (one per Rhino version).</summary>
    public sealed class PluginRow : ObservableObject
    {
        readonly SortedDictionary<int, bool> _pending = new SortedDictionary<int, bool>();
        readonly Func<StagedChange, string> _describe;
        readonly Action _changed;

        /// <param name="describe">What Apply will do for a change (the planner).</param>
        /// <param name="changed">Called after each stage or unstage (the window recounts).</param>
        /// <param name="columns">The Rhino versions shown as columns: one slot each, empty where it is not installed.</param>
        /// <param name="click">A click on a switch (the window may apply it to every selected row); default: <see cref="Toggle"/>.</param>
        public PluginRow(PluginEntry entry, IReadOnlyList<RhinoInstall> installs, Func<StagedChange, string> describe = null,
            Action changed = null, IReadOnlyList<int> columns = null, Action<PluginRow, int> click = null)
        {
            Entry = entry;
            _describe = describe ?? (c => "turn " + (c.TurnOn ? "on" : "off"));
            _changed = changed ?? (() => { });
            _click = click ?? ((r, rhino) => r.Toggle(rhino));
            Cells = entry.States.Select(s => new RhinoCell(this, s.Key, s.Value,
                installs.FirstOrDefault(i => i.Major == s.Key)?.MarkerExtension ?? ".no" + s.Key)).ToList();
            Slots = (columns ?? entry.States.Keys.ToList())
                .Select(r => Cells.FirstOrDefault(c => c.Rhino == r) ?? new RhinoCell(this, r, PluginState.Missing, null, false))
                .ToList();
        }

        readonly Action<PluginRow, int> _click;

        /// <summary>One per column, in column order; empty slots where the plug-in is not installed.</summary>
        public IReadOnlyList<RhinoCell> Slots { get; }

        public void Click(int rhino) => _click(this, rhino);

        /// <summary>What the switch shows for this Rhino: the pending change, else the state on disk (partly off = on).</summary>
        public bool ShownOn(int rhino) => PendingFor(rhino) ?? Entry.IsOn(rhino);

        public bool HasChange => _pending.Count > 0;

        public bool? PendingFor(int rhino) => _pending.TryGetValue(rhino, out bool on) ? on : (bool?)null;

        public IEnumerable<StagedChange> Changes => _pending.Select(p => new StagedChange(Entry, p.Key, p.Value));

        public string Describe(int rhino) =>
            _pending.TryGetValue(rhino, out bool on) ? _describe(new StagedChange(Entry, rhino, on)) : null;

        public string PendingToolTip => HasChange ? string.Join("\n", _pending.Keys.Select(Describe)) : null;

        /// <summary>Click on a Rhino cell: undo its pending change, or stage the opposite of what is on disk.</summary>
        public void Toggle(int rhino)
        {
            if (_pending.ContainsKey(rhino))
                Unstage(rhino);
            else if (Entry.CanToggle(rhino))
                Stage(rhino, Entry.States[rhino] != PluginState.On);
        }

        /// <summary>The Rhino versions one switch changes: all of them for user objects in a shared folder.</summary>
        IEnumerable<int> Together(int rhino) => Entry.SwitchesAllRhinos ? Entry.Rhinos : new[] { rhino };

        /// <summary>Stages on or off for one Rhino; nothing when that is already the state on disk.</summary>
        public void Stage(int rhino, bool on)
        {
            if (!Entry.CanToggle(rhino))
                return;
            foreach (int r in Together(rhino).Where(Entry.CanToggle))
            {
                PluginState disk = Entry.States[r];
                if (on && disk == PluginState.On || !on && disk == PluginState.Off)
                    _pending.Remove(r);
                else
                    _pending[r] = on;
            }
            Notify();
        }

        public void Unstage(int? rhino = null)
        {
            if (rhino.HasValue)
                foreach (int r in Together(rhino.Value))
                    _pending.Remove(r);
            else
                _pending.Clear();
            Notify();
        }

        void Notify()
        {
            foreach (RhinoCell c in Cells)
                c.Changed();
            Raise(nameof(HasChange));
            Raise(nameof(PendingToolTip));
            _changed();
        }

        public PluginEntry Entry { get; }
        public IReadOnlyList<RhinoCell> Cells { get; }

        public string Name => Entry.Name;
        public string KindLabel => Entry.KindLabel;
        public string OriginLabel => Entry.OriginLabel;
        public string Version => Entry.Version ?? "";
        public bool IsYak => Entry.Origin == PluginOrigin.Yak;

        public bool IsOffBeforeUpdate => Entry.OffBeforeUpdate.Count > 0;

        YakUpdate _update;

        /// <summary>What yak.rhino3d.com offers (from the cache); null for plug-ins not from the Package Manager.</summary>
        public YakUpdate Update
        {
            get => _update;
            set
            {
                _update = value;
                Raise(nameof(Update));
                Raise(nameof(HasUpdate));
                Raise(nameof(UpdateLabel));
                Raise(nameof(UpdateToolTip));
            }
        }

        public bool HasUpdate => _update?.Newer != null;
        public string UpdateLabel => HasUpdate ? "UPDATE " + _update.Newer : null;

        public string UpdateToolTip
        {
            get
            {
                if (_update == null)
                    return null;
                var lines = new List<string>();
                if (_update.Newer != null)
                    lines.Add("Version " + _update.Newer + " is on the package server (installed: " + _update.Current + ").");
                if (_update.NeedsNewerRhino != null)
                    lines.Add("Version " + _update.NeedsNewerRhino + " needs a newer Rhino than " + string.Join(", ", Entry.Rhinos) + ".");
                if (_update.Newer != null)
                    lines.Add("Install it with Rhino's Package Manager (_PackageManager).");
                lines.Add("Checked " + _update.Checked.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + ".");
                return string.Join("\n", lines);
            }
        }

        /// <summary>food4rhino search for the plug-in's name (food4rhino has no API: a link is all it gets).</summary>
        public string Food4RhinoSearch => "https://www.food4rhino.com/en/search?search_api_fulltext=" + Uri.EscapeDataString(Entry.YakName ?? Entry.Name);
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
                lines.AddRange(Cells.Where(c => c.State != PluginState.On).Select(c => "Rhino " + c.Rhino + ": " + c.Describe()));
                lines.AddRange(Entry.Duplicates.Select(d => "Duplicate: " + d));
                lines.AddRange(Entry.Notes);
                if (Entry.Markers.Count > 0)
                    lines.Add("Markers: " + string.Join(", ", Entry.Markers.Select(Path.GetFileName)));
                return lines.Count > 0 ? string.Join("\n", lines) : null;
            }
        }

        public string LocationToolTip => Entry.Location;
        public string PathToolTip => Entry.Location + "\nClick to open the folder.";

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
