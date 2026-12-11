using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace Grid.GhPluginManager.Core
{
    /// <summary>A named set of on/off states (one per plug-in and Rhino version), saved from the rows shown in the window.</summary>
    [DataContract]
    public sealed class Profile
    {
        [DataMember(Order = 1)] public string Name { get; set; }
        [DataMember(Order = 2)] public string Saved { get; set; }
        [DataMember(Order = 3)] public List<ProfileItem> Items { get; set; } = new List<ProfileItem>();

        public int OnCount => Items.Count(i => i.On);

        public int PluginCount => Items.Select(i => i.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        /// <summary>"12 plug-ins · Rhino 7 9 · 2026-11-11 10:15".</summary>
        public string Summary => PluginCount + (PluginCount == 1 ? " plug-in" : " plug-ins") + " · Rhino "
                                 + string.Join(" ", Items.Select(i => i.Rhino).Distinct().OrderBy(r => r)) + " · " + Saved;
    }

    [DataContract]
    public sealed class ProfileItem
    {
        /// <summary><see cref="PluginEntry.Key"/>: survives on/off changes and package updates.</summary>
        [DataMember(Order = 1)] public string Key { get; set; }

        /// <summary>Rhino major version (7, 8, 9) this state is for.</summary>
        [DataMember(Order = 2)] public int Rhino { get; set; }
        [DataMember(Order = 3)] public bool On { get; set; }

        /// <summary>For people reading the file; not used to match.</summary>
        [DataMember(Order = 4)] public string Name { get; set; }
    }

    [DataContract]
    sealed class ProfileFile
    {
        [DataMember(Order = 1)] public int Version { get; set; } = 1;
        [DataMember(Order = 2)] public List<Profile> Profiles { get; set; } = new List<Profile>();
    }

    /// <summary>Changes a profile asks for, compared with what is on disk now.</summary>
    public sealed class ProfileDiff
    {
        public List<StagedChange> Changes { get; } = new List<StagedChange>();

        /// <summary>Items of the profile found among the plug-ins installed now.</summary>
        public int Matched { get; set; }

        /// <summary>Items of the profile no longer installed, or no longer for that Rhino version (left alone).</summary>
        public int NotInstalled { get; set; }
    }

    /// <summary>What loading a profile stages: the wanted state of each cell it names, compared with what the window shows.</summary>
    public sealed class ProfileLoad
    {
        /// <summary>
        /// Cells whose shown state (pending first, then disk) differs from the profile, with the profile's state. Cells
        /// that already match are left alone, so a partly-off plug-in saved as "on" stays partly off.
        /// </summary>
        public List<StagedChange> Wanted { get; } = new List<StagedChange>();

        public int Changed => Wanted.Count;

        /// <summary>Cells that differ but cannot be switched (file missing, nothing to mark).</summary>
        public int Locked { get; set; }

        /// <summary>Items for a plug-in or Rhino version not installed now.</summary>
        public int NotInstalled { get; set; }
    }

    public static class ProfileLogic
    {
        /// <summary>
        /// The state the window shows for each switchable cell of these plug-ins, in these Rhino versions: a pending
        /// change first, then the state on disk (partly off counts as on).
        /// </summary>
        public static IEnumerable<StagedChange> ShownStates(IEnumerable<PluginEntry> entries, IReadOnlyCollection<int> rhinos,
            Func<PluginEntry, int, bool?> pending)
        {
            foreach (PluginEntry e in entries)
                foreach (int rhino in e.Rhinos.Where(r => rhinos.Contains(r) && e.CanToggle(r)))
                    yield return new StagedChange(e, rhino, pending(e, rhino) ?? e.IsOn(rhino));
        }

        /// <summary>What loading <paramref name="profile"/> stages. Plug-ins and Rhino versions it does not name are not touched.</summary>
        public static ProfileLoad Load(Profile profile, IEnumerable<PluginEntry> entries, Func<PluginEntry, int, bool?> pending)
        {
            var byKey = new Dictionary<string, PluginEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (PluginEntry e in entries)
                byKey[e.Key] = e;
            var load = new ProfileLoad();
            foreach (ProfileItem item in profile.Items)
            {
                if (!byKey.TryGetValue(item.Key, out PluginEntry entry) || !entry.Rhinos.Contains(item.Rhino))
                {
                    load.NotInstalled++;
                    continue;
                }
                bool shown = pending(entry, item.Rhino) ?? entry.IsOn(item.Rhino);
                if (!entry.CanToggle(item.Rhino))
                {
                    if (shown != item.On)
                        load.Locked++;
                    continue;
                }
                if (shown != item.On)
                    load.Wanted.Add(new StagedChange(entry, item.Rhino, item.On));
            }
            return load;
        }

        /// <summary>A profile with the given on/off state of each plug-in per Rhino version (what the switches show).</summary>
        public static Profile Capture(string name, IEnumerable<StagedChange> states, DateTime now)
        {
            var profile = new Profile { Name = name.Trim(), Saved = now.ToString("yyyy-MM-dd HH:mm") };
            foreach (StagedChange s in states)
                profile.Items.Add(new ProfileItem { Key = s.Entry.Key, Rhino = s.Rhino, On = s.TurnOn, Name = s.Entry.Name });
            return profile;
        }

        /// <summary>What applying the profile changes. Plug-ins not in the profile are not touched.</summary>
        public static ProfileDiff Compare(Profile profile, IEnumerable<PluginEntry> entries)
        {
            var byKey = new Dictionary<string, PluginEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (PluginEntry e in entries)
                byKey[e.Key] = e;
            var diff = new ProfileDiff();
            foreach (ProfileItem item in profile.Items)
            {
                if (!byKey.TryGetValue(item.Key, out PluginEntry entry) || !entry.Rhinos.Contains(item.Rhino))
                {
                    diff.NotInstalled++;
                    continue;
                }
                diff.Matched++;
                if (entry.IsOn(item.Rhino) != item.On)
                    diff.Changes.Add(new StagedChange(entry, item.Rhino, item.On));
            }
            return diff;
        }
    }

    /// <summary>Profiles saved as JSON (DataContractJsonSerializer: part of .NET, no extra DLL).</summary>
    public sealed class ProfileStore
    {
        public ProfileStore(string file)
        {
            File = file;
        }

        public string File { get; }

        /// <summary>Saved profiles, sorted by name. Empty when the file does not exist yet.</summary>
        public List<Profile> Load()
        {
            if (!System.IO.File.Exists(File))
                return new List<Profile>();
            using (FileStream fs = System.IO.File.OpenRead(File))
            {
                var data = (ProfileFile)new DataContractJsonSerializer(typeof(ProfileFile)).ReadObject(fs);
                return (data?.Profiles ?? new List<Profile>())
                    .Where(p => !string.IsNullOrWhiteSpace(p?.Name))
                    .Select(p => { p.Items = p.Items ?? new List<ProfileItem>(); return p; })
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();
            }
        }

        /// <summary>Writes a temporary file first, then replaces the old one: a crash never leaves half a file.</summary>
        public void Save(IEnumerable<Profile> profiles)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File));
            var data = new ProfileFile { Profiles = profiles.ToList() };
            string temp = AtomicFile.TempFor(File);
            using (FileStream fs = System.IO.File.Create(temp))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(fs, Encoding.UTF8, false, true))
            {
                new DataContractJsonSerializer(typeof(ProfileFile)).WriteObject(writer, data);
                writer.Flush();
            }
            AtomicFile.ReplaceWith(temp, File);
        }
    }
}
