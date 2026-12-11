using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// What the elevated copy of the app may do, checked again there for every line of the operations file (the file
    /// sits in %TEMP%, which the user can edit). Only three things:
    /// - create a .no6/.no7/.no8/.no9 marker next to an existing X.gha;
    /// - delete such a marker (small file, next to an existing X.gha);
    /// - rename X.ghuser / X.ghpy to the same name + ".disabled", or back, in the same folder.
    /// No other renames, no registry, no links or junctions anywhere on the path, no relative paths.
    /// </summary>
    public static class PathGuard
    {
        const long MaxMarkerBytes = 4096;

        /// <summary>Null when the operation is allowed, otherwise why not.</summary>
        public static string Check(FileOp op)
        {
            if (op == null)
                return "Empty operation.";
            if (op.Kind == OpKind.Rename)
                return CheckRename(op);
            if (op.Kind != OpKind.CreateMarker && op.Kind != OpKind.Delete)
                return "Only Grasshopper markers and user objects can be changed as administrator.";
            string path = op.Source;
            string bad = CheckPath(path);
            if (bad != null)
                return bad;
            if (!FileOps.IsMarker(path))
                return "Not a .noN marker: " + path;
            string gha = Path.ChangeExtension(path, ".gha");
            if (!File.Exists(gha))
                return "No " + Path.GetFileName(gha) + " next to it: " + path;
            if (HasLink(Path.GetDirectoryName(path)))
                return "The folder is (or is inside) a link or junction: " + path;
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                    return "The marker is a link: " + path;
                if (info.Length > MaxMarkerBytes)
                    return "Too large to be a marker: " + path;
            }
            return null;
        }

        static string CheckPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) || path.StartsWith(@"\\", StringComparison.Ordinal)
                || path.Contains("..") || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                return "Not a full local path: " + path;
            if (!PathUtil.Same(Path.GetFullPath(path), path))
                return "Not a normalized path: " + path;
            return null;
        }

        /// <summary>X.ghuser / X.ghpy ↔ the same name + ".disabled", same folder, a real file, no link on the path.</summary>
        static string CheckRename(FileOp op)
        {
            string bad = CheckPath(op.Source) ?? CheckPath(op.Target);
            if (bad != null)
                return bad;
            string on = GhaScanner.IsUserObject(op.Source) ? op.Source : op.Target;
            string off = on == op.Source ? op.Target : op.Source;
            if (!GhaScanner.IsUserObject(on) || !string.Equals(off, on + GhaScanner.DisabledExtension, StringComparison.OrdinalIgnoreCase))
                return "Only X.ghuser / X.ghpy to X.ghuser.disabled (or back) can be renamed: " + op.Source;
            if (HasLink(Path.GetDirectoryName(op.Source)))
                return "The folder is (or is inside) a link or junction: " + op.Source;
            if (File.Exists(op.Source) && (new FileInfo(op.Source).Attributes & FileAttributes.ReparsePoint) != 0)
                return "The file is a link: " + op.Source;
            return null;
        }

        /// <summary>The folder or one of its parents is a reparse point (symbolic link, junction).</summary>
        static bool HasLink(string folder)
        {
            for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0)
                    return true;
            return false;
        }
    }

    /// <summary>What the elevated copy runs: read the operations file, check each line, run it, write the results.</summary>
    public static class ElevatedApply
    {
        public static int Run(string opsPath, string backupDir)
        {
            if (!OpsFile.IsValidOpsPath(opsPath))
                return 2;
            List<FileOp> ops = OpsFile.Read(opsPath);
            var results = ops.Select(op =>
            {
                string refused = PathGuard.Check(op);
                return refused != null ? OpResult.Fail(op, refused) : FileOps.Execute(op, backupDir);
            }).ToList();
            OpsFile.WriteResults(OpsFile.ResultPathFor(opsPath), results);
            return 0;
        }
    }
}
