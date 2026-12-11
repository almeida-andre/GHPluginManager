using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Grid.GhPluginManager.Core
{
    /// <summary>Example files and folders inside a plug-in's folder.</summary>
    public sealed class ExampleSet
    {
        public static readonly ExampleSet None = new ExampleSet(new string[0], new string[0], null, false);

        public ExampleSet(IReadOnlyList<string> folders, IReadOnlyList<string> files, string openFolder, bool truncated)
        {
            Folders = folders;
            Files = files;
            OpenFolder = openFolder;
            Truncated = truncated;
        }

        /// <summary>Folders named like example, sample, demo, tutorial or exercise.</summary>
        public IReadOnlyList<string> Folders { get; }

        /// <summary>.gh, .ghx and .3dm files anywhere in the plug-in's folder.</summary>
        public IReadOnlyList<string> Files { get; }

        /// <summary>The folder to open: the first examples folder, else the one holding the first example file.</summary>
        public string OpenFolder { get; }

        /// <summary>The search stopped at its limit: there may be more.</summary>
        public bool Truncated { get; }

        public bool Any => OpenFolder != null;

        /// <summary>"12 files", "folder" or "".</summary>
        public string Label =>
            Files.Count > 0 ? Files.Count + (Truncated ? "+" : "") + (Files.Count == 1 ? " file" : " files")
            : Folders.Count > 0 ? "folder" : "";
    }

    public static class ExampleFinder
    {
        static readonly Regex ExampleName = new Regex(@"example|sample|demo|tutorial|exercise",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly HashSet<string> ExampleExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".gh", ".ghx", ".3dm" };

        /// <summary>Folders never worth walking into (they can hold tens of thousands of files).</summary>
        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node_modules", ".git", "__pycache__", "site-packages", "runtimes",
        };

        public static bool IsExampleFolderName(string name) => ExampleName.IsMatch(name ?? "");

        /// <summary>
        /// Walks the folder breadth first, up to <paramref name="maxDepth"/> levels and <paramref name="maxFolders"/>
        /// folders, so a plug-in that ships a whole Python runtime does not slow the scan down.
        /// </summary>
        public static ExampleSet Find(string folder, int maxDepth = 6, int maxFolders = 3000, int maxFiles = 999)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return ExampleSet.None;
            var folders = new List<string>();
            var files = new List<string>();
            bool truncated = false;
            int visited = 0;
            var queue = new Queue<KeyValuePair<string, int>>();
            queue.Enqueue(new KeyValuePair<string, int>(folder, 0));
            if (IsExampleFolderName(Path.GetFileName(PathUtil.Normalize(folder))))
                folders.Add(folder);

            while (queue.Count > 0)
            {
                var item = queue.Dequeue();
                if (++visited > maxFolders)
                {
                    truncated = true;
                    break;
                }
                try
                {
                    foreach (string file in Directory.EnumerateFiles(item.Key))
                    {
                        if (!ExampleExtensions.Contains(Path.GetExtension(file)))
                            continue;
                        if (files.Count >= maxFiles)
                        {
                            truncated = true;
                            break;
                        }
                        files.Add(file);
                    }
                    if (item.Value >= maxDepth)
                        continue;
                    foreach (string dir in Directory.EnumerateDirectories(item.Key))
                    {
                        string name = Path.GetFileName(dir);
                        if (Skip.Contains(name) || (new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        if (IsExampleFolderName(name))
                            folders.Add(dir);
                        queue.Enqueue(new KeyValuePair<string, int>(dir, item.Value + 1));
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }

            string open = folders.FirstOrDefault() ?? (files.Count > 0 ? Path.GetDirectoryName(files[0]) : null);
            return new ExampleSet(folders, files, open, truncated);
        }
    }
}
