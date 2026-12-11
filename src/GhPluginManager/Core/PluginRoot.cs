using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Grid.GhPluginManager.Core
{
    /// <summary>One place plug-ins load from, and the Rhino versions that read it.</summary>
    public sealed class PluginRoot
    {
        public PluginRoot(PluginSource kind, string path, IEnumerable<int> rhinos, string sourceFile = null)
        {
            Kind = kind;
            Path = path;
            Rhinos = rhinos.ToList();
            SourceFile = sourceFile;
        }

        public PluginSource Kind { get; }
        public string Path { get; }
        public IReadOnlyList<int> Rhinos { get; }

        /// <summary>The .ghlink file, or grasshopper_kernel.xml for a developer folder.</summary>
        public string SourceFile { get; }

        public string Label
        {
            get
            {
                switch (Kind)
                {
                    case PluginSource.YakPackage: return "Packages " + Rhinos.FirstOrDefault() + ".0";
                    case PluginSource.GhLibraries: return "GH Libraries";
                    case PluginSource.GhDeveloperFolder: return "GH developer folder";
                    case PluginSource.GhLink: return ".ghlink " + System.IO.Path.GetFileName(SourceFile);
                    default: return Kind.ToString();
                }
            }
        }

        public override string ToString() => Label + ": " + Path;

        /// <summary>
        /// Every Yak package folder of an installed Rhino (packages\&lt;v&gt;.0), and the Grasshopper folders every
        /// installed Rhino reads: Libraries, the folders its .ghlink files point to, and the developer folders
        /// (grasshopper_kernel.xml, "Assemblies:Folders"). Folders that do not exist are left out.
        /// </summary>
        public static List<PluginRoot> For(PluginPaths paths, IReadOnlyList<RhinoInstall> installs, List<string> problems)
        {
            var roots = new List<PluginRoot>();
            foreach (RhinoInstall install in installs)
            {
                string yak = System.IO.Path.Combine(paths.PackagesRoot, install.Major + ".0");
                if (Directory.Exists(yak))
                    roots.Add(new PluginRoot(PluginSource.YakPackage, yak, new[] { install.Major }));
            }
            int[] all = installs.Select(i => i.Major).ToArray();
            if (all.Length == 0)
                return roots;

            string libraries = paths.LibrariesFolder;
            if (Directory.Exists(libraries))
            {
                roots.Add(new PluginRoot(PluginSource.GhLibraries, libraries, all));
                foreach (string link in SafeFiles(libraries, "*.ghlink"))
                {
                    foreach (string target in ReadGhLink(link))
                    {
                        if (Directory.Exists(target))
                            roots.Add(new PluginRoot(PluginSource.GhLink, target, all, link));
                        else if (File.Exists(target))
                            roots.Add(new PluginRoot(PluginSource.GhLink, target, all, link));
                        else
                            problems.Add(System.IO.Path.GetFileName(link) + " points to a folder that does not exist: " + target);
                    }
                }
            }
            foreach (string folder in DeveloperFolders(paths.KernelSettingsFile, problems))
            {
                if (Directory.Exists(folder))
                    roots.Add(new PluginRoot(PluginSource.GhDeveloperFolder, folder, all, paths.KernelSettingsFile));
                else
                    problems.Add("Grasshopper developer folder does not exist: " + folder);
            }
            return roots;
        }

        /// <summary>A .ghlink is a text file with one folder (or .gha file) per line.</summary>
        public static List<string> ReadGhLink(string file)
        {
            try
            {
                return File.ReadAllLines(file)
                    .Select(l => l.Trim().Trim('"'))
                    .Where(l => l.Length > 0 && !l.StartsWith("#", StringComparison.Ordinal))
                    .Select(l => Environment.ExpandEnvironmentVariables(l))
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new List<string>();
            }
        }

        /// <summary>
        /// The folders in Grasshopper's "Assemblies:Folders" setting (Developer Settings › Library folders), as
        /// written to grasshopper_kernel.xml. Several folders are separated by semicolons or line breaks.
        /// </summary>
        public static List<string> DeveloperFolders(string kernelXml, List<string> problems)
        {
            var folders = new List<string>();
            if (!File.Exists(kernelXml))
                return folders;
            try
            {
                XDocument doc = XDocument.Load(kernelXml);
                foreach (XElement item in doc.Descendants("item"))
                {
                    if ((string)item.Attribute("name") != "Assemblies:Folders")
                        continue;
                    foreach (string part in (item.Value ?? "").Split(new[] { ';', '\r', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string folder = part.Trim().Trim('"');
                        if (folder.Length > 0 && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                            folders.Add(folder);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
            {
                problems?.Add("grasshopper_kernel.xml could not be read: " + ex.Message);
            }
            return folders;
        }

        static IEnumerable<string> SafeFiles(string folder, string pattern)
        {
            try
            {
                return Directory.GetFiles(folder, pattern);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return new string[0];
            }
        }
    }
}
