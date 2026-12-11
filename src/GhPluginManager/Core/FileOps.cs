using System;
using System.IO;

namespace Grid.GhPluginManager.Core
{
    public enum OpKind
    {
        Rename,

        /// <summary>Deletes a file (backed up first). A marker that is already gone counts as done.</summary>
        Delete,

        /// <summary>Creates a .noN marker next to a .gha (Grasshopper then skips the .gha).</summary>
        CreateMarker,

        /// <summary>
        /// Sets (Target = "2") or removes (Target = null) the LoadProtection value of an .rhp. Source is the key under
        /// HKCU. Never handed to the elevated copy: its HKCU may be another account's.
        /// </summary>
        SetLoadProtection,
    }

    /// <summary>One change: a rename, a delete, a new marker file, or Rhino's load protection for one .rhp.</summary>
    public sealed class FileOp
    {
        public FileOp(OpKind kind, string source, string target = null)
        {
            Kind = kind;
            Source = source;
            Target = target;
        }

        public OpKind Kind { get; }

        /// <summary>The file; for <see cref="OpKind.SetLoadProtection"/> the registry key under HKCU.</summary>
        public string Source { get; }

        /// <summary>New path for a rename; the value for SetLoadProtection (null removes it); null otherwise.</summary>
        public string Target { get; }

        public bool IsRegistry => Kind == OpKind.SetLoadProtection;

        public override string ToString()
        {
            switch (Kind)
            {
                case OpKind.Rename: return "rename " + Source + " -> " + Path.GetFileName(Target);
                case OpKind.CreateMarker: return "create " + Source;
                case OpKind.SetLoadProtection:
                    return (Target == null ? "remove LoadProtection" : "LoadProtection=" + Target) + " in HKCU\\" + Source;
                default: return "delete " + Source;
            }
        }
    }

    public sealed class OpResult
    {
        OpResult(FileOp op, bool success, bool needsAdmin, string error)
        {
            Op = op;
            Success = success;
            NeedsAdmin = needsAdmin;
            Error = error;
        }

        public FileOp Op { get; }
        public bool Success { get; }

        /// <summary>Access was denied: worth retrying with administrator rights.</summary>
        public bool NeedsAdmin { get; }

        public string Error { get; }

        public static OpResult Ok(FileOp op) => new OpResult(op, true, false, null);
        public static OpResult Fail(FileOp op, string error) => new OpResult(op, false, false, error);
        public static OpResult Denied(FileOp op) => new OpResult(op, false, true, "Needs administrator rights.");
    }

    /// <summary>Runs file operations. Used as is by the normal app and by its elevated copy.</summary>
    public static class FileOps
    {
        /// <summary>The text this app writes into its markers, so it can tell them from markers made by other tools.</summary>
        public const string MarkerSignature = "Grid.GhPluginManager";

        /// <summary>
        /// Renames with File.Move, never copy-then-delete: a copy succeeds in ProgramData without admin rights but the
        /// delete does not, which leaves both files behind.
        /// A delete first copies the file into <paramref name="backupDir"/>. A marker that already exists counts as done.
        /// Registry operations are not file operations: <see cref="ChangePlanner.Execute"/> runs those.
        /// </summary>
        public static OpResult Execute(FileOp op, string backupDir)
        {
            try
            {
                if (op.IsRegistry)
                    return OpResult.Fail(op, "Not a file operation.");
                if (op.Kind == OpKind.CreateMarker)
                {
                    string gha = Path.ChangeExtension(op.Source, ".gha");
                    if (!File.Exists(gha))
                        return OpResult.Fail(op, Path.GetFileName(gha) + " is no longer there.");
                    if (!File.Exists(op.Source))
                        File.WriteAllText(op.Source,
                            MarkerSignature + ": Grasshopper skips " + Path.GetFileName(gha) + " while this file is here.\r\n");
                    return OpResult.Ok(op);
                }
                // The same shared file renamed for two Rhino versions: the second finds it done.
                if (op.Kind == OpKind.Rename && !File.Exists(op.Source) && File.Exists(op.Target))
                    return OpResult.Ok(op);
                if (!File.Exists(op.Source))
                    return op.Kind == OpKind.Delete && IsMarker(op.Source)
                        ? OpResult.Ok(op)
                        : OpResult.Fail(op, Path.GetFileName(op.Source) + " is no longer there.");
                if (op.Kind == OpKind.Rename)
                {
                    if (File.Exists(op.Target))
                        return OpResult.Fail(op, Path.GetFileName(op.Target) + " already exists.");
                    File.Move(op.Source, op.Target);
                }
                else
                {
                    Backup(op.Source, backupDir);
                    FileAttributes attributes = File.GetAttributes(op.Source);
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(op.Source, attributes & ~FileAttributes.ReadOnly);
                    File.Delete(op.Source);
                }
                return OpResult.Ok(op);
            }
            catch (UnauthorizedAccessException)
            {
                return OpResult.Denied(op);
            }
            catch (IOException ex)
            {
                return OpResult.Fail(op, ex.Message);
            }
        }

        /// <summary>The file ends in .no6, .no7, .no8 or .no9.</summary>
        public static bool IsMarker(string path)
        {
            string ext = Path.GetExtension(path ?? "");
            return Array.Exists(GhaScanner.MarkerExtensions, e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The marker was written by this app (its text starts with <see cref="MarkerSignature"/>).</summary>
        public static bool IsOwnMarker(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 4096)
                    return false;
                return File.ReadAllText(path).StartsWith(MarkerSignature, StringComparison.Ordinal);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>Copies the file to backupDir\C\full\path\name and returns the copy's path.</summary>
        public static string Backup(string file, string backupDir)
        {
            string relative = Path.GetFullPath(file).Replace(":", "").TrimStart('\\');
            string dest = Path.Combine(backupDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.Copy(file, dest, true);
            return dest;
        }

        /// <summary>The operation's effect is visible on disk (used when the elevated copy left no result line).</summary>
        public static bool LooksDone(FileOp op)
        {
            switch (op.Kind)
            {
                case OpKind.Rename: return !File.Exists(op.Source) && File.Exists(op.Target);
                case OpKind.CreateMarker: return File.Exists(op.Source);
                case OpKind.Delete: return !File.Exists(op.Source);
                default: return false;
            }
        }
    }
}
