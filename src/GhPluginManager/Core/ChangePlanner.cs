using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// Turns "this plug-in on/off in Rhino N" into operations:
    /// - each .gha: create or delete Rhino N's marker next to it (X.no6 for Rhino 7 and 8.0–8.7, X.no8, X.no9);
    /// - each .rhp registered for Rhino N: LoadProtection "2" in HKCU\...\Global Options\Plug-ins\&lt;guid&gt;, or remove
    ///   it (proven on Rhino 9.1: Rhino then does not load the plug-in, not even for one of its commands).
    /// - each .ghuser / .ghpy of a plug-in made only of those: rename X.ghuser to X.ghuser.disabled, or back (no marker
    ///   stops them). In a shared folder (Libraries) that counts for every Rhino.
    /// Nothing else is moved, renamed or deleted.
    /// </summary>
    public sealed class ChangePlanner
    {
        readonly IReadOnlyList<RhinoInstall> _installs;
        readonly IRegistryWriter _registry;

        public ChangePlanner(IReadOnlyList<RhinoInstall> installs, IRegistryWriter registry)
        {
            _installs = installs;
            _registry = registry;
        }

        public string MarkerFor(int rhino) =>
            _installs.FirstOrDefault(i => i.Major == rhino)?.MarkerExtension ?? ".no" + rhino;

        /// <summary>The operations for one change; empty when the plug-in is already in that state.</summary>
        public IReadOnlyList<FileOp> Plan(StagedChange change)
        {
            var ops = new List<FileOp>();
            string ext = MarkerFor(change.Rhino);
            foreach (string gha in change.Entry.GhaFiles)
            {
                string marker = Path.ChangeExtension(gha, ext);
                bool exists = File.Exists(marker);
                if (!change.TurnOn && !exists)
                    ops.Add(new FileOp(OpKind.CreateMarker, marker));
                else if (change.TurnOn && exists)
                    ops.Add(new FileOp(OpKind.Delete, marker));
            }
            foreach (string obj in change.Entry.ObjectFiles)
            {
                string off = obj + GhaScanner.DisabledExtension;
                if (!change.TurnOn && File.Exists(obj))
                    ops.Add(new FileOp(OpKind.Rename, obj, off));
                else if (change.TurnOn && !File.Exists(obj) && File.Exists(off))
                    ops.Add(new FileOp(OpKind.Rename, off, obj));
            }
            foreach (RhpRecord r in change.Entry.Rhps.Where(r => r.Rhino == change.Rhino))
            {
                if (!change.TurnOn && !r.IsDisabled)
                    ops.Add(new FileOp(OpKind.SetLoadProtection, r.ProtectionKeyPath, RhpRecord.Disabled));
                else if (change.TurnOn && r.IsDisabled)
                    ops.Add(new FileOp(OpKind.SetLoadProtection, r.ProtectionKeyPath, null));
            }
            return ops;
        }

        /// <summary>Markers that turning this on would delete although another tool (or a person) wrote them.</summary>
        public IReadOnlyList<string> ForeignMarkers(StagedChange change) =>
            Plan(change).Where(op => op.Kind == OpKind.Delete && !FileOps.IsOwnMarker(op.Source)).Select(op => op.Source).ToList();

        /// <summary>The change touches an .rhp (Rhino keeps those settings in memory and may write them when it closes).</summary>
        public static bool TouchesRhp(StagedChange change) =>
            change.Entry.Rhps.Any(r => r.Rhino == change.Rhino);

        /// <summary>Runs one operation as the current user: registry operations here, file operations in FileOps.</summary>
        public OpResult Execute(FileOp op, string backupDir)
        {
            if (!op.IsRegistry)
                return FileOps.Execute(op, backupDir);
            try
            {
                if (op.Target == null)
                    _registry.DeleteValue(op.Source, "LoadProtection");
                else
                    _registry.SetString(op.Source, "LoadProtection", op.Target);
                return OpResult.Ok(op);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException
                                       || ex is IOException || ex is ArgumentException)
            {
                return OpResult.Fail(op, ex.Message);
            }
        }

        /// <summary>For the pending badge's tooltip: what Apply will do.</summary>
        public string Describe(StagedChange change)
        {
            var parts = new List<string>();
            int ghas = change.Entry.GhaFiles.Count;
            if (ghas > 0)
                parts.Add((change.TurnOn ? "delete " : "create ") + MarkerFor(change.Rhino) + " next to "
                          + (ghas == 1 ? Path.GetFileName(change.Entry.GhaFiles[0]) : ghas + " .gha files"));
            int objects = change.Entry.ObjectFiles.Count;
            if (objects > 0)
                parts.Add("rename " + (objects == 1 ? Path.GetFileName(change.Entry.ObjectFiles[0]) : objects + " .ghuser/.ghpy files")
                          + (change.TurnOn ? " back from " : " to ") + "*" + GhaScanner.DisabledExtension
                          + (change.Entry.SwitchesAllRhinos ? " (every Rhino that reads this folder)" : ""));
            int rhps = change.Entry.Rhps.Count(r => r.Rhino == change.Rhino);
            if (rhps > 0)
                parts.Add(change.TurnOn ? "let Rhino load the .rhp again" : "tell Rhino not to load the .rhp (as Options › Plug-ins does)");
            return "Rhino " + change.Rhino + ": turn " + (change.TurnOn ? "on" : "off") + (parts.Count > 0 ? " — " + string.Join("; ", parts) : "");
        }
    }
}
