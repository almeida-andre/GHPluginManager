using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Grid.GhPluginManager.Core;

namespace Grid.GhPluginManager.App
{
    /// <summary>
    /// Runs a list of operations with administrator rights: writes them to %TEMP%\Grid.GhPluginManager\ops-&lt;guid&gt;.txt,
    /// starts this same exe with "runas" (one Windows prompt) and --apply, waits, and reads the result file.
    /// The app itself always runs as the user, so the list it shows (including AppData) is the user's.
    /// </summary>
    public sealed class ProcessElevator : IElevator
    {
        const int ErrorCancelled = 1223; // the user answered No to the Windows prompt

        public IReadOnlyList<OpResult> Run(IReadOnlyList<FileOp> ops)
        {
            Directory.CreateDirectory(AppPaths.TempFolder);
            string opsPath = OpsFile.NewPath(AppPaths.TempFolder);
            string resultPath = OpsFile.ResultPathFor(opsPath);
            OpsFile.Write(opsPath, ops);
            try
            {
                var start = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--apply \"" + opsPath + "\"")
                {
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                try
                {
                    using (Process p = Process.Start(start))
                        p?.WaitForExit();
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
                {
                    throw new ElevationDeclinedException();
                }

                // A line missing from the result file (the elevated copy crashed): look at the disk instead.
                OpResult[] results = OpsFile.ReadResults(resultPath, ops);
                for (int i = 0; i < results.Length; i++)
                    if (results[i] == null)
                        results[i] = FileOps.LooksDone(ops[i])
                            ? OpResult.Ok(ops[i])
                            : OpResult.Fail(ops[i], "The administrator step did not report a result.");
                return results;
            }
            finally
            {
                TryDelete(opsPath);
                TryDelete(resultPath);
            }
        }

        static void TryDelete(string file)
        {
            try
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
