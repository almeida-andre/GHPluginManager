using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// What one Rhino actually loaded in its last session, written by the load-check plug-in
    /// (Grid.GhPluginManager.Capture.rhp) to %LOCALAPPDATA%\Grid\GhPluginManager\loaded\rhino-&lt;major&gt;.json.
    /// This file is shared with the plug-in, so it holds no Rhino types.
    /// </summary>
    [DataContract]
    public sealed class LoadedSession
    {
        /// <summary>The Yak-style package folder the plug-in is installed in (hidden from the list).</summary>
        public const string PackageName = "grid-ghpm-loadcheck";

        /// <summary>The plug-in's id (its assembly Guid).</summary>
        public const string PlugInGuid = "6f1c3d52-8a47-4e0b-9b1e-2d7c5a9e4f10";

        [DataMember(Order = 1)] public int Major { get; set; }
        [DataMember(Order = 2)] public string RhinoVersion { get; set; }

        /// <summary>When the .rhp list was taken, "o" format (UTC).</summary>
        [DataMember(Order = 3)] public string Captured { get; set; }

        [DataMember(Order = 4)] public List<LoadedRhp> Rhps { get; set; } = new List<LoadedRhp>();

        /// <summary>When Grasshopper was last open in this Rhino; null if it never was since the plug-in was installed.</summary>
        [DataMember(Order = 5)] public string GhCaptured { get; set; }

        /// <summary>The .gha files Grasshopper loaded the last time it was open (kept when a session never opens GH).</summary>
        [DataMember(Order = 6)] public List<LoadedGha> Ghas { get; set; } = new List<LoadedGha>();

        public DateTime? CapturedTime => Time(Captured);
        public DateTime? GhCapturedTime => Time(GhCaptured);

        static DateTime? Time(string text) =>
            DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime t) ? t : (DateTime?)null;

        public static string FileFor(string folder, int major) => Path.Combine(folder, "rhino-" + major + ".json");

        public static LoadedSession Read(string file)
        {
            try
            {
                if (!File.Exists(file))
                    return null;
                using (FileStream fs = File.OpenRead(file))
                    return (LoadedSession)new DataContractJsonSerializer(typeof(LoadedSession)).ReadObject(fs);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException)
            {
                return null;
            }
        }

        public void Write(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = AtomicFile.TempFor(file);
            using (FileStream fs = File.Create(temp))
                new DataContractJsonSerializer(typeof(LoadedSession)).WriteObject(fs, this);
            AtomicFile.ReplaceWith(temp, file);
        }
    }

    [DataContract]
    public sealed class LoadedRhp
    {
        [DataMember(Order = 1)] public string Guid { get; set; }
        [DataMember(Order = 2)] public string Name { get; set; }
        [DataMember(Order = 3)] public string Path { get; set; }
        [DataMember(Order = 4)] public bool Loaded { get; set; }
        [DataMember(Order = 5)] public bool LoadProtected { get; set; }
    }

    [DataContract]
    public sealed class LoadedGha
    {
        [DataMember(Order = 1)] public string Name { get; set; }
        [DataMember(Order = 2)] public string Path { get; set; }
        [DataMember(Order = 3)] public string Version { get; set; }
    }
}
