using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// The list of operations handed to the elevated copy of the app, and its answer. Plain text, one line each,
    /// tab-separated (Windows paths cannot contain tabs):
    ///   ops-&lt;guid&gt;.txt          RENAME	source	target   |   DELETE	path   |   CREATE	path
    ///   ops-&lt;guid&gt;.result.txt   OK	index   |   ERR	index	message
    /// </summary>
    public static class OpsFile
    {
        const string Header = "# Grid.GhPluginManager operations v1";
        static readonly Regex OpsName = new Regex(@"^ops-[0-9a-f]{32}\.txt$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Only files named like the ones this app writes are accepted, so the elevated copy cannot be pointed at an
        /// arbitrary file (it writes its result next to the operations file).
        /// </summary>
        public static bool IsValidOpsPath(string path) =>
            !string.IsNullOrWhiteSpace(path) && OpsName.IsMatch(Path.GetFileName(path)) && File.Exists(path);

        public static string NewPath(string folder) => Path.Combine(folder, "ops-" + Guid.NewGuid().ToString("N") + ".txt");

        public static string ResultPathFor(string opsPath) => Path.ChangeExtension(opsPath, ".result.txt");

        public static void Write(string path, IReadOnlyList<FileOp> ops)
        {
            var lines = new List<string> { Header };
            foreach (FileOp op in ops)
            {
                switch (op.Kind)
                {
                    case OpKind.Rename: lines.Add("RENAME\t" + op.Source + "\t" + op.Target); break;
                    case OpKind.Delete: lines.Add("DELETE\t" + op.Source); break;
                    case OpKind.CreateMarker: lines.Add("CREATE\t" + op.Source); break;
                    default: throw new ArgumentException("Only file operations run as administrator: " + op);
                }
            }
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        public static List<FileOp> Read(string path)
        {
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            if (lines.Length == 0 || lines[0] != Header)
                throw new FormatException("Not an operations file.");
            var ops = new List<FileOp>();
            foreach (string line in lines.Skip(1).Where(l => l.Length > 0))
            {
                string[] parts = line.Split('\t');
                if (parts[0] == "RENAME" && parts.Length == 3)
                    ops.Add(new FileOp(OpKind.Rename, parts[1], parts[2]));
                else if (parts[0] == "DELETE" && parts.Length == 2)
                    ops.Add(new FileOp(OpKind.Delete, parts[1]));
                else if (parts[0] == "CREATE" && parts.Length == 2)
                    ops.Add(new FileOp(OpKind.CreateMarker, parts[1]));
                else
                    throw new FormatException("Bad line: " + line);
            }
            return ops;
        }

        public static void WriteResults(string path, IReadOnlyList<OpResult> results)
        {
            var lines = new List<string>();
            for (int i = 0; i < results.Count; i++)
                lines.Add(results[i].Success ? "OK\t" + i : "ERR\t" + i + "\t" + Clean(results[i].Error));
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        /// <summary>One result per operation; null where the file has no line for it.</summary>
        public static OpResult[] ReadResults(string path, IReadOnlyList<FileOp> ops)
        {
            var results = new OpResult[ops.Count];
            if (!File.Exists(path))
                return results;
            foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
            {
                string[] parts = line.Split('\t');
                if (parts.Length < 2 || !int.TryParse(parts[1], out int i) || i < 0 || i >= ops.Count)
                    continue;
                if (parts[0] == "OK")
                    results[i] = OpResult.Ok(ops[i]);
                else if (parts[0] == "ERR")
                    results[i] = OpResult.Fail(ops[i], parts.Length > 2 ? parts[2] : "Failed.");
            }
            return results;
        }

        static string Clean(string text) => (text ?? "Failed.").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }
}
