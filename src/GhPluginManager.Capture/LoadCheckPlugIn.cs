using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Grid.GhPluginManager.Core;
using Rhino;
using Rhino.PlugIns;

[assembly: System.Runtime.InteropServices.Guid(LoadedSession.PlugInGuid)]
[assembly: PlugInDescription(DescriptionType.Organization, "GRID")]
[assembly: PlugInDescription(DescriptionType.WebSite, "https://grid.arq.br")]

namespace Grid.GhPluginManager.Capture
{
    /// <summary>
    /// Loads at startup and does nothing until Rhino is idle; then writes the .rhp list (retrying on later idles until
    /// one write works), and again (with the .gha files Grasshopper loaded) when Rhino closes. Never changes a plug-in.
    /// Errors go to loadcheck.log next to the report: a missing report must never get in the way of Rhino.
    /// </summary>
    public sealed class LoadCheckPlugIn : PlugIn
    {
        public override PlugInLoadTime LoadTime => PlugInLoadTime.AtStartup;

        static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Grid\GhPluginManager\loaded");

        protected override LoadReturnCode OnLoad(ref string errorMessage)
        {
            RhinoApp.Idle += OnFirstIdle;
            RhinoApp.Closing += (s, e) => Write();
            // Idle does not fire in a Rhino with no window activity (started hidden or by automation): try again later.
            _fallback = new System.Threading.Timer(_ => RhinoApp.InvokeOnUiThread(new Action(FirstWrite)), null, 20000, System.Threading.Timeout.Infinite);
            return LoadReturnCode.Success;
        }

        System.Threading.Timer _fallback;
        int _tries;
        bool _written;

        void OnFirstIdle(object sender, EventArgs e) => FirstWrite();

        void FirstWrite()
        {
            if (_written)
                return;
            _written = Write() || ++_tries >= 20;
            if (_written)
            {
                RhinoApp.Idle -= OnFirstIdle;
                _fallback?.Dispose();
            }
        }

        static bool Write()
        {
            try
            {
                Version v = RhinoApp.Version;
                string file = LoadedSession.FileFor(Folder, v.Major);
                LoadedSession old = LoadedSession.Read(file);
                var s = new LoadedSession
                {
                    Major = v.Major,
                    RhinoVersion = v.ToString(),
                    Captured = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    Rhps = Rhps(),
                };
                List<LoadedGha> ghas = Ghas();
                if (ghas != null)
                {
                    s.GhCaptured = s.Captured;
                    s.Ghas = ghas;
                }
                else if (old != null && old.Major == v.Major)
                {
                    s.GhCaptured = old.GhCaptured;
                    s.Ghas = old.Ghas ?? new List<LoadedGha>();
                }
                s.Write(file);
                return true;
            }
            catch (Exception ex)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.AppendAllText(Path.Combine(Folder, "loadcheck.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " + ex + Environment.NewLine);
                }
                catch (Exception)
                {
                }
                return false;
            }
        }

        static List<LoadedRhp> Rhps()
        {
            var list = new List<LoadedRhp>();
            foreach (KeyValuePair<Guid, string> p in PlugIn.GetInstalledPlugIns())
            {
                PlugIn.PlugInExists(p.Key, out bool loaded, out bool loadProtected);
                list.Add(new LoadedRhp
                {
                    Guid = p.Key.ToString(),
                    Name = p.Value,
                    Path = PlugIn.PathFromId(p.Key),
                    Loaded = loaded,
                    LoadProtected = loadProtected,
                });
            }
            return list;
        }

        /// <summary>Grasshopper.Instances.ComponentServer.Libraries by reflection; null when GH was not opened.</summary>
        static List<LoadedGha> Ghas()
        {
            Assembly gh = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Grasshopper", StringComparison.OrdinalIgnoreCase));
            object server = gh?.GetType("Grasshopper.Instances")?.GetProperty("ComponentServer", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            if (!(server?.GetType().GetProperty("Libraries")?.GetValue(server) is IEnumerable libraries))
                return null;
            var list = new List<LoadedGha>();
            foreach (object lib in libraries)
            {
                Type t = lib.GetType();
                list.Add(new LoadedGha
                {
                    Name = t.GetProperty("Name")?.GetValue(lib) as string,
                    Path = t.GetProperty("Location")?.GetValue(lib) as string,
                    Version = t.GetProperty("Version")?.GetValue(lib) as string,
                });
            }
            return list.Count == 0 ? null : list;
        }
    }
}
