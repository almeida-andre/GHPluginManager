using System;
using System.IO;

namespace Grid.GhPluginManager.Core
{
    public enum OpKind { Rename, Delete }

    /// <summary>One change on disk: a rename, or a delete (the file is backed up first).</summary>
    public sealed class FileOp
    {
        public FileOp(OpKind kind, string source, string target = null)
        {
            Kind = kind;
            Source = source;
            Target = target;
        }

        public OpKind Kind { get; }
        public string Source { get; }

        /// <summary>New path for a rename; null for a delete.</summary>
        public string Target { get; }

        public override string ToString() =>
            Kind == OpKind.Rename ? "rename " + Source + " -> " + Path.GetFileName(Target) : "delete " + Source;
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
        /// <summary>
        /// Renames with File.Move, never copy-then-delete: a copy succeeds in ProgramData without admin rights but the
        /// delete does not, which leaves both files behind.
        /// A delete first copies the file into <paramref name="backupDir"/>.
        /// </summary>
        public static OpResult Execute(FileOp op, string backupDir)
        {
            try
            {
                if (!File.Exists(op.Source))
                    return OpResult.Fail(op, Path.GetFileName(op.Source) + " is no longer there.");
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
        public static bool LooksDone(FileOp op) =>
            op.Kind == OpKind.Rename
                ? !File.Exists(op.Source) && File.Exists(op.Target)
                : !File.Exists(op.Source);
    }
}
