using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Converts multichannel WAV files to 1536 kbps DVD-compliant DTS identically to AudioMuxer's AudioToolBox:
    /// 1) eac3to -down6 -resampleto48000 -down24 -> 6 mono WAVs
    /// 2) SurCode DVD-DTS registry + UI automation (1536 kbps, 48 kHz, LFE filter on)
    /// 3) Post-SurCode eac3to normalization pass (.dts -> .dts.dts -> .dts)
    /// </summary>
    public static class SurcodeConverter
    {
        private const string SurcodeOptionsKey = @"Software\Minnetonka Audio Software\SurCode DVD-DTS\OPTIONS";
        private const uint WM_LBUTTONDOWN = 0x0201;
        private const uint WM_LBUTTONUP = 0x0202;
        private const int MK_LBUTTON = 0x0001;

        private static readonly string[] RegistryBackupNames = new string[]
        {
            "AC3FILELOCATION",
            "BITLENGTH",
            "DTS BITRATE INDEX",
            "LFE CHANNEL ON",
            "LFE FILTER",
            "PAD ZEROS",
            "SAMPLING RATE",
            "SURROUND DOWNMIX",
            "WAVEFILE1",
            "WAVEFILE2",
            "WAVEFILE3",
            "WAVEFILE4",
            "WAVEFILE5",
            "WAVEFILE6",
            "WAVEFILE7",
            "WAVEFILELOCATION"
        };

        private sealed class RegSavedValue
        {
            public object Value;
            public RegistryValueKind Kind;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string lclassName, string windowTitle);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        public static string ConvertToDts1536(
            ToolPaths tools,
            string inputAudioPath,
            string outputDtsPath,
            string scratchDir,
            bool overwrite,
            int dtsBitrateKbps,
            IPipelineLogger logger,
            CancelToken cancelToken)
        {
            if (string.IsNullOrEmpty(inputAudioPath) || !File.Exists(inputAudioPath))
            {
                throw new FileNotFoundException("Input WAV/audio file not found.", inputAudioPath);
            }
            if (!File.Exists(tools.Eac3toExe))
            {
                throw new FileNotFoundException("eac3to.exe not found.", tools.Eac3toExe);
            }
            if (!File.Exists(tools.SurcodeExe))
            {
                throw new FileNotFoundException("surcodedvd.exe not found.", tools.SurcodeExe);
            }

            string outDir = Path.GetDirectoryName(outputDtsPath);
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            if (File.Exists(outputDtsPath))
            {
                if (!overwrite)
                {
                    if (logger != null) logger.Log("Reusing existing DTS: " + outputDtsPath);
                    return outputDtsPath;
                }
                File.Delete(outputDtsPath);
            }

            if (IsSurcodeRunning())
            {
                throw new InvalidOperationException("SurCode DVD-DTS is already running. Close it before starting automated conversion.");
            }

            string tempRoot = !string.IsNullOrEmpty(scratchDir)
                ? scratchDir
                : Path.Combine(Path.GetTempPath(), "DtsDvdMuxer_Surcode_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);

            string baseName = Path.GetFileNameWithoutExtension(outputDtsPath);
            string monoBaseWavs = Path.Combine(tempRoot, baseName + ".wavs");
            string eac3toWorkDir = Path.Combine(tempRoot, "eac3to_work");
            Directory.CreateDirectory(eac3toWorkDir);

            List<string> createdMonoWavs = new List<string>();
            try
            {
                cancelToken.ThrowIfCancelled();

                // Step 1: eac3to "<input>" "<monoBase>.wavs" -down6 -resampleto48000 -down24
                if (logger != null)
                {
                    logger.Log("Splitting/resampling with eac3to -> 6x 48kHz 24-bit mono WAVs: " + Path.GetFileName(inputAudioPath));
                }
                string splitArgs = "\"" + inputAudioPath + "\" \"" + monoBaseWavs + "\" -down6 -resampleto48000 -down24";
                ProcessResult splitRes = RunEac3toCommand(tools.Eac3toExe, splitArgs, eac3toWorkDir, logger, cancelToken);
                if (splitRes.Cancelled) throw new OperationCanceledException("Cancelled during eac3to WAV split.");

                string combinedOutput = (splitRes.StdOut ?? "") + "\r\n" + (splitRes.StdErr ?? "");
                if (combinedOutput.IndexOf("eac3to processing took", StringComparison.OrdinalIgnoreCase) < 0 && splitRes.ExitCode != 0)
                {
                    throw new InvalidOperationException("eac3to failed splitting '" + inputAudioPath + "': " + combinedOutput.Trim());
                }

                string[] monoOrder = ResolveSixChannelWavFiles(tempRoot, baseName, createdMonoWavs);

                cancelToken.ThrowIfCancelled();

                // Step 2: Configure SurCode registry & automate Encode button
                if (logger != null)
                {
                    logger.Log("Running SurCode DVD-DTS (" + dtsBitrateKbps + " kbps) -> " + Path.GetFileName(outputDtsPath));
                }
                RunSurcodeUiAutomation(tools, outputDtsPath, monoOrder, dtsBitrateKbps, logger, cancelToken);

                if (!File.Exists(outputDtsPath))
                {
                    throw new IOException("SurCode completed without creating output DTS file: " + outputDtsPath);
                }

                cancelToken.ThrowIfCancelled();

                // Step 3: AudioMuxer's post-SurCode eac3to normalization pass
                string tempNormDts = outputDtsPath + ".dts";
                if (File.Exists(tempNormDts)) File.Delete(tempNormDts);

                if (logger != null)
                {
                    logger.Log("Running post-SurCode eac3to pass -> " + Path.GetFileName(outputDtsPath));
                }
                string postArgs = "\"" + outputDtsPath + "\" \"" + tempNormDts + "\" -progressnumbers";
                ProcessResult postRes = RunEac3toCommand(tools.Eac3toExe, postArgs, eac3toWorkDir, logger, cancelToken);
                if (postRes.Cancelled) throw new OperationCanceledException("Cancelled during post-SurCode eac3to pass.");

                string postOut = (postRes.StdOut ?? "") + "\r\n" + (postRes.StdErr ?? "");
                if (postOut.IndexOf("eac3to processing took", StringComparison.OrdinalIgnoreCase) >= 0 && File.Exists(tempNormDts))
                {
                    File.Delete(outputDtsPath);
                    File.Move(tempNormDts, outputDtsPath);
                }
                else
                {
                    if (File.Exists(tempNormDts)) File.Delete(tempNormDts);
                    throw new InvalidOperationException("Post-SurCode eac3to pass failed for '" + outputDtsPath + "': " + postOut.Trim());
                }

                CleanupCompanionLogs(tempNormDts);
                CleanupCompanionLogs(outputDtsPath);

                return outputDtsPath;
            }
            finally
            {
                for (int i = 0; i < createdMonoWavs.Count; i++)
                {
                    TryDelete(createdMonoWavs[i]);
                }
                TryDelete(Path.Combine(tempRoot, baseName + " - Log.txt"));
                TryDelete(Path.Combine(outDir ?? "", baseName + ".log"));
                if (string.IsNullOrEmpty(scratchDir))
                {
                    try { Directory.Delete(tempRoot, true); } catch { }
                }
            }
        }

        private static ProcessResult RunEac3toCommand(
            string eac3toExe,
            string args,
            string workDir,
            IPipelineLogger logger,
            CancelToken cancelToken)
        {
            return ProcessRunner.Run(eac3toExe, args, workDir, delegate(string line)
            {
                string trimmed = line == null ? string.Empty : line.Replace("\0", "").Trim();
                if (trimmed.Length == 0) return;
                if (trimmed.StartsWith("process:", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("analyze:", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                if (logger != null) logger.Log("eac3to> " + trimmed);
            }, cancelToken);
        }

        /// <summary>
        /// Resolves the 6 mono WAV files in SurCode's exact input slot order:
        /// WAVEFILE1=L, WAVEFILE2=R, WAVEFILE3=SL/BL, WAVEFILE4=SR/BR, WAVEFILE5=C, WAVEFILE6=LFE.
        /// </summary>
        private static string[] ResolveSixChannelWavFiles(string dir, string baseName, List<string> cleanupList)
        {
            string l = FindFirstExisting(dir, new string[] { baseName + ".L.wav" });
            string r = FindFirstExisting(dir, new string[] { baseName + ".R.wav" });
            string sl = FindFirstExisting(dir, new string[] { baseName + ".SL.wav", baseName + ".BL.wav", baseName + ".Ls.wav" });
            string sr = FindFirstExisting(dir, new string[] { baseName + ".SR.wav", baseName + ".BR.wav", baseName + ".Rs.wav" });
            string c = FindFirstExisting(dir, new string[] { baseName + ".C.wav" });
            string lfe = FindFirstExisting(dir, new string[] { baseName + ".LFE.wav" });

            string[] allFiles = Directory.GetFiles(dir, baseName + ".*.wav");
            cleanupList.AddRange(allFiles);

            if (string.IsNullOrEmpty(l) || string.IsNullOrEmpty(r) ||
                string.IsNullOrEmpty(sl) || string.IsNullOrEmpty(sr) ||
                string.IsNullOrEmpty(c) || string.IsNullOrEmpty(lfe))
            {
                throw new FileNotFoundException(
                    "eac3to did not produce all 6 mono WAV channels (L, R, SL/BL, SR/BR, C, LFE). Found: " +
                    string.Join(", ", allFiles));
            }

            return new string[] { l, r, sl, sr, c, lfe };
        }

        private static string FindFirstExisting(string dir, string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                string p = Path.Combine(dir, names[i]);
                if (File.Exists(p)) return p;
            }
            return null;
        }

        private static void RunSurcodeUiAutomation(
            ToolPaths tools,
            string outputDtsPath,
            string[] monoOrder,
            int dtsBitrateKbps,
            IPipelineLogger logger,
            CancelToken cancelToken)
        {
            Dictionary<string, RegSavedValue> backup = BackupSurcodeRegistry();
            Process proc = null;
            try
            {
                WriteSurcodeRegistry(outputDtsPath, monoOrder, dtsBitrateKbps);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = tools.SurcodeExe;
                psi.WorkingDirectory = tools.SurcodeHomeDir;
                psi.UseShellExecute = false;

                proc = Process.Start(psi);
                if (proc == null)
                {
                    throw new InvalidOperationException("Failed to launch surcodedvd.exe.");
                }

                // Wait for DTS Encoder -> #32770 -> Button("Encode")
                IntPtr encodeBtn = IntPtr.Zero;
                Stopwatch sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 30000)
                {
                    cancelToken.ThrowIfCancelled();
                    if (proc.HasExited)
                    {
                        throw new InvalidOperationException("surcodedvd.exe exited unexpectedly before encoding started.");
                    }
                    encodeBtn = FindSurcodeEncodeButton((uint)proc.Id);
                    if (encodeBtn != IntPtr.Zero && IsWindowEnabled(encodeBtn))
                    {
                        break;
                    }
                    Thread.Sleep(250);
                }

                if (encodeBtn == IntPtr.Zero)
                {
                    throw new TimeoutException("Timed out waiting for SurCode 'DTS Encoder' / 'Encode' button.");
                }

                // Click Encode button using AudioMuxer's exact WM_LBUTTONDOWN / WM_LBUTTONUP (1,1) sequence
                IntPtr clickLParam = new IntPtr((1 << 16) | 1);
                bool encodeStarted = false;
                for (int attempt = 0; attempt < 25; attempt++)
                {
                    cancelToken.ThrowIfCancelled();
                    SendMessage(encodeBtn, WM_LBUTTONDOWN, new IntPtr(MK_LBUTTON), clickLParam);
                    SendMessage(encodeBtn, WM_LBUTTONUP, IntPtr.Zero, clickLParam);
                    Thread.Sleep(300);
                    if (!IsWindowEnabled(encodeBtn))
                    {
                        encodeStarted = true;
                        break;
                    }
                }

                if (!encodeStarted)
                {
                    throw new InvalidOperationException("SurCode Encode button did not engage encoding.");
                }

                if (logger != null) logger.Log("SurCode encoding in progress...");

                // Wait until Encode button becomes enabled again or process closes
                while (true)
                {
                    if (cancelToken != null && cancelToken.IsCancelled)
                    {
                        ProcessRunner.TryKillProcess(proc);
                        throw new OperationCanceledException("Cancelled during SurCode encoding.");
                    }
                    if (proc.HasExited)
                    {
                        break;
                    }
                    if (IsWindowEnabled(encodeBtn))
                    {
                        break;
                    }
                    Thread.Sleep(500);
                }

                ProcessRunner.TryKillProcess(proc);
            }
            finally
            {
                ProcessRunner.TryKillProcess(proc);
                if (proc != null) proc.Dispose();
                RestoreSurcodeRegistry(backup);

                // Clean up SurCode's .log file placed alongside output DTS
                string surcodeLog = Path.Combine(
                    Path.GetDirectoryName(outputDtsPath) ?? "",
                    Path.GetFileNameWithoutExtension(outputDtsPath) + ".log");
                TryDelete(surcodeLog);
            }
        }

        private static IntPtr FindSurcodeEncodeButton(uint targetPid)
        {
            IntPtr hMain = FindWindow(null, "DTS Encoder");
            if (hMain == IntPtr.Zero) return IntPtr.Zero;

            uint pid;
            GetWindowThreadProcessId(hMain, out pid);
            if (targetPid != 0 && pid != targetPid) return IntPtr.Zero;

            IntPtr hDlg = FindWindowEx(hMain, IntPtr.Zero, "#32770", null);
            if (hDlg == IntPtr.Zero) return IntPtr.Zero;

            return FindWindowEx(hDlg, IntPtr.Zero, "Button", "Encode");
        }

        private static bool IsSurcodeRunning()
        {
            Process[] procs = Process.GetProcessesByName("surcodedvd");
            bool running = procs != null && procs.Length > 0;
            if (procs != null)
            {
                for (int i = 0; i < procs.Length; i++) procs[i].Dispose();
            }
            return running;
        }

        private static Dictionary<string, RegSavedValue> BackupSurcodeRegistry()
        {
            Dictionary<string, RegSavedValue> backup = new Dictionary<string, RegSavedValue>(StringComparer.OrdinalIgnoreCase);
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(SurcodeOptionsKey, false))
            {
                if (key == null) return backup;
                for (int i = 0; i < RegistryBackupNames.Length; i++)
                {
                    string name = RegistryBackupNames[i];
                    object val = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (val != null)
                    {
                        RegSavedValue saved = new RegSavedValue();
                        saved.Value = val;
                        saved.Kind = key.GetValueKind(name);
                        backup[name] = saved;
                    }
                    else
                    {
                        backup[name] = null;
                    }
                }
            }
            return backup;
        }

        private static void WriteSurcodeRegistry(string outputDtsPath, string[] monoOrder, int bitrateKbps)
        {
            string outDir = Path.GetDirectoryName(outputDtsPath) ?? "";
            if (outDir.Length > 0 && !outDir.EndsWith("\\", StringComparison.Ordinal))
            {
                outDir += "\\";
            }

            // AudioMuxer AudioToolBox::InitRegSurcode:
            // Index 0 = 768 kbps, Index 1 = 1536 kbps (default).
            int bitrateIndex = bitrateKbps <= 768 ? 0 : 1;

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SurcodeOptionsKey))
            {
                if (key == null)
                {
                    throw new InvalidOperationException("Unable to open HKCU\\" + SurcodeOptionsKey);
                }

                key.SetValue("AC3FILELOCATION", outDir, RegistryValueKind.String);
                key.SetValue("WAVEFILE7", outputDtsPath, RegistryValueKind.String);
                key.SetValue("WAVEFILELOCATION", string.Empty, RegistryValueKind.String);
                key.SetValue("LFE CHANNEL ON", 1, RegistryValueKind.DWord);
                key.SetValue("LFE FILTER", 1, RegistryValueKind.DWord);
                key.SetValue("WAVEFILE1", monoOrder[0], RegistryValueKind.String);
                key.SetValue("WAVEFILE2", monoOrder[1], RegistryValueKind.String);
                key.SetValue("WAVEFILE3", monoOrder[2], RegistryValueKind.String);
                key.SetValue("WAVEFILE4", monoOrder[3], RegistryValueKind.String);
                key.SetValue("WAVEFILE5", monoOrder[4], RegistryValueKind.String);
                key.SetValue("WAVEFILE6", monoOrder[5], RegistryValueKind.String);
                key.SetValue("BITLENGTH", 16, RegistryValueKind.DWord);
                key.SetValue("PAD ZEROS", 1, RegistryValueKind.DWord);
                key.SetValue("SURROUND DOWNMIX", 0, RegistryValueKind.DWord);
                key.SetValue("SAMPLING RATE", 0, RegistryValueKind.DWord);
                key.SetValue("DTS BITRATE INDEX", bitrateIndex, RegistryValueKind.DWord);
            }
        }

        private static void RestoreSurcodeRegistry(Dictionary<string, RegSavedValue> backup)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(SurcodeOptionsKey))
                {
                    if (key == null) return;
                    foreach (KeyValuePair<string, RegSavedValue> kv in backup)
                    {
                        if (kv.Value == null)
                        {
                            key.DeleteValue(kv.Key, false);
                        }
                        else
                        {
                            key.SetValue(kv.Key, kv.Value.Value, kv.Value.Kind);
                        }
                    }
                }
            }
            catch
            {
            }
        }

        private static void CleanupCompanionLogs(string targetFilePath)
        {
            if (string.IsNullOrEmpty(targetFilePath)) return;
            string dir = Path.GetDirectoryName(targetFilePath) ?? "";
            string baseName = Path.GetFileNameWithoutExtension(targetFilePath);
            TryDelete(Path.Combine(dir, baseName + " - Log.txt"));
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
