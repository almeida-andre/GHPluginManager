using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using Grid.GhPluginManager.Core;

namespace Grid.GhPluginManager.UI
{
    public enum KindFilter { All, Gha, Rhp }

    public enum OriginFilter { ThirdParty, All, Yak, Manual, Installer, McNeel }

    public enum StateFilter { Any, On, Off, Pending, Updates, Examples, Attention }

    public sealed class Option<T>
    {
        public Option(T value, string label)
        {
            Value = value;
            Label = label;
        }

        public T Value { get; }
        public string Label { get; }

        /// <summary>The theme's combo box shows the selected item's text, not DisplayMemberPath.</summary>
        public override string ToString() => Label;
    }

    /// <summary>A Rhino version chip: choose it to show only the plug-ins that Rhino loads. None chosen = all.</summary>
    public sealed class RhinoChip : ObservableObject
    {
        readonly Action _changed;
        bool _isChecked;

        public RhinoChip(int rhino, RhinoInstall install, int count, Action changed)
        {
            Rhino = rhino;
            Install = install;
            Count = count;
            _changed = changed;
        }

        public int Rhino { get; }
        public RhinoInstall Install { get; }
        public int Count { get; }
        public bool IsInstalled => Install != null;
        public string Label => "Rhino " + Rhino;

        public string ToolTip => Install != null
            ? "Rhino " + Install.Version + " — " + Install.InstallDir + "\nGrasshopper skips X.gha when X" + Install.MarkerExtension + " is next to it."
            : "Rhino " + Rhino + " is not installed on this computer.";

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (Set(ref _isChecked, value))
                    _changed();
            }
        }
    }

    /// <summary>
    /// The window: scan, filters, list. Clicking a Rhino cell only stages a change; Apply writes them all (markers next
    /// to the .gha files, Rhino's per-user setting for the .rhp files), with at most one administrator prompt.
    /// </summary>
    public sealed class MainViewModel : ObservableObject
    {
        readonly IPluginHost _host;
        ScanResult _scan;
        string _search = "";
        KindFilter _kind = KindFilter.All;
        Option<OriginFilter> _originOption;
        Option<StateFilter> _stateOption;
        string _sortKey = "Name";
        bool _sortDescending;
        string _status;
        string _reportTitle;
        bool _batch;

        public MainViewModel(IPluginHost host)
        {
            _host = host;
            OriginOptions = new[]
            {
                new Option<OriginFilter>(OriginFilter.ThirdParty, "Third-party (not McNeel)"),
                new Option<OriginFilter>(OriginFilter.All, "Every origin"),
                new Option<OriginFilter>(OriginFilter.Yak, "Package Manager"),
                new Option<OriginFilter>(OriginFilter.Manual, "Copied by hand"),
                new Option<OriginFilter>(OriginFilter.Installer, "Vendor installer"),
                new Option<OriginFilter>(OriginFilter.McNeel, "McNeel (ships with Rhino)"),
            };
            StateOptions = new[]
            {
                new Option<StateFilter>(StateFilter.Any, "Any state"),
                new Option<StateFilter>(StateFilter.On, "On"),
                new Option<StateFilter>(StateFilter.Off, "Off or partly off"),
                new Option<StateFilter>(StateFilter.Pending, "Pending changes"),
                new Option<StateFilter>(StateFilter.Updates, "Update available"),
                new Option<StateFilter>(StateFilter.Examples, "Has examples"),
                new Option<StateFilter>(StateFilter.Attention, "Needs attention"),
            };
            _originOption = OriginOptions[0];
            _stateOption = StateOptions[0];
            Shown = CollectionViewSource.GetDefaultView(Rows);
            Shown.Filter = o => Matches((PluginRow)o);
            Refresh = new RelayCommand(_ => Load());
            Sort = new RelayCommand(p => SortBy((string)p));
            Apply = new RelayCommand(_ => ApplyChanges(), _ => PendingCount > 0);
            Discard = new RelayCommand(_ => DiscardChanges(), _ => PendingCount > 0);
            DismissReport = new RelayCommand(_ => ReportTitle = null);
            CheckUpdates = new RelayCommand(_ => StartUpdateCheck(true), _ => !_checking && _host.Updates != null);
            SaveProfile = new RelayCommand(_ => SaveNewProfile());
            UpdateProfile = new RelayCommand(_ => UpdateSelectedProfile(), _ => SelectedProfile != null);
            RenameProfile = new RelayCommand(_ => RenameSelectedProfile(), _ => SelectedProfile != null);
            ApplyProfile = new RelayCommand(_ => StageSelectedProfile(), _ => SelectedProfile != null);
            Profiles.CollectionChanged += (s, e) => Raise(nameof(HasNoProfiles));
            LoadProfiles();
            // The panel takes width from the list: open it on its own only when there is a profile to show.
            _showProfiles = Profiles.Count > 0;
            Load();
            // At most once a day on its own: only names not asked in the last 24 hours.
            // Queued, not called: before Application.Run there is no SynchronizationContext to bring the answer back to.
            if (_host.Updates != null && _host.Updates.AnyStale(YakNames()))
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => StartUpdateCheck(false)));
        }

        bool _checking;

        public ICommand CheckUpdates { get; }

        public string CheckUpdatesLabel => _checking ? "Checking…" : "Check updates";

        IEnumerable<string> YakNames() => Rows.Select(r => r.Entry.YakName).Where(n => !string.IsNullOrEmpty(n));

        /// <summary>Asks the package server in the background, then shows what it found.</summary>
        void StartUpdateCheck(bool force)
        {
            YakUpdateChecker checker = _host.Updates;
            List<string> names = YakNames().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (checker == null || names.Count == 0 || _checking)
                return;
            _checking = true;
            Raise(nameof(CheckUpdatesLabel));
            CommandManager.InvalidateRequerySuggested();
            System.Threading.Tasks.Task.Run(() => checker.Refresh(names, force)).ContinueWith(t =>
            {
                _checking = false;
                Raise(nameof(CheckUpdatesLabel));
                CommandManager.InvalidateRequerySuggested();
                List<string> failed = t.Exception == null ? t.Result : new List<string> { t.Exception.GetBaseException().Message };
                ShowUpdates();
                int updates = Rows.Count(r => r.HasUpdate);
                int unknown = Rows.Count(r => r.Update?.NotOnServer == true);
                Status = (updates == 0 ? "No updates" : updates + (updates == 1 ? " update" : " updates")) + " available · checked "
                         + names.Count + " packages" + (unknown > 0 ? " (" + unknown + " not on the package server)" : "")
                         + (failed.Count > 0 ? " · " + failed.Count + " could not be checked: " + failed[0] : "") + ".";
            }, System.Threading.Tasks.TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>Puts what the cache knows on each Package Manager row (no network).</summary>
        void ShowUpdates()
        {
            YakUpdateChecker checker = _host.Updates;
            if (checker == null || _scan == null)
                return;
            foreach (PluginRow r in Rows.Where(r => r.Entry.YakName != null && r.Entry.Origin == PluginOrigin.Yak))
            {
                RhinoInstall install = _scan.Installs.FirstOrDefault(i => r.Entry.States.ContainsKey(i.Major));
                r.Update = install == null ? null : checker.For(r.Entry.YakName, r.Entry.Version, install);
            }
            if (_stateOption.Value == StateFilter.Updates)
                Update();
        }

        /// <summary>
        /// Asks the user to confirm (the window shows a message box; the sandbox and tests answer yes). Used before
        /// deleting markers that another tool wrote.
        /// </summary>
        public Func<string, bool> Confirm { get; set; } = _ => true;

        public ICommand Apply { get; }
        public ICommand Discard { get; }
        public ICommand DismissReport { get; }

        public int PendingCount => Rows.Sum(r => r.Changes.Count());

        public string ApplyLabel => PendingCount > 0 ? "Apply (" + PendingCount + ")" : "Apply";

        public string Status
        {
            get => _status;
            private set => Set(ref _status, value);
        }

        /// <summary>Changes the last Apply could not make, one line each.</summary>
        public ObservableCollection<string> ReportLines { get; } = new ObservableCollection<string>();

        public string ReportTitle
        {
            get => _reportTitle;
            private set
            {
                if (Set(ref _reportTitle, value))
                    Raise(nameof(HasReport));
            }
        }

        public bool HasReport => _reportTitle != null;

        public ObservableCollection<PluginRow> Rows { get; } = new ObservableCollection<PluginRow>();
        public ObservableCollection<RhinoChip> Rhinos { get; } = new ObservableCollection<RhinoChip>();
        public ICollectionView Shown { get; }

        public IReadOnlyList<Option<OriginFilter>> OriginOptions { get; }
        public IReadOnlyList<Option<StateFilter>> StateOptions { get; }

        public ICommand Refresh { get; }
        public ICommand Sort { get; }

        public string Search
        {
            get => _search;
            set
            {
                if (Set(ref _search, value ?? ""))
                    Update();
            }
        }

        public KindFilter Kind
        {
            get => _kind;
            set
            {
                if (Set(ref _kind, value))
                {
                    Raise(nameof(KindAll));
                    Raise(nameof(KindGha));
                    Raise(nameof(KindRhp));
                    Update();
                }
            }
        }

        // Segment buttons bind to these (a radio button needs one bool each).
        public bool KindAll { get => _kind == KindFilter.All; set { if (value) Kind = KindFilter.All; } }
        public bool KindGha { get => _kind == KindFilter.Gha; set { if (value) Kind = KindFilter.Gha; } }
        public bool KindRhp { get => _kind == KindFilter.Rhp; set { if (value) Kind = KindFilter.Rhp; } }

        public Option<OriginFilter> OriginOption
        {
            get => _originOption;
            set
            {
                if (value != null && Set(ref _originOption, value))
                    Update();
            }
        }

        public Option<StateFilter> StateOption
        {
            get => _stateOption;
            set
            {
                if (value != null && Set(ref _stateOption, value))
                    Update();
            }
        }

        public bool AllRhinosShown
        {
            get => Rhinos.All(c => !c.IsChecked);
            set
            {
                if (!value)
                    return;
                foreach (RhinoChip c in Rhinos)
                    c.IsChecked = false;
                Raise(nameof(AllRhinosShown));
            }
        }

        public string ShownText { get; private set; }
        public string EmptyText { get; private set; }
        public bool IsEmpty { get; private set; }
        public string ScanNote { get; private set; }
        public string ScanNoteToolTip { get; private set; }
        public string RhinoNote { get; private set; }

        /// <summary>"▲" or "▼" after the sorted column's title.</summary>
        public IReadOnlyDictionary<string, string> Arrows =>
            new[] { "Name", "Kind", "Origin", "Version", "Examples" }
                .ToDictionary(k => k, k => k == _sortKey ? (_sortDescending ? " ▼" : " ▲") : "");

        void Load()
        {
            HashSet<int> chosen = new HashSet<int>(Rhinos.Where(c => c.IsChecked).Select(c => c.Rhino));
            _scan = _host.Scan();
            Rows.Clear();
            _batch = true;
            // One switch column per Rhino version that has plug-ins, so the same version lines up in every row.
            List<int> columns = RhinoInstall.Supported.Where(r => _scan.Entries.Any(x => x.States.ContainsKey(r))).ToList();
            Columns.Clear();
            foreach (int r in columns)
                Columns.Add(r);
            foreach (PluginEntry e in _scan.Entries)
            {
                var row = new PluginRow(e, _scan.Installs, c => _host.Planner?.Describe(c), StagedChanged, columns, CellClicked);
                // A package update brought back a plug-in the user had turned off: stage it off again.
                foreach (int rhino in e.OffBeforeUpdate)
                    row.Stage(rhino, false);
                Rows.Add(row);
            }
            _batch = false;
            int restaged = Rows.Count(r => r.IsOffBeforeUpdate && r.HasChange);
            Status = restaged > 0
                ? restaged + (restaged == 1 ? " package was" : " packages were") + " turned off before an update brought "
                  + (restaged == 1 ? "it" : "them") + " back on. Staged off again: review, then Apply."
                : "Click a switch in the ON IN RHINO column to turn a plug-in on or off for that Rhino. Nothing is written until you click Apply.";
            RaiseCounts();
            ShowUpdates();

            Rhinos.Clear();
            foreach (int rhino in RhinoInstall.Supported)
            {
                RhinoInstall install = _scan.Installs.FirstOrDefault(i => i.Major == rhino);
                int count = Rows.Count(r => r.Entry.States.ContainsKey(rhino) && r.Entry.Origin != PluginOrigin.McNeel);
                Rhinos.Add(new RhinoChip(rhino, install, count, () =>
                {
                    Raise(nameof(AllRhinosShown));
                    Update();
                }));
            }
            foreach (RhinoChip c in Rhinos.Where(c => chosen.Contains(c.Rhino)))
                c.IsChecked = true;

            ScanNote = _scan.Problems.Count == 0 ? null
                : _scan.Problems.Count == 1 ? _scan.Problems[0]
                : _scan.Problems.Count + " things could not be read (point here for the list).";
            ScanNoteToolTip = _scan.Problems.Count > 1 ? string.Join("\n", _scan.Problems) : null;
            IReadOnlyList<int> running = _host.RunningRhinos();
            RhinoNote = running.Count == 0 ? null
                : (running.Contains(0) ? "Rhino" : "Rhino " + string.Join(", ", running.Where(r => r > 0))) + " is running. "
                  + "Changes take effect the next time it starts; .rhp changes wait until it is closed.";
            Raise(nameof(ScanNote));
            Raise(nameof(ScanNoteToolTip));
            Raise(nameof(RhinoNote));
            Raise(nameof(AllRhinosShown));
            ApplySort();
            Update();
        }

        void SortBy(string key)
        {
            _sortDescending = key == _sortKey ? !_sortDescending : key == "Examples";
            _sortKey = key;
            ApplySort();
            Raise(nameof(Arrows));
        }

        void ApplySort()
        {
            Func<PluginRow, object> by;
            switch (_sortKey)
            {
                case "Kind": by = r => r.KindLabel; break;
                case "Origin": by = r => r.OriginLabel; break;
                case "Version": by = r => r.Version; break;
                case "Examples": by = r => r.ExampleCount; break;
                default: by = r => r.Name; break;
            }
            List<PluginRow> sorted = (_sortDescending
                    ? Rows.OrderByDescending(by).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
                    : Rows.OrderBy(by).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase))
                .ThenBy(r => r.Entry.RhinoLabel).ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                int at = Rows.IndexOf(sorted[i]);
                if (at != i)
                    Rows.Move(at, i);
            }
        }

        IReadOnlyCollection<int> ChosenRhinos()
        {
            List<int> chosen = Rhinos.Where(c => c.IsChecked).Select(c => c.Rhino).ToList();
            return chosen.Count > 0 ? chosen : (IReadOnlyCollection<int>)RhinoInstall.Supported;
        }

        bool Matches(PluginRow r)
        {
            PluginEntry e = r.Entry;
            IReadOnlyCollection<int> rhinos = ChosenRhinos();
            if (!e.States.Keys.Any(rhinos.Contains))
                return false;
            if (_kind == KindFilter.Gha && !e.IsGrasshopper || _kind == KindFilter.Rhp && !e.HasRhp)
                return false;
            switch (_originOption.Value)
            {
                case OriginFilter.ThirdParty: if (e.Origin == PluginOrigin.McNeel) return false; break;
                case OriginFilter.Yak: if (e.Origin != PluginOrigin.Yak) return false; break;
                case OriginFilter.Manual: if (e.Origin != PluginOrigin.Manual) return false; break;
                case OriginFilter.Installer: if (e.Origin != PluginOrigin.Installer) return false; break;
                case OriginFilter.McNeel: if (e.Origin != PluginOrigin.McNeel) return false; break;
            }
            var states = e.States.Where(s => rhinos.Contains(s.Key)).Select(s => s.Value).ToList();
            switch (_stateOption.Value)
            {
                case StateFilter.On: if (!states.Any(s => s == PluginState.On)) return false; break;
                case StateFilter.Off: if (!states.Any(s => s == PluginState.Off || s == PluginState.Partial)) return false; break;
                case StateFilter.Pending: if (!r.HasChange) return false; break;
                case StateFilter.Updates: if (!r.HasUpdate) return false; break;
                case StateFilter.Examples: if (!r.HasExamples) return false; break;
                case StateFilter.Attention: if (!r.NeedsAttention) return false; break;
            }
            return TextFilter.Matches(_search, e.Name, e.Authors, e.Location, e.YakName, e.Description, e.Guid);
        }

        // ---------------------------------------------------------------- switch columns and selection

        /// <summary>The Rhino versions shown as switch columns (one per version that has plug-ins).</summary>
        public ObservableCollection<int> Columns { get; } = new ObservableCollection<int>();

        List<PluginRow> _selected = new List<PluginRow>();

        /// <summary>Rows selected in the list (Shift/Ctrl click); the window sets it.</summary>
        public IReadOnlyList<PluginRow> SelectedRows
        {
            get => _selected;
            set
            {
                _selected = value?.ToList() ?? new List<PluginRow>();
                Raise(nameof(SelectedRows));
            }
        }

        /// <summary>
        /// A click on a switch: toggles it, and when the row is one of several selected, gives every selected row the
        /// same state for that Rhino.
        /// </summary>
        public void CellClicked(PluginRow row, int rhino)
        {
            row.Toggle(rhino);
            if (_selected.Count < 2 || !_selected.Contains(row))
                return;
            bool on = row.ShownOn(rhino);
            int changed = StageAll(_selected.Where(r => r != row), rhino, on) + 1;
            Status = "Rhino " + rhino + ": " + changed + " selected plug-ins staged " + (on ? "on" : "off") + ". Review, then Apply.";
        }

        /// <summary>The column menu: turns the selected rows (or, with none selected, the rows shown) on or off in one Rhino.</summary>
        public void SetColumn(int rhino, bool on)
        {
            List<PluginRow> rows = (_selected.Count > 0 ? _selected : Shown.Cast<PluginRow>().ToList())
                .Where(r => r.Entry.CanToggle(rhino)).ToList();
            int changed = StageAll(rows, rhino, on);
            Status = "Rhino " + rhino + ": " + (changed == 0 ? "nothing to change"
                         : changed + (changed == 1 ? " plug-in" : " plug-ins") + " staged " + (on ? "on" : "off") + ". Review, then Apply") + ".";
        }

        /// <summary>"selected" or "shown": what the column menu acts on.</summary>
        public string ColumnTarget(int rhino)
        {
            List<PluginRow> rows = _selected.Count > 0 ? _selected : Shown.Cast<PluginRow>().ToList();
            int n = rows.Count(r => r.Entry.CanToggle(rhino));
            return n + (_selected.Count > 0 ? " selected" : " shown");
        }

        /// <summary>Stages <paramref name="on"/> in each row that can switch there; returns how many changed what they show.</summary>
        int StageAll(IEnumerable<PluginRow> rows, int rhino, bool on)
        {
            int changed = 0;
            _batch = true;
            try
            {
                foreach (PluginRow r in rows.Where(r => r.Entry.CanToggle(rhino)))
                {
                    if (r.ShownOn(rhino) != on)
                        changed++;
                    r.Stage(rhino, on);
                }
            }
            finally
            {
                _batch = false;
            }
            RaiseCounts();
            if (_stateOption.Value == StateFilter.Pending)
                Update();
            return changed;
        }

        // ---------------------------------------------------------------- profiles

        bool _showProfiles;
        Profile _selectedProfile;
        string _profileName = "";

        public ICommand SaveProfile { get; }
        public ICommand UpdateProfile { get; }
        public ICommand RenameProfile { get; }
        public ICommand ApplyProfile { get; }

        public ObservableCollection<Profile> Profiles { get; } = new ObservableCollection<Profile>();

        public bool ShowProfiles
        {
            get => _showProfiles;
            set => Set(ref _showProfiles, value);
        }

        public Profile SelectedProfile
        {
            get => _selectedProfile;
            set
            {
                if (Set(ref _selectedProfile, value))
                    Raise(nameof(HasSelectedProfile));
            }
        }

        public bool HasSelectedProfile => _selectedProfile != null;
        public bool HasNoProfiles => Profiles.Count == 0;

        /// <summary>Name typed for Save as new and Rename.</summary>
        public string ProfileName
        {
            get => _profileName;
            set => Set(ref _profileName, value ?? "");
        }

        void LoadProfiles()
        {
            Profiles.Clear();
            try
            {
                foreach (Profile p in _host.Profiles.Load())
                    Profiles.Add(p);
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException
                                       || ex is System.Runtime.Serialization.SerializationException)
            {
                Status = "Profiles could not be read (" + _host.Profiles.File + "): " + ex.Message;
            }
        }

        void StoreProfiles(string done)
        {
            try
            {
                _host.Profiles.Save(Profiles);
                Status = done;
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                Status = "Profiles could not be saved: " + ex.Message;
            }
        }

        Dictionary<PluginEntry, PluginRow> RowsByEntry() => Rows.ToDictionary(r => r.Entry);

        /// <summary>Each switchable cell of the rows shown, in the Rhino versions chosen, as the window shows it.</summary>
        List<StagedChange> ShownStates()
        {
            Dictionary<PluginEntry, PluginRow> rows = RowsByEntry();
            return ProfileLogic.ShownStates(Shown.Cast<PluginRow>().Select(r => r.Entry), ChosenRhinos(),
                (e, rhino) => rows[e].PendingFor(rhino)).ToList();
        }

        void SaveNewProfile()
        {
            string name = ProfileName.Trim();
            if (name.Length == 0)
            {
                Status = "Type a name for the new profile first.";
                return;
            }
            if (Profiles.Any(p => string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                Status = "A profile named \"" + name + "\" already exists: select it and click Update to replace it.";
                return;
            }
            List<StagedChange> states = ShownStates();
            if (states.Count == 0)
            {
                Status = "No plug-ins are shown: a profile saves the on/off state of the rows shown.";
                return;
            }
            Profile profile = ProfileLogic.Capture(name, states, DateTime.Now);
            InsertSorted(profile);
            SelectedProfile = profile;
            ProfileName = "";
            StoreProfiles("Profile \"" + name + "\" saved: " + Describe(profile) + ".");
        }

        void UpdateSelectedProfile()
        {
            Profile old = SelectedProfile;
            if (old == null)
                return;
            List<StagedChange> states = ShownStates();
            if (states.Count == 0)
            {
                Status = "No plug-ins are shown: a profile saves the on/off state of the rows shown.";
                return;
            }
            Profile profile = ProfileLogic.Capture(old.Name, states, DateTime.Now);
            Profiles[Profiles.IndexOf(old)] = profile;
            SelectedProfile = profile;
            StoreProfiles("Profile \"" + profile.Name + "\" updated: " + Describe(profile) + ".");
        }

        /// <summary>"14 plug-ins in Rhino 7 and 9 (9 on)".</summary>
        static string Describe(Profile p)
        {
            int plugins = p.Items.Select(i => i.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            List<int> rhinos = p.Items.Select(i => i.Rhino).Distinct().OrderBy(r => r).ToList();
            return plugins + (plugins == 1 ? " plug-in" : " plug-ins") + " in Rhino " + string.Join(" and ", rhinos)
                   + " (" + p.OnCount + " of " + p.Items.Count + " on)";
        }

        void RenameSelectedProfile()
        {
            Profile profile = SelectedProfile;
            string name = ProfileName.Trim();
            if (profile == null)
                return;
            if (name.Length == 0)
            {
                Status = "Type the new name in the box first.";
                return;
            }
            if (Profiles.Any(p => p != profile && string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                Status = "A profile named \"" + name + "\" already exists.";
                return;
            }
            string oldName = profile.Name;
            profile.Name = name;
            Profiles.Remove(profile);
            InsertSorted(profile);
            SelectedProfile = profile;
            ProfileName = "";
            StoreProfiles("Profile \"" + oldName + "\" renamed to \"" + name + "\".");
        }

        /// <summary>The window asks for confirmation before calling this.</summary>
        public void DeleteSelectedProfile()
        {
            Profile profile = SelectedProfile;
            if (profile == null)
                return;
            Profiles.Remove(profile);
            SelectedProfile = null;
            StoreProfiles("Profile \"" + profile.Name + "\" deleted.");
        }

        /// <summary>Stages the profile's states (writes nothing until Apply).</summary>
        public void StageSelectedProfile()
        {
            Profile profile = SelectedProfile;
            if (profile == null)
                return;
            Dictionary<PluginEntry, PluginRow> rows = RowsByEntry();
            ProfileLoad load = ProfileLogic.Load(profile, Rows.Select(r => r.Entry), (e, rhino) => rows[e].PendingFor(rhino));
            _batch = true;
            try
            {
                foreach (StagedChange c in load.Wanted)
                    rows[c.Entry].Stage(c.Rhino, c.TurnOn);
            }
            finally
            {
                _batch = false;
            }
            RaiseCounts();
            Update();
            string text = "Profile \"" + profile.Name + "\": "
                + (load.Changed == 0 ? "nothing to change"
                    : load.Changed + (load.Changed == 1 ? " change" : " changes") + " staged. Review, then Apply");
            if (load.NotInstalled > 0)
                text += " · " + load.NotInstalled + " of its items are not installed now";
            if (load.Locked > 0)
                text += " · " + load.Locked + " could not be switched";
            Status = text + ".";
        }

        void InsertSorted(Profile profile)
        {
            int i = 0;
            while (i < Profiles.Count && string.Compare(Profiles[i].Name, profile.Name, StringComparison.CurrentCultureIgnoreCase) < 0)
                i++;
            Profiles.Insert(i, profile);
        }

        void StagedChanged()
        {
            if (_batch)
                return;
            RaiseCounts();
            if (_stateOption.Value == StateFilter.Pending)
                Update();
        }

        void RaiseCounts()
        {
            Raise(nameof(PendingCount));
            Raise(nameof(ApplyLabel));
            CommandManager.InvalidateRequerySuggested();
        }

        void DiscardChanges()
        {
            _batch = true;
            foreach (PluginRow r in Rows)
                r.Unstage();
            _batch = false;
            RaiseCounts();
            Update();
            Status = "Pending changes discarded.";
        }

        void ApplyChanges()
        {
            List<StagedChange> changes = Rows.SelectMany(r => r.Changes).ToList();
            if (changes.Count == 0)
                return;

            List<string> foreign = changes.Where(c => c.TurnOn).SelectMany(c => _host.Planner.ForeignMarkers(c)).ToList();
            if (foreign.Count > 0 && !Confirm(
                    "Turning these on deletes " + foreign.Count + (foreign.Count == 1 ? " marker" : " markers")
                    + " that another tool (or a person) created, for example Cigarra:\n\n"
                    + string.Join("\n", foreign.Take(8).Select(System.IO.Path.GetFileName))
                    + (foreign.Count > 8 ? "\n… and " + (foreign.Count - 8) + " more" : "") + "\n\nDelete them?"))
            {
                Status = "Nothing applied.";
                return;
            }

            ApplyReport report;
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                report = _host.Apply(changes);
            }
            catch (Exception ex)
            {
                Status = "Apply failed: " + ex.Message;
                return;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            // Changes that were skipped stay staged, so the user can try again (or Discard).
            var retry = changes.Where(c => report.Skipped.Any(s => s.StartsWith(c.Entry.Name + " (Rhino " + c.Rhino + "):", StringComparison.Ordinal)))
                .Select(c => new { c.Entry.Key, c.Rhino, c.TurnOn }).ToList();
            Load();
            _batch = true;
            foreach (var r in retry)
                Rows.FirstOrDefault(x => x.Entry.Key == r.Key)?.Stage(r.Rhino, r.TurnOn);
            _batch = false;
            RaiseCounts();
            Update();

            ReportLines.Clear();
            foreach (string line in report.Skipped)
                ReportLines.Add(line);
            ReportTitle = report.Skipped.Count == 0 ? null : "NOT APPLIED (" + report.Skipped.Count + ")";
            Status = report.Summary + (report.Skipped.Count > 0 ? " The skipped changes are still pending." : "")
                     + (report.Done.Count > 0 ? " They take effect the next time Rhino starts." : "");
        }

        /// <summary>" · last session: Rhino 9 Dec 10 18:02 (GH Dec 10)", or nothing without the load-check plug-in.</summary>
        string LoadCheckText()
        {
            if (_scan == null || _scan.Sessions.Count == 0)
                return "";
            return " · last session: " + string.Join(", ", _scan.Sessions.OrderBy(s => s.Key).Select(s =>
                "Rhino " + s.Key + " " + When(s.Value.CapturedTime)
                + (s.Value.GhCapturedTime == null ? " (GH not opened)" : " (GH " + When(s.Value.GhCapturedTime) + ")")));
        }

        static string When(DateTime? utc) => utc == null ? "?" : utc.Value.ToLocalTime().ToString("MMM d HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        void Update()
        {
            Shown.Refresh();
            int shown = Shown.Cast<PluginRow>().Count();
            int examples = Shown.Cast<PluginRow>().Count(r => r.HasExamples);
            int total = Rows.Count(r => r.Entry.Origin != PluginOrigin.McNeel);
            ShownText = shown + (shown == 1 ? " plug-in" : " plug-ins") + " shown · " + examples + " with examples · "
                        + total + " third-party in all" + LoadCheckText();
            IsEmpty = shown == 0;
            EmptyText = Rows.Count == 0 ? "No plug-ins found." : "Nothing matches the search and filters.";
            Raise(nameof(ShownText));
            Raise(nameof(IsEmpty));
            Raise(nameof(EmptyText));
        }
    }
}
