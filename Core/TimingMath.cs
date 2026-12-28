using System;
using System.Globalization;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Exact replica of AudioMuxer's time, ceiling-rounding, frame-count, and bitrate calculations.
    /// </summary>
    public static class TimingMath
    {
        /// <summary>
        /// NTSC video framerate constant observed in AudioMuxer.StartMuxingOperation (29.97002997003).
        /// </summary>
        public const double NtscFps = 29.97002997003;

        /// <summary>
        /// Exact AudioMuxer Round(Double) semantics: IIf(Int(x) == x, x, Int(x) + 1), i.e. ceiling.
        /// </summary>
        public static long AudioMuxerRound(double valueToRound)
        {
            double floored = Math.Floor(valueToRound);
            return floored == valueToRound ? (long)floored : (long)(floored + 1.0);
        }

        /// <summary>
        /// Exact AudioMuxer TimeCalc(strTime1, strTime2, op) formatted as HH:MM:SS.mmm.
        /// </summary>
        public static string TimeCalc(string strTime1, string strTime2, string op)
        {
            TimeSpan t1;
            TimeSpan t2;
            if (!TimeSpan.TryParse(strTime1, out t1) || !TimeSpan.TryParse(strTime2, out t2))
            {
                return "00:00:00.000";
            }

            TimeSpan result;
            if (string.Equals(op, "+", StringComparison.Ordinal))
            {
                result = t1 + t2;
            }
            else if (t1 > t2)
            {
                result = t1 - t2;
            }
            else
            {
                result = TimeSpan.Zero;
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:00}:{1:00}:{2:00}.{3:000}",
                (int)Math.Floor(result.TotalHours),
                result.Minutes,
                result.Seconds,
                result.Milliseconds);
        }

        /// <summary>
        /// Exact AudioMuxer TimeCalcFS(strFS1, strFS2, op) on frame strings.
        /// </summary>
        public static string TimeCalcFs(string strFs1, string strFs2, string op)
        {
            long a = (long)Math.Round(ParseVal(strFs1));
            long b = (long)Math.Round(ParseVal(strFs2));
            long res = string.Equals(op, "+", StringComparison.Ordinal) ? (a + b) : (a > b ? a - b : 0);
            return res.ToString(CultureInfo.InvariantCulture).Trim();
        }

        /// <summary>
        /// Exact AudioMuxer ConvertToFS(strTime, iFPS, InFrames): parses HH:MM:SS.mmm and ceiling-rounds to frames.
        /// </summary>
        public static long ConvertTimeToFrames(string strTime, double fps)
        {
            if (string.IsNullOrEmpty(strTime))
            {
                return 0;
            }
            string padded = strTime.PadRight(12, '0');
            int hrs = (int)Math.Round(ParseVal(SafeMid1Based(padded, 1, 2)));
            int mins = (int)Math.Round(ParseVal(SafeMid1Based(padded, 4, 2)));
            int secs = (int)Math.Round(ParseVal(SafeMid1Based(padded, 7, 2)));
            int ms = (int)Math.Round(ParseVal(SafeMid1Based(padded, 10, 3)));
            double totalFrames = ((hrs * 3600 + mins * 60 + secs) + (ms / 1000.0)) * fps;
            return AudioMuxerRound(totalFrames);
        }

        /// <summary>
        /// Exact AudioMuxer ConvertToFS(..., InFrames=false) and ConvertFSToTime(..., 0).
        /// </summary>
        public static string DblTimeToStringTime(double dblTime, int iBase, char delimiter, byte positions)
        {
            int hrs = (int)Math.Round(Math.Floor(dblTime / 3600.0));
            dblTime -= hrs * 3600;
            int mins = (int)Math.Round(Math.Floor(dblTime / 60.0));
            dblTime -= mins * 60;
            int secs = (int)Math.Round(Math.Floor(dblTime));
            dblTime -= secs;
            dblTime *= iBase;
            dblTime = Math.Floor(dblTime * 1000000.0) / 1000000.0;
            int rem = (int)AudioMuxerRound(dblTime);
            if (rem == 1000)
            {
                rem = 0;
                secs++;
                if (secs > 59)
                {
                    secs = 0;
                    mins++;
                    if (mins > 59)
                    {
                        mins = 0;
                        hrs++;
                    }
                }
            }
            string fmt = new string('0', Math.Max(0, positions - 1)) + "#";
            string sub = rem.ToString(fmt, CultureInfo.InvariantCulture);
            if (sub.Length < positions)
            {
                sub = sub.PadLeft(positions, '0');
            }
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0:00}:{1:00}:{2:00}{3}{4}",
                hrs, mins, secs, delimiter, sub);
        }

        /// <summary>
        /// Computes HCenc maxbitrate exactly as AudioMuxer EncodeIfNeeded:
        /// min(4000, 8000 - round(Val(bitrateFieldWithoutKbpsAndSpaces))).
        /// </summary>
        public static int CalcMaxVideoBitrate(string bitRateString)
        {
            int kbps = ParseAudioBitrateKbps(bitRateString);
            int maxBitrate = 8000 - kbps;
            if (maxBitrate > 4000)
            {
                maxBitrate = 4000;
            }
            return maxBitrate;
        }

        /// <summary>
        /// Parses audio bitrate kbps identically to AudioMuxer's Strings.Replace(..., "Kbps", "").Replace(" ", "") -> Val -> Math.Round.
        /// </summary>
        public static int ParseAudioBitrateKbps(string bitRateString)
        {
            if (string.IsNullOrEmpty(bitRateString))
            {
                return 0;
            }
            string cleaned = bitRateString.Replace("Kbps", "").Replace("kbps", "").Replace("kb/s", "").Replace(" ", "");
            return (int)Math.Round(ParseVal(cleaned));
        }

        /// <summary>
        /// Implements Microsoft.VisualBasic.Conversion.Val leading-numeric parsing semantics cleanly without VB dependency.
        /// </summary>
        public static double ParseVal(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return 0.0;
            }
            int i = 0;
            int len = input.Length;
            while (i < len && char.IsWhiteSpace(input[i])) i++;
            if (i >= len) return 0.0;

            bool hasSign = false;
            bool hasDot = false;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            while (i < len)
            {
                char c = input[i++];
                if (char.IsWhiteSpace(c)) continue;
                if ((c == '+' || c == '-') && !hasSign && sb.Length == 0)
                {
                    hasSign = true;
                    sb.Append(c);
                }
                else if (c == '.' && !hasDot)
                {
                    hasDot = true;
                    sb.Append(c);
                }
                else if (c >= '0' && c <= '9')
                {
                    sb.Append(c);
                }
                else
                {
                    break;
                }
            }
            double val;
            if (sb.Length > 0 && double.TryParse(sb.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
            {
                return val;
            }
            return 0.0;
        }

        private static string SafeMid1Based(string s, int oneBasedStart, int length)
        {
            int idx = oneBasedStart - 1;
            if (idx < 0 || idx >= s.Length) return string.Empty;
            int take = Math.Min(length, s.Length - idx);
            return s.Substring(idx, take);
        }
    }
}
