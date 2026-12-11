using System;
using System.IO;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// Files the app writes go to a unique temporary file first, then replace the old one in one step, so a crash
    /// never leaves half a file and a reader never finds it missing.
    /// </summary>
    public static class AtomicFile
    {
        /// <summary>A temporary name next to the file, unique, so two writers never share one.</summary>
        public static string TempFor(string file) => file + "." + Guid.NewGuid().ToString("N") + ".tmp";

        /// <summary>
        /// Puts <paramref name="temp"/> in place of <paramref name="file"/> (File.Replace when the file exists).
        /// The temporary file is removed if anything fails.
        /// </summary>
        public static void ReplaceWith(string temp, string file)
        {
            try
            {
                if (File.Exists(file))
                    File.Replace(temp, file, null);
                else
                    File.Move(temp, file);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp))
                        File.Delete(temp);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
