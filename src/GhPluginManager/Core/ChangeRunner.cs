using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>Runs operations with administrator rights (one Windows prompt for the whole list).</summary>
    public interface IElevator
    {
        /// <summary>
        /// One result per operation, in the same order. Throws <see cref="ElevationDeclinedException"/> when the user
        /// answers No to the Windows prompt.
        /// </summary>
        IReadOnlyList<OpResult> Run(IReadOnlyList<FileOp> ops);
    }

    public sealed class ElevationDeclinedException : Exception
    {
        public ElevationDeclinedException() : base("Administrator permission was declined.") { }
    }

    /// <summary>"Turn this plug-in on" or "off" for one Rhino version, as staged in the window.</summary>
    public sealed class StagedChange
    {
        public StagedChange(PluginEntry entry, int rhino, bool turnOn)
        {
            Entry = entry;
            Rhino = rhino;
            TurnOn = turnOn;
        }

        public PluginEntry Entry { get; }

        /// <summary>Rhino major version: 7, 8 or 9.</summary>
        public int Rhino { get; }

        public bool TurnOn { get; }
    }

    public sealed class ApplyReport
    {
        public List<string> Done { get; } = new List<string>();

        /// <summary>"Name (Rhino 9): reason" for each change that was not made.</summary>
        public List<string> Skipped { get; } = new List<string>();

        public bool AdminDeclined { get; set; }

        public string Summary
        {
            get
            {
                if (Done.Count == 0 && Skipped.Count == 0)
                    return "Nothing to apply.";
                string text = "Applied " + Done.Count + (Done.Count == 1 ? " change" : " changes");
                if (Skipped.Count > 0)
                    text += ", skipped " + Skipped.Count + (AdminDeclined ? " (administrator permission declined)" : "");
                return text + ".";
            }
        }
    }

    /// <summary>
    /// Applies staged changes. One change can be several operations (a marker per .gha, load protection per .rhp);
    /// each runs as the current user first. File operations denied for lack of rights (Program Files, ProgramData) go
    /// to the elevator together, so the user sees at most one Windows prompt per Apply. A change counts as done only
    /// when all its operations succeeded.
    /// </summary>
    public sealed class ChangeRunner
    {
        readonly IElevator _elevator;
        readonly ChangeLog _log;
        readonly string _backupRoot;
        readonly Func<StagedChange, IReadOnlyList<FileOp>> _plan;
        readonly Func<FileOp, string, OpResult> _execute;
        readonly Func<StagedChange, string> _blocked;

        /// <param name="plan">The operations for one change; empty when there is nothing to do.</param>
        /// <param name="execute">Runs one operation as the current user.</param>
        /// <param name="blocked">Why a change must wait (a running Rhino), or null.</param>
        public ChangeRunner(IElevator elevator, ChangeLog log, string backupRoot, Func<StagedChange, IReadOnlyList<FileOp>> plan,
            Func<FileOp, string, OpResult> execute = null, Func<StagedChange, string> blocked = null)
        {
            _elevator = elevator;
            _log = log;
            _backupRoot = backupRoot;
            _plan = plan;
            _execute = execute ?? FileOps.Execute;
            _blocked = blocked ?? (_ => null);
        }

        sealed class Pending
        {
            public StagedChange Change;
            public List<string> Errors = new List<string>();
        }

        public ApplyReport Apply(IEnumerable<StagedChange> changes)
        {
            string backupDir = Path.Combine(_backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var report = new ApplyReport();
            var all = new List<Pending>();
            var queued = new List<KeyValuePair<Pending, FileOp>>();

            foreach (StagedChange change in changes)
            {
                var p = new Pending { Change = change };
                all.Add(p);
                string blocked = _blocked(change);
                if (blocked != null)
                {
                    p.Errors.Add(blocked);
                    continue;
                }
                foreach (FileOp op in _plan(change))
                {
                    OpResult result = _execute(op, backupDir);
                    if (result.NeedsAdmin && !op.IsRegistry)
                    {
                        queued.Add(new KeyValuePair<Pending, FileOp>(p, op));
                        continue;
                    }
                    _log?.Write(result, false);
                    if (!result.Success)
                        p.Errors.Add(result.Error);
                }
            }

            if (queued.Count > 0)
            {
                IReadOnlyList<OpResult> results = null;
                string failure = null;
                try
                {
                    results = _elevator.Run(queued.Select(q => q.Value).ToList());
                }
                catch (ElevationDeclinedException ex)
                {
                    report.AdminDeclined = true;
                    failure = ex.Message;
                }
                catch (Exception ex)
                {
                    failure = "Could not run as administrator: " + ex.Message;
                }
                for (int i = 0; i < queued.Count; i++)
                {
                    Pending p = queued[i].Key;
                    OpResult result = failure != null ? OpResult.Fail(queued[i].Value, failure)
                        : i < results.Count && results[i] != null ? results[i]
                        : OpResult.Fail(queued[i].Value, "The administrator step gave no result.");
                    _log?.Write(result, true);
                    if (!result.Success)
                        p.Errors.Add(result.Error);
                }
            }

            foreach (Pending p in all)
            {
                string label = p.Change.Entry.Name + " (Rhino " + p.Change.Rhino + ")";
                if (p.Errors.Count == 0)
                    report.Done.Add(label);
                else
                    report.Skipped.Add(label + ": " + string.Join("; ", p.Errors.Distinct()));
            }
            return report;
        }
    }
}
