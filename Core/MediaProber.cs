using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Extracts audio stream duration, bitrate, channels, and DTS frame sanity identically to AudioMuxer.
    /// </summary>
    public static class MediaProber
    {
        private const string CustomViewTemplateLine1 =
            @"Audio;%Duration/String3%\r\n%SamplingRate%\r\n%BitRate/String%\r\n%Channel(s)%\r\n%Format%\r\n%Codec/CC%\r\n%Codec/Info%\r\n%Resolution%\r\n%BitRate%\r\n%Format_Profile%\r\n%ID%\r\n%ChannelPositions/String2%\r\n";
        private const string CustomViewTemplateLine2 =
            @"General;%Format%\r\n";

        public static AudioProbeInfo Probe(ToolPaths tools, string filePath, string isolatedWorkDir, CancelToken cancelToken)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                throw new FileNotFoundException("Audio file not found.", filePath);
            }
            if (string.IsNullOrEmpty(tools.MediaInfoExe) || !File.Exists(tools.MediaInfoExe))
            {
                throw new FileNotFoundException("MediaInfo.exe not found.", tools.MediaInfoExe);
            }

            string probeDir = !string.IsNullOrEmpty(isolatedWorkDir)
                ? isolatedWorkDir
                : Path.Combine(Path.GetTempPath(), "DtsDvdMuxer_Probe_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(probeDir);

            string customViewPath = Path.Combine(probeDir, "CustomView.txt");
            string logPath = Path.Combine(probeDir, "MediaInfo.log");
            try
            {
                using (StreamWriter sw = new StreamWriter(customViewPath, false, Encoding.Default))
                {
                    sw.WriteLine(CustomViewTemplateLine1);
                    sw.WriteLine(CustomViewTemplateLine2);
                }
                if (File.Exists(logPath)) File.Delete(logPath);

                string args = "--Inform=file://CustomView.txt \"" + filePath + "\" --Logfile=MediaInfo.log";
                ProcessRunner.Run(tools.MediaInfoExe, args, probeDir, null, cancelToken);

                string raw = File.Exists(logPath)
                    ? File.ReadAllText(logPath, ProcessRunner.Latin1)
                    : string.Empty;

                AudioProbeInfo info = ParseMediaInfoOutput(filePath, raw);

                if (string.IsNullOrEmpty(info.Duration) && !string.IsNullOrEmpty(tools.Eac3toExe))
                {
                    info.Duration = ProbeDurationViaEac3to(tools, filePath, probeDir, cancelToken);
                }

                if (filePath.EndsWith(".dts", StringComparison.OrdinalIgnoreCase))
                {
                    info.DtsFrameSizeOk = IsDtsFrameSizeOk(filePath);
                }

                return info;
            }
            finally
            {
                try
                {
                    if (File.Exists(logPath)) File.Delete(logPath);
                    if (File.Exists(customViewPath)) File.Delete(customViewPath);
                    if (string.IsNullOrEmpty(isolatedWorkDir) && Directory.Exists(probeDir))
                    {
                        Directory.Delete(probeDir, true);
                    }
                }
                catch
                {
                }
            }
        }

        /// <summary>
        /// Parses raw MediaInfo CustomView.txt lines matching AudioMuxer.SplitMediaInfo and AudioListFormat logic.
        /// </summary>
        public static AudioProbeInfo ParseMediaInfoOutput(string filePath, string rawOutput)
        {
            AudioProbeInfo info = new AudioProbeInfo();
            info.FilePath = filePath;

            if (string.IsNullOrEmpty(rawOutput) || rawOutput.Trim().Length == 0)
            {
                return info;
            }

            string[] rawLines = rawOutput.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);

            // Replicate AudioMuxer::SplitMediaInfo:
            // Trim trailing empty split entry if present, save rawLines[0] (General;%Format%),
            // split " / ", and shift rawLines[1..N-1] down to index 0..N-2, placing GeneralFormat at end.
            int count = rawLines.Length;
            while (count > 1 && rawLines[count - 1].Length == 0)
            {
                count--;
            }

            string[] lines = new string[count];
            Array.Copy(rawLines, lines, count);

            bool multiSegment = false;
            if (lines.Length > 10)
            {
                if (lines[0].StartsWith("Atmos", StringComparison.Ordinal))
                {
                    multiSegment = true;
                    lines[7] = "Atmos";
                }
                else if (lines[10].StartsWith("X", StringComparison.Ordinal))
                {
                    multiSegment = true;
                    lines[7] = "DTS:X";
                }
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(new string[] { " / " }, StringSplitOptions.None);
                lines[i] = (multiSegment && parts.Length > 1) ? parts[1] : parts[0];
            }

            if (lines.Length > 1)
            {
                string first = lines[0];
                for (int i = 1; i < lines.Length; i++)
                {
                    lines[i - 1] = lines[i];
                }
                lines[lines.Length - 1] = first;
            }

            info.Duration = SafeField(lines, 0).Trim();
            info.SampleRate = SafeField(lines, 1).Trim();
            info.BitRateString = SafeField(lines, 2).Trim();
            info.Channels = SafeField(lines, 3).Trim();
            string fmt = SafeField(lines, 4).Trim().Replace("AC-3", "AC3");
            info.Format = fmt;
            info.BitDepth = SafeField(lines, 7).Trim();
            info.FormatProfile = SafeField(lines, 9).Trim();
            info.StreamId = SafeField(lines, 10).Trim();
            info.ChannelPositions = SafeField(lines, 11).Trim();
            info.GeneralFormat = lines.Length > 12 ? lines[12].Trim() : string.Empty;

            if (string.Equals(info.Format, "PCM", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(info.BitDepth))
            {
                info.AudioListFormat = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} ({1}bits) | {2}Hz | {3} | {4}Ch",
                    info.Format,
                    info.BitDepth,
                    info.SampleRate,
                    info.BitRateString,
                    info.Channels);
            }
            else
            {
                info.AudioListFormat = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} | {1}Hz | {2} | {3}Ch",
                    info.Format,
                    info.SampleRate,
                    info.BitRateString,
                    info.Channels);
            }

            info.BitRateKbps = TimingMath.ParseAudioBitrateKbps(info.BitRateString);
            if (info.BitRateKbps == 0)
            {
                string numeric = SafeField(lines, 8).Trim();
                double bps = TimingMath.ParseVal(numeric);
                if (bps > 0)
                {
                    info.BitRateKbps = (int)Math.Round(bps / 1000.0);
                }
            }

            return info;
        }

        /// <summary>
        /// Validates that an existing .dts or .ac3 stream is plain DVD-compatible audio
        /// (no DTS-HD MA / HRA / Express / DTS:X addons; valid AC3 bitrate <= 448 kbps) matching AudioMuxer rules.
        /// </summary>
        public static void ValidateDirectDvdStream(AudioProbeInfo info)
        {
            if (info == null)
            {
                throw new ArgumentNullException("info");
            }

            string ext = Path.GetExtension(info.FilePath ?? string.Empty).ToLowerInvariant();
            string fmt = (info.Format ?? string.Empty).Trim();
            string profile = (info.FormatProfile ?? string.Empty).Trim();

            if (ext == ".dts")
            {
                if (!string.Equals(fmt, "DTS", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "File '" + Path.GetFileName(info.FilePath) + "' has unexpected format '" + fmt + "' (expected plain core DTS).");
                }
                if (profile.IndexOf("MA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    profile.IndexOf("HRA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    profile.IndexOf("Express", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    string.Equals(info.BitDepth, "DTS:X", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "File '" + Path.GetFileName(info.FilePath) + "' contains DTS addon extensions (" + profile +
                        "). Only plain core DTS (without HD addons) or AC3 is accepted without conversion.");
                }
                if (!string.Equals(info.SampleRate, "48000", StringComparison.Ordinal) &&
                    !string.Equals(info.SampleRate, "96000", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "File '" + Path.GetFileName(info.FilePath) + "' has unsupported sample rate " + info.SampleRate + " Hz (expected 48000 Hz for DVD).");
                }
            }
            else if (ext == ".ac3")
            {
                if (!string.Equals(fmt, "AC3", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "File '" + Path.GetFileName(info.FilePath) + "' has unexpected format '" + fmt + "' (expected AC3).");
                }
                if (info.BitRateKbps > 448)
                {
                    throw new InvalidOperationException(
                        "File '" + Path.GetFileName(info.FilePath) + "' bitrate (" + info.BitRateKbps + " kbps) exceeds DVD AC3 maximum (448 kbps).");
                }
                if (!string.Equals(info.SampleRate, "48000", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "File '" + Path.GetFileName(info.FilePath) + "' has unsupported AC3 sample rate " + info.SampleRate + " Hz (expected 48000 Hz for DVD).");
                }
            }
        }

        /// <summary>
        /// Checks that all audio tracks in a DVD title share the same DVD stream codec family (all DTS or all AC3).
        /// </summary>
        public static void EnsureTracksCompatible(IList<AudioProbeInfo> probes)
        {
            if (probes == null || probes.Count <= 1) return;
            string baseFormat = (probes[0].Format ?? string.Empty).Trim();
            string baseRate = (probes[0].SampleRate ?? string.Empty).Trim();
            string baseChannels = (probes[0].Channels ?? string.Empty).Trim();

            for (int i = 1; i < probes.Count; i++)
            {
                string fmt = (probes[i].Format ?? string.Empty).Trim();
                string rate = (probes[i].SampleRate ?? string.Empty).Trim();
                string ch = (probes[i].Channels ?? string.Empty).Trim();

                if (!string.Equals(fmt, baseFormat, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(rate, baseRate, StringComparison.Ordinal) ||
                    !string.Equals(ch, baseChannels, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(string.Format(
                        CultureInfo.InvariantCulture,
                        "Incompatible audio streams across tracks: track 1 is {0} {1}Hz {2}ch, track {3} ({4}) is {5} {6}Hz {7}ch.",
                        baseFormat, baseRate, baseChannels,
                        i + 1, Path.GetFileName(probes[i].FilePath), fmt, rate, ch));
                }
            }
        }

        /// <summary>
        /// Exact port of AudioMuxer AudioToolBox::FindDTSSync + DTSFrameSizeOK.
        /// Checks for 0x7FFE8001 sync word and 7DC / 3ED frame size nibbles in bytes [+6,+7].
        /// </summary>
        public static bool IsDtsFrameSizeOk(string filePath)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (!fi.Exists || fi.Length < 1023)
                {
                    return false;
                }

                byte[] buf;
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    buf = br.ReadBytes(1023);
                }

                long syncOffset = 0;
                bool found = false;
                for (long i = 0; i + 3 < buf.Length; i++)
                {
                    if (buf[i] == 127 && buf[i + 1] == 254 && buf[i + 2] == 128 && buf[i + 3] == 1)
                    {
                        syncOffset = i;
                        found = true;
                        break;
                    }
                }
                if (!found || syncOffset + 7 >= buf.Length)
                {
                    return true;
                }

                string b6Hex = buf[syncOffset + 6].ToString("X2", CultureInfo.InvariantCulture);
                string b7Hex = buf[syncOffset + 7].ToString("X2", CultureInfo.InvariantCulture);
                string tag = b6Hex + b7Hex.Substring(0, 1);
                return string.Equals(tag, "7DC", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(tag, "3ED", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static string ProbeDurationViaEac3to(ToolPaths tools, string filePath, string probeDir, CancelToken cancelToken)
        {
            ProcessResult res = ProcessRunner.Run(tools.Eac3toExe, "\"" + filePath + "\"", probeDir, null, cancelToken);
            string combined = (res.StdOut ?? "") + "\r\n" + (res.StdErr ?? "");
            string[] lines = combined.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                // eac3to prints duration like "DTS, 5.1 channels, 3:45, 24 bits, 1509kbps, 48kHz"
                string[] commaParts = lines[i].Split(',');
                for (int c = 0; c < commaParts.Length; c++)
                {
                    string part = commaParts[c].Trim();
                    if (part.Contains(":"))
                    {
                        string normalized = NormalizeClockDuration(part);
                        if (!string.IsNullOrEmpty(normalized)) return normalized;
                    }
                }
            }
            return string.Empty;
        }

        private static string NormalizeClockDuration(string raw)
        {
            string[] parts = raw.Split(':');
            if (parts.Length == 2)
            {
                int m;
                double s;
                if (int.TryParse(parts[0], out m) && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out s))
                {
                    return string.Format(CultureInfo.InvariantCulture, "00:{0:00}:{1:00.000}", m, s);
                }
            }
            else if (parts.Length == 3)
            {
                int h;
                int m;
                double s;
                if (int.TryParse(parts[0], out h) && int.TryParse(parts[1], out m) &&
                    double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out s))
                {
                    return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00.000}", h, m, s);
                }
            }
            return string.Empty;
        }

        private static string SafeField(string[] arr, int index)
        {
            return (arr != null && index >= 0 && index < arr.Length && arr[index] != null) ? arr[index] : string.Empty;
        }
    }
}
