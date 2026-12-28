using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using DtsDvdMuxer.Core;

namespace DtsDvdMuxer.Tests
{
    internal static class UnitTests
    {
        private static int _failures;

        private static void AssertEqual(object expected, object actual, string label)
        {
            if (!object.Equals(expected, actual))
            {
                Console.Error.WriteLine("FAIL [{0}]: expected <{1}>, got <{2}>", label, expected, actual);
                _failures++;
            }
        }

        private static void AssertTrue(bool cond, string label)
        {
            if (!cond)
            {
                Console.Error.WriteLine("FAIL [{0}]: expected true", label);
                _failures++;
            }
        }

        private static int Main()
        {
            TestTimingMath();
            TestResolveRemainingTags();
            TestJsonRoundTrip();
            TestMediaProberSplit();
            TestPlanGeneration();
            TestRemoveIntermediateVideoTs();
            TestSlideRenderDimensions();
            TestDirectDtsAndAc3Validation();

            if (_failures == 0)
            {
                Console.WriteLine("ALL UNIT TESTS PASSED");
                return 0;
            }
            Console.Error.WriteLine("{0} UNIT TEST(S) FAILED", _failures);
            return 1;
        }

        private static void TestTimingMath()
        {
            // AudioMuxer Round is ceiling
            AssertEqual(5L, TimingMath.AudioMuxerRound(5.0), "Round exact");
            AssertEqual(6L, TimingMath.AudioMuxerRound(5.0001), "Round ceiling small");
            AssertEqual(6L, TimingMath.AudioMuxerRound(5.9), "Round ceiling large");

            // Frame conversion at 29.97002997003
            long f1 = TimingMath.ConvertTimeToFrames("00:00:04.123", TimingMath.NtscFps);
            // 4.123 * 29.97002997003 = 123.56643 -> ceil = 124
            AssertEqual(124L, f1, "ConvertToFS 4.123s");

            // Cumulative sum across tracks
            string sum = TimingMath.TimeCalc("00:00:04.123", "00:00:03.567", "+");
            AssertEqual("00:00:07.690", sum, "TimeCalc add");
            long fTotal = TimingMath.ConvertTimeToFrames(sum, TimingMath.NtscFps);
            // 7.690 * 29.97002997003 = 230.4695 -> ceil = 231
            AssertEqual(231L, fTotal, "ConvertToFS cumulative 7.690s");
            AssertEqual(107L, fTotal - f1, "Track 2 delta frames");

            // Max video bitrate clamp: 8000 - 1509 = 6491 -> clamped to 4000
            AssertEqual(4000, TimingMath.CalcMaxVideoBitrate("1 509 Kbps"), "MaxBitrate DTS 1509");
            AssertEqual(3520, TimingMath.CalcMaxVideoBitrate("4 480 Kbps"), "MaxBitrate high");
        }

        private static void TestResolveRemainingTags()
        {
            AssertEqual("Weather Report", SlideRenderer.ResolveRemainingTags("Weather Report %-%"), "Artist only drops separator");
            AssertEqual("Heavy Weather", SlideRenderer.ResolveRemainingTags("%-% Heavy Weather"), "Album only drops separator");
            AssertEqual("Weather Report - Heavy Weather", SlideRenderer.ResolveRemainingTags("Weather Report %-% Heavy Weather"), "Both keep separator");
            AssertEqual("", SlideRenderer.ResolveRemainingTags("%-%"), "Empty keeps empty");

            string txt = SlideRenderer.CreateImageText(
                "Miles Davis",
                "",
                "",
                "",
                "",
                "So What",
                "",
                PipelineRequest.DefaultTemplate,
                null,
                0);
            AssertEqual("Miles Davis\r\nSo What", txt, "Default template artist+title only");

            string txtFull = SlideRenderer.CreateImageText(
                "Miles Davis",
                "Kind of Blue",
                "",
                "",
                "",
                "So What",
                "01",
                PipelineRequest.DefaultTemplate,
                null,
                0);
            AssertEqual("Miles Davis - Kind of Blue\r\n01 - So What", txtFull, "Default template full fields");
        }

        private static void TestJsonRoundTrip()
        {
            Dictionary<string, object> obj = new Dictionary<string, object>();
            obj["artist"] = "Herbie \"Head\" Hunters";
            obj["count"] = 2;
            obj["enabled"] = true;
            obj["list"] = new string[] { "a", "b\\c" };
            string json = JsonUtil.Serialize(obj, true);
            Dictionary<string, object> back = JsonUtil.ParseObject(json);
            AssertEqual("Herbie \"Head\" Hunters", JsonUtil.GetString(back, "artist", ""), "JSON string roundtrip");
            AssertEqual(2, JsonUtil.GetInt(back, "count", 0), "JSON int roundtrip");
            AssertEqual(true, JsonUtil.GetBool(back, "enabled", false), "JSON bool roundtrip");
        }

        private static void TestMediaProberSplit()
        {
            // Simulate MediaInfo CustomView.txt raw output where General;%Format% comes FIRST,
            // followed by the 12 Audio lines.
            string simulated =
                "DTS\r\n" +
                "00:00:04.123\r\n" +
                "48000\r\n" +
                "1 509 Kbps\r\n" +
                "6\r\n" +
                "DTS\r\n" +
                "\r\n" +
                "\r\n" +
                "24\r\n" +
                "1509750\r\n" +
                "\r\n" +
                "0\r\n" +
                "Front: L C R, Side: L R, LFE\r\n";

            AudioProbeInfo info = MediaProber.ParseMediaInfoOutput("C:\\x\\01.dts", simulated);
            AssertEqual("00:00:04.123", info.Duration, "MediaInfo Duration");
            AssertEqual("48000", info.SampleRate, "MediaInfo SampleRate");
            AssertEqual("1 509 Kbps", info.BitRateString, "MediaInfo BitRateString");
            AssertEqual(1509, info.BitRateKbps, "MediaInfo BitRateKbps");
            AssertEqual("6", info.Channels, "MediaInfo Channels");
            AssertEqual("DTS", info.Format, "MediaInfo Format");
            AssertEqual("Front: L C R, Side: L R, LFE", info.ChannelPositions, "MediaInfo ChannelPositions");
        }

        private static void TestPlanGeneration()
        {
            PipelineRequest req = new PipelineRequest();
            req.Artist = "Artist";
            req.OutputDir = @"C:\Out";
            req.Tracks.Add(new TrackSpec { DtsPath = @"C:\In\01.dts", Title = "First" });
            req.Tracks.Add(new TrackSpec { DtsPath = @"C:\In\02.dts", Title = "Second" });

            List<TrackSpec> resolved = DvdAuthorPipeline.BuildResolvedTracks(req);
            List<AudioProbeInfo> probes = new List<AudioProbeInfo>();
            probes.Add(new AudioProbeInfo { Duration = "00:00:04.123", BitRateString = "1 509 Kbps", BitRateKbps = 1509, AudioListFormat = "DTS | 48000Hz | 1 509 Kbps | 6Ch" });
            probes.Add(new AudioProbeInfo { Duration = "00:00:03.567", BitRateString = "1 509 Kbps", BitRateKbps = 1509, AudioListFormat = "DTS | 48000Hz | 1 509 Kbps | 6Ch" });

            PipelinePlan plan = DvdAuthorPipeline.ComputePlan(req, resolved, probes, @"C:\Work");
            AssertEqual(2, plan.TrackFrames.Count, "Track count");
            AssertEqual(124, plan.TrackFrames[0], "Track 1 frames");
            AssertEqual(107, plan.TrackFrames[1], "Track 2 frames");
            AssertEqual(1, plan.ChapterFrames.Count, "Chapter count N-1");
            AssertEqual(123, plan.ChapterFrames[0], "Chapter 1 end frame = F1 - 1");
            AssertEqual(4000, plan.MaxVideoBitRateKbps, "Max video bitrate");
            AssertTrue(plan.HCencArgs.Contains("-chapter EncChFile.txt"), "HCenc has -chapter");
            AssertTrue(plan.MuxManBatchContent.Contains("-vidmode PS_LB"), "MuxMan 16:9 PS_LB");
            AssertTrue(plan.MuxManBatchContent.Contains("-a1_2 \"C:\\In\\02.dts\""), "MuxMan -a1_2");
            AssertTrue(plan.ImgBurnArgs.Contains("/VOLUMELABEL \"DVD\""), "ImgBurn label");
            AssertTrue(plan.ImgBurnArgs.Contains("/UDFREVISION \"1.02\""), "ImgBurn UDF 1.02");

            PipelineRequest uncReq = new PipelineRequest();
            uncReq.Artist = "Artist";
            uncReq.OutputDir = @"\\SERVER\Share\surround sound\Artist - Album";
            uncReq.Tracks.Add(new TrackSpec { DtsPath = @"C:\In\01.dts", Title = "First" });
            List<TrackSpec> resolvedUnc = DvdAuthorPipeline.BuildResolvedTracks(uncReq);
            PipelinePlan uncPlan = DvdAuthorPipeline.ComputePlan(uncReq, resolvedUnc, new AudioProbeInfo[] { probes[0] }, @"C:\WorkUnc");
            AssertEqual(@"C:\WorkUnc\VTS", uncPlan.StagingVideoTsDir, "UNC VIDEO_TS staged locally");
            AssertEqual(@"C:\WorkUnc\DVD.iso", uncPlan.StagingIsoPath, "UNC ISO staged locally");
            AssertEqual(@"\\SERVER\Share\surround sound\Artist - Album\DVD.iso", uncPlan.IsoPath, "UNC final ISO path preserved");
        }

        private static void TestRemoveIntermediateVideoTs()
        {
            string root = Path.Combine(Path.GetTempPath(), "test_vts_" + Guid.NewGuid().ToString("N"));
            string vts = Path.Combine(root, "VIDEO_TS");
            string iso = Path.Combine(root, "DVD.iso");
            string isoInside = Path.Combine(vts, "DVD.iso");
            try
            {
                Directory.CreateDirectory(vts);
                File.WriteAllText(Path.Combine(vts, "VIDEO_TS.IFO"), "x");
                AssertTrue(!DvdAuthorPipeline.RemoveIntermediateVideoTs(vts, iso, null), "Missing ISO reports not removed");
                AssertTrue(Directory.Exists(vts), "VIDEO_TS kept when ISO missing");

                File.WriteAllText(isoInside, "iso");
                AssertTrue(!DvdAuthorPipeline.RemoveIntermediateVideoTs(vts, isoInside, null), "ISO inside VIDEO_TS reports not removed");
                AssertTrue(File.Exists(isoInside), "ISO inside VIDEO_TS kept");

                File.WriteAllText(iso, "iso");
                AssertTrue(DvdAuthorPipeline.RemoveIntermediateVideoTs(vts, iso, null), "VIDEO_TS removal reported");
                AssertTrue(!Directory.Exists(vts), "VIDEO_TS removed after ISO");
                AssertTrue(File.Exists(iso), "ISO remains");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static void TestSlideRenderDimensions()
        {
            string tmpCover = Path.Combine(Path.GetTempPath(), "test_cover_" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (Bitmap cover = new Bitmap(1200, 1200, PixelFormat.Format24bppRgb))
                using (Graphics g = Graphics.FromImage(cover))
                {
                    g.Clear(Color.Navy);
                    cover.Save(tmpCover, ImageFormat.Png);
                }

                using (Bitmap slide = SlideRenderer.RenderSlideBitmap(tmpCover, "Artist\r\nTrack One"))
                {
                    AssertEqual(853, slide.Width, "Slide width");
                    AssertEqual(480, slide.Height, "Slide height");
                    AssertEqual(PixelFormat.Format32bppArgb, slide.PixelFormat, "Slide PixelFormat");
                    // Border pillarbox pixel on left edge should be pure black #000000
                    Color corner = slide.GetPixel(5, 5);
                    AssertEqual(Color.FromArgb(255, 0, 0, 0), corner, "Letterbox/pillarbox black corner");
                }
            }
            finally
            {
                if (File.Exists(tmpCover)) File.Delete(tmpCover);
            }
        }

        private static void TestDirectDtsAndAc3Validation()
        {
            AssertTrue(DvdAuthorPipeline.IsDirectDvdAudioFile(@"C:\x\track01.dts"), "DTS bypasses conversion");
            AssertTrue(DvdAuthorPipeline.IsDirectDvdAudioFile(@"C:\x\track01.AC3"), "AC3 bypasses conversion");
            AssertTrue(!DvdAuthorPipeline.IsDirectDvdAudioFile(@"C:\x\track01.wav"), "WAV requires conversion");

            AudioProbeInfo coreDts = new AudioProbeInfo
            {
                FilePath = @"C:\x\01.dts",
                Format = "DTS",
                SampleRate = "48000",
                Channels = "6",
                FormatProfile = "",
                BitRateKbps = 1510
            };
            MediaProber.ValidateDirectDvdStream(coreDts);

            AudioProbeInfo validAc3 = new AudioProbeInfo
            {
                FilePath = @"C:\x\01.ac3",
                Format = "AC3",
                SampleRate = "48000",
                Channels = "6",
                BitRateString = "448 Kbps",
                BitRateKbps = 448
            };
            MediaProber.ValidateDirectDvdStream(validAc3);

            bool rejectedAddon = false;
            try
            {
                AudioProbeInfo dtsMa = new AudioProbeInfo
                {
                    FilePath = @"C:\x\01.dts",
                    Format = "DTS",
                    SampleRate = "48000",
                    FormatProfile = "MA / Core"
                };
                MediaProber.ValidateDirectDvdStream(dtsMa);
            }
            catch (InvalidOperationException)
            {
                rejectedAddon = true;
            }
            AssertTrue(rejectedAddon, "DTS-MA addon rejected cleanly");

            bool rejectedMix = false;
            try
            {
                MediaProber.EnsureTracksCompatible(new AudioProbeInfo[] { coreDts, validAc3 });
            }
            catch (InvalidOperationException)
            {
                rejectedMix = true;
            }
            AssertTrue(rejectedMix, "Mixing DTS and AC3 rejected cleanly");

            // AC3 muxing plan generation
            PipelineRequest ac3Req = new PipelineRequest();
            ac3Req.Artist = "Artist";
            ac3Req.OutputDir = @"C:\OutAc3";
            ac3Req.Tracks.Add(new TrackSpec { SourcePath = @"C:\In\01.ac3", Title = "One" });
            List<TrackSpec> resolvedAc3 = DvdAuthorPipeline.BuildResolvedTracks(ac3Req);
            resolvedAc3[0].DtsPath = resolvedAc3[0].SourcePath;
            PipelinePlan ac3Plan = DvdAuthorPipeline.ComputePlan(
                ac3Req,
                resolvedAc3,
                new AudioProbeInfo[] { new AudioProbeInfo { Duration = "00:00:04.123", BitRateString = "448 Kbps", BitRateKbps = 448, AudioListFormat = "AC3 | 48000Hz | 448 Kbps | 6Ch" } },
                @"C:\WorkAc3");
            AssertEqual(4000, ac3Plan.MaxVideoBitRateKbps, "AC3 max video bitrate clamp");
            AssertTrue(ac3Plan.MuxManBatchContent.Contains("-a1 \"C:\\In\\01.ac3\""), "AC3 MuxMan -a1 path");
        }
    }
}
