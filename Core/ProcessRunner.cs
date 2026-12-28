using System;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Captured execution outcome of an external process.
    /// </summary>
    public sealed class ProcessResult
    {
        public int ExitCode { get; set; }
        public string StdOut { get; set; }
        public string StdErr { get; set; }
        public bool Cancelled { get; set; }
    }

    /// <summary>
    /// Runs external CLI tools with redirected output, working directory control, and safe cancellation cleanup.
    /// </summary>
    public static class ProcessRunner
    {
        /// <summary>
        /// AudioMuxer uses Encoding.GetEncoding(1252) / Latin1 for ANSI script and log files.
        /// Code page 1252 is Western European Windows ANSI (matching AudioMuxer's file IO).
        /// </summary>
        public static readonly Encoding Latin1 = Encoding.GetEncoding(1252);

        public static ProcessResult Run(
            string exePath,
            string arguments,
            string workingDirectory,
            Action<string> onOutputLine,
            CancelToken cancelToken)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exePath;
            psi.Arguments = arguments ?? string.Empty;
            psi.WorkingDirectory = string.IsNullOrEmpty(workingDirectory)
                ? Environment.CurrentDirectory
                : workingDirectory;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            StringBuilder stdout = new StringBuilder();
            StringBuilder stderr = new StringBuilder();
            ManualResetEvent outDone = new ManualResetEvent(false);
            ManualResetEvent errDone = new ManualResetEvent(false);

            using (Process proc = new Process())
            {
                proc.StartInfo = psi;
                proc.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null)
                    {
                        outDone.Set();
                        return;
                    }
                    lock (stdout)
                    {
                        stdout.AppendLine(e.Data);
                    }
                    if (onOutputLine != null)
                    {
                        onOutputLine(e.Data);
                    }
                };
                proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null)
                    {
                        errDone.Set();
                        return;
                    }
                    lock (stderr)
                    {
                        stderr.AppendLine(e.Data);
                    }
                    if (onOutputLine != null)
                    {
                        onOutputLine(e.Data);
                    }
                };

                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                bool cancelled = false;
                while (!proc.WaitForExit(150))
                {
                    if (cancelToken != null && cancelToken.IsCancelled)
                    {
                        cancelled = true;
                        TryKillProcess(proc);
                        break;
                    }
                }

                if (!cancelled)
                {
                    proc.WaitForExit();
                }

                outDone.WaitOne(2000);
                errDone.WaitOne(2000);

                outDone.Close();
                errDone.Close();

                ProcessResult res = new ProcessResult();
                res.ExitCode = cancelled ? -1 : proc.ExitCode;
                res.StdOut = stdout.ToString();
                res.StdErr = stderr.ToString();
                res.Cancelled = cancelled;
                return res;
            }
        }

        public static void TryKillProcess(Process proc)
        {
            if (proc == null) return;
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
            }
        }
    }
}
