using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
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
            TestBuiltInPresetsCatalog();
            TestApplyPresetPreservesOverrides();
            TestCustomPresetsJsonLoading();
            TestDeterministicWorkDirStability();
            TestValidateRequest();
            TestCsprojListsAllSourceFiles();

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

        private static bool HasIssueCode(List<ValidationIssue> issues, string code)
        {
            for (int i = 0; i < issues.Count; i++)
            {
                if (string.Equals(issues[i].Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void TestBuiltInPresetsCatalog()
        {
            List<ConversionPreset> presets = PresetCatalog.GetBuiltInPresets();
            string[] requiredIds = new string[]
            {
                "dts-1536-iso",
                "dts-core-passthrough-iso",
                "ac3-448-iso",
                "quad-to-51-dts-iso",
                "dts-1536-only",
                "video-ts-only",
                "archive-iso-keep-temp",
                "car-demo-compilation"
            };
            AssertEqual(requiredIds.Length, presets.Count, "Built-in preset count");

            for (int i = 0; i < requiredIds.Length; i++)
            {
                ConversionPreset p = PresetCatalog.FindPreset(requiredIds[i], null);
                AssertTrue(p != null, "Preset exists: " + requiredIds[i]);
                if (p != null)
                {
                    AssertTrue(!string.IsNullOrEmpty(p.DisplayName), "Preset displayName: " + p.Id);
                    AssertTrue(!string.IsNullOrEmpty(p.Description), "Preset description: " + p.Id);
                    AssertTrue(!string.IsNullOrEmpty(p.AudioMode), "Preset audioMode: " + p.Id);
                }
            }

            ConversionPreset dtsPass = PresetCatalog.RequirePreset("dts-core-passthrough-iso", null);
            AssertEqual("dts-passthrough", dtsPass.AudioMode, "dts-core-passthrough-iso mode");
            AssertEqual(false, dtsPass.DefaultOverwriteDts, "dts-core-passthrough-iso overwrite");

            ConversionPreset ac3 = PresetCatalog.RequirePreset("ac3-448-iso", null);
            AssertEqual("ac3-passthrough", ac3.AudioMode, "ac3-448-iso mode");

            ConversionPreset quad = PresetCatalog.RequirePreset("quad-to-51-dts-iso", null);
            AssertEqual(4, quad.Channels, "quad-to-51-dts-iso channels");
            AssertTrue((quad.Notes ?? string.Empty).IndexOf("C/LFE", StringComparison.OrdinalIgnoreCase) >= 0, "quad note mentions C/LFE");

            ConversionPreset dtsOnly = PresetCatalog.RequirePreset("dts-1536-only", null);
            AssertEqual(true, dtsOnly.ConvertOnly, "dts-1536-only convertOnly");
            AssertEqual(false, dtsOnly.BuildIso, "dts-1536-only buildIso");

            ConversionPreset vtsOnly = PresetCatalog.RequirePreset("video-ts-only", null);
            AssertEqual(false, vtsOnly.BuildIso, "video-ts-only buildIso");
            AssertEqual(true, vtsOnly.KeepTemp, "video-ts-only keepTemp");

            ConversionPreset archive = PresetCatalog.RequirePreset("archive-iso-keep-temp", null);
            AssertEqual(true, archive.BuildIso, "archive buildIso");
            AssertEqual(true, archive.KeepTemp, "archive keepTemp");

            ConversionPreset car = PresetCatalog.RequirePreset("car-demo-compilation", null);
            AssertEqual(true, car.AutoTrackNumbers, "car-demo autoTrackNumbers");
            AssertEqual(true, car.TrackNumberTotal, "car-demo trackNumberTotal");
            AssertEqual(true, car.BuildIso, "car-demo buildIso");
            AssertTrue(car.Template.Contains("%artist%") && car.Template.Contains("%title%"), "car-demo template has artist & title");
        }

        private static void TestApplyPresetPreservesOverrides()
        {
            ConversionPreset car = PresetCatalog.RequirePreset("car-demo-compilation", null);
            ConversionPreset vtsOnly = PresetCatalog.RequirePreset("video-ts-only", null);

            // Non-overwriting apply keeps explicit non-default values
            PipelineRequest req = new PipelineRequest();
            req.VolumeLabel = "CUSTOM_LABEL";
            req.Template = "%artist% - %title%";
            req.DtsBitrateKbps = 768;
            req.BuildIso = false;
            PresetCatalog.ApplyPreset(req, car, false);
            AssertEqual("car-demo-compilation", req.PresetId, "ApplyPreset sets PresetId");
            AssertEqual("CUSTOM_LABEL", req.VolumeLabel, "ApplyPreset preserves VolumeLabel");
            AssertEqual("%artist% - %title%", req.Template, "ApplyPreset preserves Template");
            AssertEqual(768, req.DtsBitrateKbps, "ApplyPreset preserves DtsBitrateKbps");
            AssertEqual(false, req.BuildIso, "ApplyPreset preserves BuildIso=false");
            AssertEqual(true, req.AutoTrackNumbers, "ApplyPreset fills default AutoTrackNumbers");
            AssertEqual(true, req.TrackNumberTotal, "ApplyPreset fills default TrackNumberTotal");

            // Overwriting apply replaces with preset values
            PresetCatalog.ApplyPreset(req, car, true);
            AssertEqual("CAR_DEMO", req.VolumeLabel, "ApplyPreset overwrite VolumeLabel");
            AssertEqual(1536, req.DtsBitrateKbps, "ApplyPreset overwrite DtsBitrateKbps");
            AssertEqual(true, req.BuildIso, "ApplyPreset overwrite BuildIso");
            AssertEqual(car.Template, req.Template, "ApplyPreset overwrite Template");

            // Explicit field skip list protects explicit false values (e.g. overwriteDts=false, buildIso=true)
            PipelineRequest req2 = new PipelineRequest();
            req2.OverwriteDts = false;
            req2.BuildIso = true;
            HashSet<string> explicitFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            explicitFields.Add("overwriteDts");
            explicitFields.Add("buildIso");
            PresetCatalog.ApplyPresetWithOverrides(req2, vtsOnly, explicitFields);
            AssertEqual(false, req2.OverwriteDts, "ApplyPresetWithOverrides preserves overwriteDts=false");
            AssertEqual(true, req2.BuildIso, "ApplyPresetWithOverrides preserves buildIso=true");
            AssertEqual(true, req2.KeepTemp, "ApplyPresetWithOverrides applies keepTemp");
        }

        private static void TestCustomPresetsJsonLoading()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "test_presets_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            string arrayFile = Path.Combine(tmpDir, "presets_array.json");
            string wrapperFile = Path.Combine(tmpDir, "presets_wrapper.json");
            try
            {
                string arrayJson = "[\r\n" +
                    "  { \"id\": \"custom-demo\", \"displayName\": \"Custom Demo\", \"audioMode\": \"surcode-dts\", \"dtsBitrateKbps\": 768, \"volumeLabel\": \"CUSTOM\", \"keepTemp\": true },\r\n" +
                    "  { \"id\": \"dts-1536-iso\", \"displayName\": \"Overridden Default\", \"audioMode\": \"surcode-dts\", \"dtsBitrateKbps\": 1536, \"volumeLabel\": \"OVR\" }\r\n" +
                    "]";
                File.WriteAllText(arrayFile, arrayJson);

                List<ConversionPreset> merged = PresetCatalog.LoadAllPresets(arrayFile);
                AssertEqual(9, merged.Count, "Custom presets append new and replace matching id");
                ConversionPreset custom = PresetCatalog.RequirePreset("custom-demo", arrayFile);
                AssertEqual(768, custom.DtsBitrateKbps, "Custom preset bitrate");
                AssertEqual("CUSTOM", custom.VolumeLabel, "Custom preset label");
                AssertEqual(true, custom.KeepTemp, "Custom preset keepTemp");
                ConversionPreset overridden = PresetCatalog.RequirePreset("dts-1536-iso", arrayFile);
                AssertEqual("OVR", overridden.VolumeLabel, "Custom preset overrides built-in");

                string wrapperJson = "{ \"presets\": [ { \"id\": \"wrapped-preset\", \"displayName\": \"Wrapped\", \"audioMode\": \"ac3-passthrough\" } ] }";
                File.WriteAllText(wrapperFile, wrapperJson);
                ConversionPreset wrapped = PresetCatalog.RequirePreset("wrapped-preset", wrapperFile);
                AssertEqual("ac3-passthrough", wrapped.AudioMode, "Wrapper presets JSON loaded");

                bool rejectedNoId = false;
                try
                {
                    PresetCatalog.ParseCustomPresetsJson("[ { \"displayName\": \"No ID\" } ]");
                }
                catch (FormatException)
                {
                    rejectedNoId = true;
                }
                AssertTrue(rejectedNoId, "Custom preset missing id rejected");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }

        private static void TestDeterministicWorkDirStability()
        {
            string outDir = Path.Combine(Path.GetTempPath(), "ddm_det_out");
            PipelineRequest r1 = new PipelineRequest();
            r1.Deterministic = true;
            r1.PresetId = "dts-1536-iso";
            r1.Artist = "  Weather Report  ";
            r1.OutputDir = outDir;
            r1.Tracks.Add(new TrackSpec { SourcePath = Path.Combine(outDir, "01.wav"), Title = "  Birdland  " });

            PipelineRequest r2 = new PipelineRequest();
            r2.Deterministic = true;
            r2.PresetId = "DTS-1536-ISO";
            r2.Artist = "Weather Report";
            r2.OutputDir = outDir;
            r2.Tracks.Add(new TrackSpec { SourcePath = Path.Combine(outDir, "01.wav"), Title = "Birdland" });

            List<TrackSpec> res1 = DvdAuthorPipeline.BuildResolvedTracks(r1);
            List<TrackSpec> res2 = DvdAuthorPipeline.BuildResolvedTracks(r2);
            AssertEqual("Weather Report", res1[0].Artist, "Deterministic trims artist");
            AssertEqual("Birdland", res1[0].Title, "Deterministic trims title");

            string w1 = DvdAuthorPipeline.ComputeDeterministicWorkDir(r1, res1);
            string w2 = DvdAuthorPipeline.ComputeDeterministicWorkDir(r2, res2);
            AssertEqual(w1, w2, "Deterministic workDir stable across equivalent inputs");
            AssertTrue(Regex.IsMatch(Path.GetFileName(w1), "^_work_[0-9a-f]{8}$"), "Deterministic workDir name format _work_<8hex>");
            AssertEqual(Path.GetFullPath(outDir), Path.GetDirectoryName(w1), "Deterministic workDir lives under outDir");

            r2.Tracks[0].Title = "Teen Town";
            List<TrackSpec> res3 = DvdAuthorPipeline.BuildResolvedTracks(r2);
            string w3 = DvdAuthorPipeline.ComputeDeterministicWorkDir(r2, res3);
            AssertTrue(!string.Equals(w1, w3, StringComparison.Ordinal), "Deterministic workDir changes when input changes");
        }

        private static void TestValidateRequest()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "test_validate_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            string wavPath = Path.Combine(tmpDir, "01.wav");
            string dtsPath = Path.Combine(tmpDir, "02.dts");
            string ac3Path = Path.Combine(tmpDir, "03.ac3");
            string fileAsDir = Path.Combine(tmpDir, "not_a_dir");
            string outDir = Path.Combine(tmpDir, "out");
            Directory.CreateDirectory(outDir);
            try
            {
                File.WriteAllBytes(wavPath, new byte[16]);
                File.WriteAllBytes(dtsPath, new byte[16]);
                File.WriteAllBytes(ac3Path, new byte[16]);
                File.WriteAllText(fileAsDir, "x");

                // Valid request
                PipelineRequest okReq = new PipelineRequest();
                okReq.PresetId = "dts-1536-iso";
                okReq.Deterministic = true;
                okReq.OutputDir = outDir;
                okReq.Tracks.Add(new TrackSpec { SourcePath = wavPath, Title = "One" });
                ValidationResult okRes = DvdAuthorPipeline.ValidateRequest(okReq, null);
                AssertTrue(okRes.Ok, "Valid request passes validate");
                AssertTrue(!string.IsNullOrEmpty(okRes.DeterministicWorkDir), "Validate populates DeterministicWorkDir");

                // Missing file
                PipelineRequest missReq = new PipelineRequest();
                missReq.OutputDir = outDir;
                missReq.Tracks.Add(new TrackSpec { SourcePath = Path.Combine(tmpDir, "missing.wav") });
                ValidationResult missRes = DvdAuthorPipeline.ValidateRequest(missReq, null);
                AssertTrue(!missRes.Ok && HasIssueCode(missRes.Errors, "missing_file"), "Validate catches missing_file");

                // Conflicting formats (.dts + .ac3)
                PipelineRequest mixReq = new PipelineRequest();
                mixReq.OutputDir = outDir;
                mixReq.Tracks.Add(new TrackSpec { SourcePath = dtsPath });
                mixReq.Tracks.Add(new TrackSpec { SourcePath = ac3Path });
                ValidationResult mixRes = DvdAuthorPipeline.ValidateRequest(mixReq, null);
                AssertTrue(!mixRes.Ok && HasIssueCode(mixRes.Errors, "conflicting_audio_formats"), "Validate catches conflicting .dts + .ac3");

                // Conflicting formats (.wav + .ac3)
                PipelineRequest mixWavAc3 = new PipelineRequest();
                mixWavAc3.OutputDir = outDir;
                mixWavAc3.Tracks.Add(new TrackSpec { SourcePath = wavPath });
                mixWavAc3.Tracks.Add(new TrackSpec { SourcePath = ac3Path });
                ValidationResult mixWavAc3Res = DvdAuthorPipeline.ValidateRequest(mixWavAc3, null);
                AssertTrue(!mixWavAc3Res.Ok && HasIssueCode(mixWavAc3Res.Errors, "conflicting_audio_formats"), "Validate catches conflicting .wav + .ac3");

                // Invalid template
                PipelineRequest badTmpl = new PipelineRequest();
                badTmpl.OutputDir = outDir;
                badTmpl.Template = "%artist% %-% %album";
                badTmpl.Tracks.Add(new TrackSpec { SourcePath = wavPath });
                ValidationResult tmplRes = DvdAuthorPipeline.ValidateRequest(badTmpl, null);
                AssertTrue(!tmplRes.Ok && HasIssueCode(tmplRes.Errors, "invalid_template"), "Validate catches unbalanced template");

                // Unknown preset
                PipelineRequest badPreset = new PipelineRequest();
                badPreset.PresetId = "does-not-exist";
                badPreset.OutputDir = outDir;
                badPreset.Tracks.Add(new TrackSpec { SourcePath = wavPath });
                ValidationResult presetRes = DvdAuthorPipeline.ValidateRequest(badPreset, null);
                AssertTrue(!presetRes.Ok && HasIssueCode(presetRes.Errors, "unknown_preset"), "Validate catches unknown_preset");

                // Preset format mismatch
                PipelineRequest mismatch = new PipelineRequest();
                mismatch.PresetId = "dts-core-passthrough-iso";
                mismatch.OutputDir = outDir;
                mismatch.Tracks.Add(new TrackSpec { SourcePath = wavPath });
                ValidationResult mismatchRes = DvdAuthorPipeline.ValidateRequest(mismatch, null);
                AssertTrue(!mismatchRes.Ok && HasIssueCode(mismatchRes.Errors, "preset_format_mismatch"), "Validate catches preset_format_mismatch");

                // Output dir points to file
                PipelineRequest badOut = new PipelineRequest();
                badOut.OutputDir = fileAsDir;
                badOut.Tracks.Add(new TrackSpec { SourcePath = wavPath });
                ValidationResult badOutRes = DvdAuthorPipeline.ValidateRequest(badOut, null);
                AssertTrue(!badOutRes.Ok && HasIssueCode(badOutRes.Errors, "output_dir_is_file"), "Validate catches output_dir_is_file");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }

        private static string FindRepoRoot()
        {
            string dir = Environment.CurrentDirectory;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "DtsDvdMuxer.csproj")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            string asmDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            dir = asmDir;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "DtsDvdMuxer.csproj")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }

        private static void TestCsprojListsAllSourceFiles()
        {
            string root = FindRepoRoot();
            AssertTrue(!string.IsNullOrEmpty(root), "Located repo root containing DtsDvdMuxer.csproj");
            if (string.IsNullOrEmpty(root)) return;

            string csprojPath = Path.Combine(root, "DtsDvdMuxer.csproj");
            string xml = File.ReadAllText(csprojPath);
            MatchCollection matches = Regex.Matches(xml, "<Compile\\s+Include=\"([^\"]+)\"");
            HashSet<string> included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < matches.Count; i++)
            {
                string rel = matches[i].Groups[1].Value.Replace('\\', '/');
                included.Add(rel);
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                AssertTrue(File.Exists(full), "csproj file exists: " + rel);
            }

            AssertTrue(included.Contains("Core/Presets.cs"), "csproj lists Core/Presets.cs");

            string[] folders = new string[] { "Properties", "Core", "Cli", "Ui" };
            for (int f = 0; f < folders.Length; f++)
            {
                string folderPath = Path.Combine(root, folders[f]);
                if (!Directory.Exists(folderPath)) continue;
                string[] csFiles = Directory.GetFiles(folderPath, "*.cs");
                for (int i = 0; i < csFiles.Length; i++)
                {
                    string rel = folders[f] + "/" + Path.GetFileName(csFiles[i]);
                    AssertTrue(included.Contains(rel), "csproj includes " + rel);
                }
            }
            AssertTrue(included.Contains("Program.cs"), "csproj includes Program.cs");
        }
    }
}
