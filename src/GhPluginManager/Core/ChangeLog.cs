using System;
using System.IO;

namespace Grid.GhPluginManager.Core
{
    /// <summary>
    /// Appends one line per file operation to a text log, so any change can be traced and undone by hand:
    /// time, OK/FAILED, "admin" when it ran elevated, the operation, the error.
    /// </summary>
    public sealed class ChangeLog
    {
        public ChangeLog(string file)
        {
            File = file;
        }

        public string File { get; }

        public void Write(OpResult result, bool admin)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File));
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\t"
                    + (result.Success ? "OK" : "FAILED") + "\t"
                    + (admin ? "admin" : "user") + "\t"
                    + result.Op + (result.Error != null ? "\t" + result.Error : "");
                System.IO.File.AppendAllText(File, line + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The log must never stop a change from being applied.
            }
        }
    }
}
