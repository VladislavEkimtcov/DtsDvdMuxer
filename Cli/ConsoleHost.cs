using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DtsDvdMuxer.Cli
{
    /// <summary>
    /// Attaches WinExe output cleanly when invoked interactively from a terminal while keeping piped stdout intact for agents.
    /// </summary>
    public static class ConsoleHost
    {
        private const uint ATTACH_PARENT_PROCESS = 0xFFFFFFFF;
        private static bool _attached;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        private const int STD_OUTPUT_HANDLE = -11;
        private const int STD_ERROR_HANDLE = -12;

        public static void EnsureConsoleAttached()
        {
            if (_attached) return;
            bool outRedirected = Console.IsOutputRedirected;
            bool errRedirected = Console.IsErrorRedirected;

            if (!outRedirected || !errRedirected)
            {
                if (GetConsoleWindow() == IntPtr.Zero)
                {
                    if (AttachConsole(ATTACH_PARENT_PROCESS))
                    {
                        _attached = true;
                        if (!outRedirected)
                        {
                            try
                            {
                                IntPtr hOut = GetStdHandle(STD_OUTPUT_HANDLE);
                                if (hOut != IntPtr.Zero)
                                {
                                    StreamWriter sw = new StreamWriter(Console.OpenStandardOutput(), Console.OutputEncoding);
                                    sw.AutoFlush = true;
                                    Console.SetOut(sw);
                                }
                            }
                            catch { }
                        }
                        if (!errRedirected)
                        {
                            try
                            {
                                IntPtr hErr = GetStdHandle(STD_ERROR_HANDLE);
                                if (hErr != IntPtr.Zero)
                                {
                                    StreamWriter swErr = new StreamWriter(Console.OpenStandardError(), Console.OutputEncoding);
                                    swErr.AutoFlush = true;
                                    Console.SetError(swErr);
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
        }

        public static void DetachIfAttached()
        {
            if (_attached)
            {
                try { Console.Out.Flush(); } catch { }
                try { Console.Error.Flush(); } catch { }
                try { FreeConsole(); } catch { }
                _attached = false;
            }
        }
    }
}
