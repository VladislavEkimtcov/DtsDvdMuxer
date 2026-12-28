using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Discovers external AudioMuxer companion tools, SurCode DVD-DTS, AviSynth, and ImgBurn cleanly across 32/64-bit views.
    /// </summary>
    public static class ToolLocator
    {
        public static ToolPaths Discover(string toolsDirOverride)
        {
            ToolPaths paths = new ToolPaths();
            string appDataAm = FindCompanionToolsDir(toolsDirOverride);
            paths.AudioMuxerAppDataDir = appDataAm;

            if (!string.IsNullOrEmpty(appDataAm))
            {
                paths.Eac3toExe = ExistingOrNull(Path.Combine(appDataAm, @"Eac3to\eac3to.exe"));
                paths.HCencExe = ExistingOrNull(Path.Combine(appDataAm, @"Encoding\HCenc_023.exe"));
                paths.HCIni = ExistingOrNull(Path.Combine(appDataAm, @"Encoding\HC.ini"));
                paths.BatchMuxExe = ExistingOrNull(Path.Combine(appDataAm, @"Muxing\BatchMux.exe"));
                paths.MuxManExe = ExistingOrNull(Path.Combine(appDataAm, @"Muxing\MuxMan.exe"));
                paths.MuxManDir = Directory.Exists(Path.Combine(appDataAm, "Muxing"))
                    ? Path.Combine(appDataAm, "Muxing")
                    : null;
                paths.MuxManPalette = ExistingOrNull(Path.Combine(appDataAm, @"Muxing\MuxMan.Palette.txt"));
                paths.MediaInfoExe = ExistingOrNull(Path.Combine(appDataAm, @"MediaInfo\MediaInfo.exe"));
            }

            paths.SurcodeHomeDir = FindSurcodeHome();
            if (!string.IsNullOrEmpty(paths.SurcodeHomeDir))
            {
                paths.SurcodeExe = ExistingOrNull(Path.Combine(paths.SurcodeHomeDir, "surcodedvd.exe"));
            }

            paths.ImgBurnExe = FindImgBurnExe();
            paths.AviSynthDll = FindAviSynthDll();

            return paths;
        }

        public static List<DiagnosticCheck> RunDoctor(ToolPaths p)
        {
            List<DiagnosticCheck> checks = new List<DiagnosticCheck>();
            checks.Add(MakeCheck("eac3to", p.Eac3toExe, "Decodes WAV/DTS into 6 mono WAVs and normalizes SurCode DTS."));
            checks.Add(MakeCheck("SurCode DVD-DTS", p.SurcodeExe, "Encodes 6 mono WAVs to 1536 kbps DTS."));
            checks.Add(MakeCheck("MediaInfo", p.MediaInfoExe, "Extracts AudioMuxer CustomView duration and bitrate metadata."));
            checks.Add(MakeCheck("AviSynth DLL", p.AviSynthDll, "Frameserves TmpImage%03d.bmp + Spline64Resize via EncAVS.avs."));
            checks.Add(MakeCheck("HCenc 023", p.HCencExe, "Encodes MPEG-2 elementary stream EncVid.m2v (NTSC 16:9)."));
            checks.Add(MakeCheck("HC.ini", p.HCIni, "Base HCenc settings copied into working encoding folder."));
            checks.Add(MakeCheck("BatchMux", p.BatchMuxExe, "Invokes MuxMan with MuxManBatch.txt arguments."));
            checks.Add(MakeCheck("MuxMan", p.MuxManExe, "Authors compliant DVD VIDEO_TS folder and DTS chapters."));
            checks.Add(MakeCheck("MuxMan.Palette.txt", p.MuxManPalette, "MuxMan color palette referenced by BatchMux."));
            checks.Add(MakeCheck("ImgBurn", p.ImgBurnExe, "Builds ISO9660 + UDF 1.02 DVD.iso image."));
            return checks;
        }

        public static void EnsureRequiredTools(ToolPaths p, bool requireSurcode, bool requireIso, bool convertOnly)
        {
            List<string> missing = new List<string>();
            if (requireSurcode)
            {
                if (string.IsNullOrEmpty(p.Eac3toExe)) missing.Add("eac3to.exe");
                if (string.IsNullOrEmpty(p.SurcodeExe)) missing.Add("surcodedvd.exe (SurCode DVD-DTS)");
            }
            if (!convertOnly)
            {
                if (string.IsNullOrEmpty(p.MediaInfoExe)) missing.Add("MediaInfo.exe");
                if (string.IsNullOrEmpty(p.AviSynthDll)) missing.Add("avisynth.dll");
                if (string.IsNullOrEmpty(p.HCencExe)) missing.Add("HCenc_023.exe");
                if (string.IsNullOrEmpty(p.BatchMuxExe)) missing.Add("BatchMux.exe");
                if (string.IsNullOrEmpty(p.MuxManExe)) missing.Add("MuxMan.exe");
                if (string.IsNullOrEmpty(p.MuxManPalette)) missing.Add("MuxMan.Palette.txt");
                if (requireIso && string.IsNullOrEmpty(p.ImgBurnExe)) missing.Add("ImgBurn.exe");
            }
            if (missing.Count > 0)
            {
                throw new FileNotFoundException("Missing required tool(s): " + string.Join(", ", missing.ToArray()));
            }
        }

        private static string FindCompanionToolsDir(string toolsDirOverride)
        {
            List<string> candidates = new List<string>();
            if (!string.IsNullOrEmpty(toolsDirOverride)) candidates.Add(toolsDirOverride);

            string envOverride = Environment.GetEnvironmentVariable("DTSDVDMUXER_TOOLS_DIR");
            if (!string.IsNullOrEmpty(envOverride)) candidates.Add(envOverride);

            string amEnv = Environment.GetEnvironmentVariable("AUDIOMUXER_TOOLS_DIR");
            if (!string.IsNullOrEmpty(amEnv)) candidates.Add(amEnv);

            candidates.Add(AppDomain.CurrentDomain.BaseDirectory);
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioMuxer"));

            for (int i = 0; i < candidates.Count; i++)
            {
                string dir = candidates[i];
                if (!string.IsNullOrEmpty(dir) &&
                    File.Exists(Path.Combine(dir, @"Eac3to\eac3to.exe")))
                {
                    return dir;
                }
            }

            string defaultAm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AudioMuxer");
            return Directory.Exists(defaultAm) ? defaultAm : null;
        }

        private static string FindSurcodeHome()
        {
            string reg = ReadRegistryValueAcrossViews(
                RegistryHive.LocalMachine,
                @"SOFTWARE\Minnetonka Audio Software\SurCode DVD-DTS",
                "Home");
            if (!string.IsNullOrEmpty(reg) && File.Exists(Path.Combine(reg, "surcodedvd.exe")))
            {
                return reg;
            }

            string[] fallbacks = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Minnetonka Audio Software\SurCode DVD-DTS"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Minnetonka Audio Software\SurCode DVD-DTS")
            };
            for (int i = 0; i < fallbacks.Length; i++)
            {
                if (!string.IsNullOrEmpty(fallbacks[i]) && File.Exists(Path.Combine(fallbacks[i], "surcodedvd.exe")))
                {
                    return fallbacks[i];
                }
            }
            return reg;
        }

        private static string FindImgBurnExe()
        {
            string installLoc = ReadRegistryValueAcrossViews(
                RegistryHive.LocalMachine,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ImgBurn",
                "InstallLocation");
            if (!string.IsNullOrEmpty(installLoc))
            {
                string candidate = Path.Combine(installLoc.Trim('"'), "ImgBurn.exe");
                if (File.Exists(candidate)) return candidate;
            }

            string hkcuDir = ReadRegistryValue(RegistryHive.CurrentUser, RegistryView.Default, @"Software\ImgBurn", "InstallDirectory");
            if (!string.IsNullOrEmpty(hkcuDir))
            {
                string candidate = Path.Combine(hkcuDir.Trim('"'), "ImgBurn.exe");
                if (File.Exists(candidate)) return candidate;
            }

            string[] fallbacks = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"ImgBurn\ImgBurn.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"ImgBurn\ImgBurn.exe")
            };
            for (int i = 0; i < fallbacks.Length; i++)
            {
                if (!string.IsNullOrEmpty(fallbacks[i]) && File.Exists(fallbacks[i]))
                {
                    return fallbacks[i];
                }
            }
            return null;
        }

        private static string FindAviSynthDll()
        {
            string sysX86 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
            string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string c1 = ExistingOrNull(Path.Combine(sysX86, "avisynth.dll"));
            if (!string.IsNullOrEmpty(c1)) return c1;
            return ExistingOrNull(Path.Combine(sys, "avisynth.dll"));
        }

        private static string ReadRegistryValueAcrossViews(RegistryHive hive, string subKey, string valueName)
        {
            string v32 = ReadRegistryValue(hive, RegistryView.Registry32, subKey, valueName);
            if (!string.IsNullOrEmpty(v32)) return v32;
            return ReadRegistryValue(hive, RegistryView.Registry64, subKey, valueName);
        }

        private static string ReadRegistryValue(RegistryHive hive, RegistryView view, string subKey, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey key = baseKey.OpenSubKey(subKey))
                {
                    if (key == null) return null;
                    object val = key.GetValue(valueName);
                    return val != null ? val.ToString() : null;
                }
            }
            catch
            {
                return null;
            }
        }

        private static string ExistingOrNull(string path)
        {
            return (!string.IsNullOrEmpty(path) && File.Exists(path)) ? path : null;
        }

        private static DiagnosticCheck MakeCheck(string name, string path, string details)
        {
            DiagnosticCheck c = new DiagnosticCheck();
            c.Name = name;
            c.Found = !string.IsNullOrEmpty(path) && File.Exists(path);
            c.Path = path ?? string.Empty;
            c.Details = details;
            return c;
        }
    }
}
