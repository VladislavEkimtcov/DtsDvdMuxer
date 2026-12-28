using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DtsDvdMuxer.Cli;
using DtsDvdMuxer.Core;
using DtsDvdMuxer.Ui;

namespace DtsDvdMuxer
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0 && !string.Equals(args[0], "gui", StringComparison.OrdinalIgnoreCase))
            {
                ConsoleHost.EnsureConsoleAttached();
                try
                {
                    return AgentCli.Run(args);
                }
                finally
                {
                    ConsoleHost.DetachIfAttached();
                }
            }

            try
            {
                SetProcessDPIAware();
            }
            catch
            {
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            PipelineRequest preload = null;
            if (args != null && args.Length >= 3 && string.Equals(args[0], "gui", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(args[1], "--config", StringComparison.OrdinalIgnoreCase))
            {
                preload = AgentCli.ParseJobJson(args[2]);
            }

            Application.Run(new MainForm(preload));
            return 0;
        }
    }
}
