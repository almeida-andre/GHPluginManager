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
    /// Applies staged changes: each operation runs as the current user first. Those denied for lack of rights (Program
    /// Files, ProgramData) go to the elevator together, so the user sees at most one Windows prompt per Apply.
    /// Phase 1 is read-only: nothing creates a ChangeRunner yet. Phase 2 passes the planner that turns a change into
    /// a file operation (a .noN marker for a .gha, and the .rhp method that the Phase 0 experiment settles).
    /// </summary>
    public sealed class ChangeRunner
    {
        readonly IElevator _elevator;
        readonly ChangeLog _log;
        readonly string _backupRoot;
        readonly Func<StagedChange, FileOp> _plan;
        readonly Func<FileOp, string, OpResult> _execute;

        /// <param name="plan">The operation for one change; null when there is nothing to do.</param>
        /// <param name="execute">Runs one operation as the current user; FileOps.Execute unless a test replaces it.</param>
        public ChangeRunner(IElevator elevator, ChangeLog log, string backupRoot, Func<StagedChange, FileOp> plan,
            Func<FileOp, string, OpResult> execute = null)
        {
            _elevator = elevator;
            _log = log;
            _backupRoot = backupRoot;
            _plan = plan;
            _execute = execute ?? FileOps.Execute;
        }

        public ApplyReport Apply(IEnumerable<StagedChange> changes)
        {
            string backupDir = Path.Combine(_backupRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            var report = new ApplyReport();
            var queued = new List<KeyValuePair<StagedChange, FileOp>>();

            foreach (StagedChange change in changes)
            {
                FileOp op = _plan(change);
                if (op == null)
                    continue;
                OpResult result = _execute(op, backupDir);
                if (result.NeedsAdmin)
                    queued.Add(new KeyValuePair<StagedChange, FileOp>(change, op));
                else
                    Record(report, change, result, false);
            }
            if (queued.Count == 0)
                return report;

            IReadOnlyList<OpResult> results;
            try
            {
                results = _elevator.Run(queued.Select(q => q.Value).ToList());
            }
            catch (ElevationDeclinedException ex)
            {
                report.AdminDeclined = true;
                foreach (var q in queued)
                    Record(report, q.Key, OpResult.Fail(q.Value, ex.Message), true);
                return report;
            }
            catch (Exception ex)
            {
                foreach (var q in queued)
                    Record(report, q.Key, OpResult.Fail(q.Value, "Could not run as administrator: " + ex.Message), true);
                return report;
            }
            for (int i = 0; i < queued.Count; i++)
            {
                OpResult result = i < results.Count && results[i] != null
                    ? results[i]
                    : OpResult.Fail(queued[i].Value, "The administrator step gave no result.");
                Record(report, queued[i].Key, result, true);
            }
            return report;
        }

        void Record(ApplyReport report, StagedChange change, OpResult result, bool admin)
        {
            _log?.Write(result, admin);
            string label = change.Entry.Name + " (Rhino " + change.Rhino + ")";
            if (result.Success)
                report.Done.Add(label);
            else
                report.Skipped.Add(label + ": " + result.Error);
        }
    }
}
