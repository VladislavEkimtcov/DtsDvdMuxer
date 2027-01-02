using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DtsDvdMuxer.Core;

namespace DtsDvdMuxer.Cli
{
    /// <summary>
    /// Headless agent-ready CLI exposing doctor, probe, convert-dts, render-slide, plan, and run subcommands.
    /// </summary>
    public static class AgentCli
    {
        private sealed class CliLogger : IPipelineLogger
        {
            private readonly bool _jsonStream;
            private readonly bool _jsonFinalOnly;

            public CliLogger(bool jsonStream, bool jsonFinalOnly)
            {
                _jsonStream = jsonStream;
                _jsonFinalOnly = jsonFinalOnly;
            }

            public void Stage(string stageName, int percent, string message)
            {
                if (_jsonStream)
                {
                    Dictionary<string, object> evt = new Dictionary<string, object>();
                    evt["type"] = "stage";
                    evt["stage"] = stageName;
                    evt["percent"] = percent;
                    evt["message"] = message;
                    Console.WriteLine(JsonUtil.Serialize(evt, false));
                }
                else if (!_jsonFinalOnly)
                {
                    Console.WriteLine("[{0}%] {1}: {2}", percent, stageName, message);
                }
                else
                {
                    Console.Error.WriteLine("[{0}%] {1}: {2}", percent, stageName, message);
                }
            }

            public void Log(string message)
            {
                if (_jsonStream)
                {
                    Dictionary<string, object> evt = new Dictionary<string, object>();
                    evt["type"] = "log";
                    evt["message"] = message;
                    Console.WriteLine(JsonUtil.Serialize(evt, false));
                }
                else if (_jsonFinalOnly)
                {
                    Console.Error.WriteLine(message);
                }
                else
                {
                    Console.WriteLine(message);
                }
            }
        }

        public static int Run(string[] args)
        {
            if (Console.IsOutputRedirected || HasFlag(args, "--json") || HasFlag(args, "--ndjson"))
            {
                Encoding utf8NoBom = new UTF8Encoding(false);
                try { Console.OutputEncoding = utf8NoBom; } catch { }
                if (Console.IsOutputRedirected)
                {
                    try
                    {
                        StreamWriter sw = new StreamWriter(Console.OpenStandardOutput(), utf8NoBom);
                        sw.AutoFlush = true;
                        Console.SetOut(sw);
                    }
                    catch { }
                }
            }

            string cmd = args[0].Trim().ToLowerInvariant();
            string[] rest = new string[args.Length - 1];
            Array.Copy(args, 1, rest, 0, rest.Length);

            try
            {
                switch (cmd)
                {
                    case "--help":
                    case "-h":
                    case "/?":
                    case "help":
                        PrintHelp();
                        return 0;

                    case "schema":
                        return CmdSchema(rest);

                    case "presets":
                    case "list-presets":
                        return CmdPresets(rest);

                    case "show-preset":
                        return CmdShowPreset(rest);

                    case "validate":
                        return CmdValidate(rest);

                    case "doctor":
                        return CmdDoctor(rest);

                    case "probe":
                        return CmdProbe(rest);

                    case "render-slide":
                        return CmdRenderSlide(rest);

                    case "convert-dts":
                        return CmdConvertDts(rest);

                    case "build-iso":
                        return CmdBuildIso(rest);

                    case "plan":
                        return CmdPlan(rest);

                    case "run":
                        return CmdRun(rest);

                    default:
                        Console.Error.WriteLine("Unknown command: " + args[0]);
                        PrintHelp();
                        return 1;
                }
            }
            catch (Exception ex)
            {
                bool wantsJson = HasFlag(rest, "--json") || HasFlag(rest, "--ndjson");
                if (wantsJson)
                {
                    Dictionary<string, object> err = new Dictionary<string, object>();
                    err["success"] = false;
                    err["error"] = ex.Message;
                    Console.WriteLine(JsonUtil.Serialize(err, true));
                }
                else
                {
                    Console.Error.WriteLine("ERROR: " + ex.Message);
                }
                return 1;
            }
        }

        private static int CmdSchema(string[] args)
        {
            PipelineRequest sample = new PipelineRequest();
            sample.CoverImagePath = @"C:\path\to\cover.jpg";
            sample.OutputDir = @"C:\path\to\output";
            sample.DtsOutputDir = @"C:\path\to\dts_optional";
            sample.Artist = "Artist Name";
            sample.Album = "Album Name (optional)";
            sample.AutoTrackNumbers = false;
            sample.OverwriteDts = true;
            sample.BuildIso = true;
            sample.VolumeLabel = "DVD";
            sample.PresetId = "dts-1536-iso";
            sample.Deterministic = true;

            TrackSpec t1 = new TrackSpec();
            t1.SourcePath = @"C:\path\to\01_track.wav";
            t1.Title = "Track One";
            t1.TrackNumber = "01";
            sample.Tracks.Add(t1);

            TrackSpec t2 = new TrackSpec();
            t2.SourcePath = @"C:\path\to\02_track.wav";
            t2.Title = "Track Two";
            t2.TrackNumber = "02";
            sample.Tracks.Add(t2);

            Console.WriteLine(JsonUtil.Serialize(sample, true));
            return 0;
        }

        private static int CmdPresets(string[] args)
        {
            bool json = HasFlag(args, "--json");
            string presetsFile = GetOption(args, "--presets-file", null);
            List<ConversionPreset> presets = PresetCatalog.LoadAllPresets(presetsFile);

            if (json)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["success"] = true;
                res["presets"] = presets;
                Console.WriteLine(JsonUtil.Serialize(res, true));
            }
            else
            {
                Console.WriteLine("Available Conversion Presets:");
                for (int i = 0; i < presets.Count; i++)
                {
                    ConversionPreset p = presets[i];
                    Console.WriteLine("  {0,-26} [{1}] {2}", p.Id, p.AudioMode, p.DisplayName);
                    if (!string.IsNullOrEmpty(p.Description))
                    {
                        Console.WriteLine("      {0}", p.Description);
                    }
                }
            }
            return 0;
        }

        private static int CmdShowPreset(string[] args)
        {
            bool json = HasFlag(args, "--json");
            string presetId = GetOption(args, "--preset", null);
            if (string.IsNullOrEmpty(presetId))
            {
                throw new ArgumentException("--preset <id> is required.");
            }
            string presetsFile = GetOption(args, "--presets-file", null);
            ConversionPreset p = PresetCatalog.RequirePreset(presetId, presetsFile);

            if (json)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["success"] = true;
                res["preset"] = p;
                Console.WriteLine(JsonUtil.Serialize(res, true));
            }
            else
            {
                Console.WriteLine("Preset:            " + p.Id);
                Console.WriteLine("Name:              " + p.DisplayName);
                Console.WriteLine("Description:       " + p.Description);
                Console.WriteLine("Audio mode:        " + p.AudioMode);
                Console.WriteLine("DTS bitrate kbps:  " + p.DtsBitrateKbps.ToString(CultureInfo.InvariantCulture));
                Console.WriteLine("Sample rate Hz:    " + p.SampleRateHz.ToString(CultureInfo.InvariantCulture));
                Console.WriteLine("Channels:          " + p.Channels.ToString(CultureInfo.InvariantCulture));
                Console.WriteLine("Convert only:      " + (p.ConvertOnly ? "true" : "false"));
                Console.WriteLine("Build ISO:         " + (p.BuildIso ? "true" : "false"));
                Console.WriteLine("Keep temp:         " + (p.KeepTemp ? "true" : "false"));
                Console.WriteLine("Auto track #:      " + (p.AutoTrackNumbers ? "true" : "false"));
                Console.WriteLine("Track # total:     " + (p.TrackNumberTotal ? "true" : "false"));
                Console.WriteLine("Overwrite DTS:     " + (p.DefaultOverwriteDts ? "true" : "false"));
                Console.WriteLine("Volume label:      " + p.VolumeLabel);
                Console.WriteLine("Template:          " + (p.Template ?? string.Empty).Replace("\r\n", "\\r\\n"));
                if (!string.IsNullOrEmpty(p.Notes))
                {
                    Console.WriteLine("Notes:             " + p.Notes);
                }
            }
            return 0;
        }

        private static int CmdValidate(string[] args)
        {
            bool json = HasFlag(args, "--json");
            string presetsFile = GetOption(args, "--presets-file", null);
            PipelineRequest req = BuildRequestFromArgs(args, false);
            ValidationResult result = DvdAuthorPipeline.ValidateRequest(req, presetsFile);

            if (json)
            {
                Console.WriteLine(JsonUtil.Serialize(result, true));
            }
            else
            {
                Console.WriteLine("Validation: " + (result.Ok ? "OK" : "FAILED") +
                    " (errors=" + result.Errors.Count.ToString(CultureInfo.InvariantCulture) +
                    ", warnings=" + result.Warnings.Count.ToString(CultureInfo.InvariantCulture) + ")");
                if (!string.IsNullOrEmpty(result.PresetId))
                {
                    Console.WriteLine("  Preset: " + result.PresetId);
                }
                if (!string.IsNullOrEmpty(result.DeterministicWorkDir))
                {
                    Console.WriteLine("  Deterministic workDir: " + result.DeterministicWorkDir);
                }
                for (int i = 0; i < result.Errors.Count; i++)
                {
                    ValidationIssue err = result.Errors[i];
                    Console.WriteLine("  [ERROR] {0} ({1}): {2}", err.Code, err.Field, err.Message);
                }
                for (int i = 0; i < result.Warnings.Count; i++)
                {
                    ValidationIssue warn = result.Warnings[i];
                    Console.WriteLine("  [WARN]  {0} ({1}): {2}", warn.Code, warn.Field, warn.Message);
                }
            }

            return result.Ok ? 0 : 1;
        }

        private static int CmdDoctor(string[] args)
        {
            bool json = HasFlag(args, "--json");
            string toolsDir = GetOption(args, "--tools-dir", null);
            ToolPaths tools = ToolLocator.Discover(toolsDir);
            List<DiagnosticCheck> checks = ToolLocator.RunDoctor(tools);

            bool allOk = true;
            for (int i = 0; i < checks.Count; i++)
            {
                if (!checks[i].Found)
                {
                    allOk = false;
                    break;
                }
            }

            if (json)
            {
                Dictionary<string, object> result = new Dictionary<string, object>();
                result["ok"] = allOk;
                result["toolsDir"] = tools.AudioMuxerAppDataDir ?? string.Empty;
                result["surcodeHome"] = tools.SurcodeHomeDir ?? string.Empty;
                result["checks"] = checks;
                Console.WriteLine(JsonUtil.Serialize(result, true));
            }
            else
            {
                Console.WriteLine("DtsDvdMuxer Toolchain Diagnostics:");
                for (int i = 0; i < checks.Count; i++)
                {
                    DiagnosticCheck c = checks[i];
                    Console.WriteLine("  [{0}] {1,-20} {2}",
                        c.Found ? "OK" : "MISSING",
                        c.Name,
                        string.IsNullOrEmpty(c.Path) ? "(not found)" : c.Path);
                }
            }
            return allOk ? 0 : 2;
        }

        private static int CmdProbe(string[] args)
        {
            bool json = HasFlag(args, "--json");
            string toolsDir = GetOption(args, "--tools-dir", null);
            List<string> inputs = GetAllOptions(args, "--input");
            if (inputs.Count == 0)
            {
                throw new ArgumentException("At least one --input <file> is required.");
            }

            ToolPaths tools = ToolLocator.Discover(toolsDir);
            List<AudioProbeInfo> probes = new List<AudioProbeInfo>();
            CancelToken cancel = new CancelToken();

            for (int i = 0; i < inputs.Count; i++)
            {
                probes.Add(MediaProber.Probe(tools, Path.GetFullPath(inputs[i]), null, cancel));
            }

            if (json)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["success"] = true;
                res["files"] = probes;
                Console.WriteLine(JsonUtil.Serialize(res, true));
            }
            else
            {
                for (int i = 0; i < probes.Count; i++)
                {
                    AudioProbeInfo p = probes[i];
                    Console.WriteLine("{0} | {1} | {2}", Path.GetFileName(p.FilePath), p.Duration, p.AudioListFormat);
                }
            }
            return 0;
        }

        private static int CmdRenderSlide(string[] args)
        {
            string cover = GetOption(args, "--cover", "DEFAULT");
            string outBmp = GetOption(args, "--out", null);
            if (string.IsNullOrEmpty(outBmp))
            {
                throw new ArgumentException("--out <output.bmp> is required.");
            }

            string artist = GetOption(args, "--artist", string.Empty);
            string album = GetOption(args, "--album", string.Empty);
            string date = GetOption(args, "--date", string.Empty);
            string genre = GetOption(args, "--genre", string.Empty);
            string comment = GetOption(args, "--comment", string.Empty);
            string title = GetOption(args, "--title", string.Empty);
            string trackNumber = GetOption(args, "--track-number", string.Empty);
            string template = GetOption(args, "--template", PipelineRequest.DefaultTemplate);
            bool json = HasFlag(args, "--json");

            string text = SlideRenderer.CreateImageText(artist, album, date, genre, comment, title, trackNumber, template, null, 0);
            string fullOut = Path.GetFullPath(outBmp);
            SlideRenderer.RenderSlideToBmp(cover, text, fullOut);

            if (json)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["success"] = true;
                res["outputBmp"] = fullOut;
                res["width"] = SlideRenderer.NtscWidescreenWidth;
                res["height"] = SlideRenderer.NtscWidescreenHeight;
                res["renderedText"] = text;
                Console.WriteLine(JsonUtil.Serialize(res, true));
            }
            else
            {
                Console.WriteLine("Rendered slide: " + fullOut);
            }
            return 0;
        }

        private static int CmdConvertDts(string[] args)
        {
            PipelineRequest req = BuildRequestFromArgs(args, true);
            req.ConvertOnly = true;
            req.BuildIso = false;
            return ExecuteAndReport(req, HasFlag(args, "--json"), HasFlag(args, "--ndjson"));
        }

        private static int CmdBuildIso(string[] args)
        {
            PipelineRequest req = BuildRequestFromArgs(args, true);
            req.Deterministic = true;
            req.ConvertOnly = false;
            req.BuildIso = true;
            return ExecuteAndReport(req, HasFlag(args, "--json"), HasFlag(args, "--ndjson"));
        }

        private static int CmdPlan(string[] args)
        {
            PipelineRequest req = BuildRequestFromArgs(args, true);
            List<TrackSpec> resolved = DvdAuthorPipeline.BuildResolvedTracks(req);
            if (resolved.Count == 0)
            {
                throw new ArgumentException("No tracks specified.");
            }

            ToolPaths tools = ToolLocator.Discover(req.ToolsDirOverride);
            List<AudioProbeInfo> probes = new List<AudioProbeInfo>();
            CancelToken cancel = new CancelToken();

            for (int i = 0; i < resolved.Count; i++)
            {
                TrackSpec t = resolved[i];
                if (!string.IsNullOrEmpty(t.DurationOverride))
                {
                    AudioProbeInfo p = new AudioProbeInfo();
                    p.FilePath = t.DtsPath ?? t.SourcePath;
                    p.Duration = t.DurationOverride;
                    int kbps = t.BitRateKbpsOverride > 0 ? t.BitRateKbpsOverride : 1509;
                    p.BitRateKbps = kbps;
                    p.BitRateString = kbps + " Kbps";
                    p.AudioListFormat = "DTS | 48000Hz | " + p.BitRateString + " | 6Ch";
                    probes.Add(p);
                }
                else
                {
                    string f = Path.GetFullPath(t.DtsPath ?? t.SourcePath);
                    probes.Add(MediaProber.Probe(tools, f, null, cancel));
                }
            }

            string workDir;
            if (!string.IsNullOrEmpty(req.WorkDirOverride))
            {
                workDir = Path.GetFullPath(req.WorkDirOverride);
            }
            else if (req.Deterministic)
            {
                workDir = DvdAuthorPipeline.ComputeDeterministicWorkDir(req, resolved);
            }
            else
            {
                workDir = Path.Combine(Path.GetTempPath(), "DtsDvdMuxer_Plan");
            }
            PipelinePlan plan = DvdAuthorPipeline.ComputePlan(req, resolved, probes, workDir);

            bool json = HasFlag(args, "--json");
            if (json)
            {
                Dictionary<string, object> res = new Dictionary<string, object>();
                res["success"] = true;
                res["presetId"] = req.PresetId ?? string.Empty;
                res["deterministic"] = req.Deterministic;
                res["plan"] = plan;
                Console.WriteLine(JsonUtil.Serialize(res, true));
            }
            else
            {
                if (!string.IsNullOrEmpty(req.PresetId))
                {
                    Console.WriteLine("Preset: " + req.PresetId);
                }
                if (req.Deterministic)
                {
                    Console.WriteLine("Deterministic workDir: " + plan.WorkDir);
                }
                Console.WriteLine("Video bitrate max: " + plan.MaxVideoBitRateKbps + " kbps");
                Console.WriteLine("Total duration: " + plan.TotalDuration + " (" + plan.TotalFrames + " frames)");
                Console.WriteLine("Track frames: " + JoinInts(plan.TrackFrames));
                Console.WriteLine("Chapter frames: " + JoinInts(plan.ChapterFrames));
                Console.WriteLine("HCenc args: " + plan.HCencArgs);
                Console.WriteLine("ImgBurn args: " + plan.ImgBurnArgs);
            }
            return 0;
        }

        private static int CmdRun(string[] args)
        {
            PipelineRequest req = BuildRequestFromArgs(args, true);
            return ExecuteAndReport(req, HasFlag(args, "--json"), HasFlag(args, "--ndjson"));
        }

        private static int ExecuteAndReport(PipelineRequest req, bool json, bool ndjson)
        {
            CliLogger logger = new CliLogger(ndjson, json && !ndjson);
            CancelToken cancel = new CancelToken();
            ConsoleCancelEventHandler cancelHandler = delegate(object sender, ConsoleCancelEventArgs e)
            {
                e.Cancel = true;
                cancel.Cancel();
            };
            Console.CancelKeyPress += cancelHandler;
            try
            {
                PipelineReport report = DvdAuthorPipeline.Execute(req, logger, cancel);
                if (ndjson)
                {
                    Dictionary<string, object> evt = new Dictionary<string, object>();
                    evt["type"] = "result";
                    evt["report"] = report;
                    Console.WriteLine(JsonUtil.Serialize(evt, false));
                }
                else if (json)
                {
                    Console.WriteLine(JsonUtil.Serialize(report, true));
                }
                else if (report.Success)
                {
                    if (req.ConvertOnly)
                    {
                        Console.WriteLine("Converted " + report.DtsFiles.Count + " DTS file(s).");
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(report.VideoTsDir))
                        {
                            Console.WriteLine("DVD VIDEO_TS: " + report.VideoTsDir);
                        }
                        if (!string.IsNullOrEmpty(report.IsoPath))
                        {
                            Console.WriteLine("DVD ISO:      " + report.IsoPath);
                        }
                    }
                }
                else
                {
                    Console.Error.WriteLine("FAILED: " + report.Error);
                }
                return report.Success ? 0 : 1;
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }
        }

        public static PipelineRequest ParseJobJson(string jsonPath)
        {
            HashSet<string> explicitFields;
            return ParseJobJson(jsonPath, out explicitFields);
        }

        private static PipelineRequest ParseJobJson(string jsonPath, out HashSet<string> explicitFields)
        {
            string raw = File.ReadAllText(jsonPath, Encoding.UTF8);
            Dictionary<string, object> obj = JsonUtil.ParseObject(raw);
            return RequestFromDictionary(obj, Path.GetDirectoryName(Path.GetFullPath(jsonPath)), out explicitFields);
        }

        private static PipelineRequest RequestFromDictionary(Dictionary<string, object> obj, string baseDir, out HashSet<string> explicitFields)
        {
            explicitFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in obj.Keys)
            {
                explicitFields.Add(key);
            }

            PipelineRequest req = new PipelineRequest();
            req.CoverImagePath = ResolveOptionalPath(JsonUtil.GetString(obj, "coverImagePath", JsonUtil.GetString(obj, "cover", null)), baseDir);
            req.OutputDir = ResolveOptionalPath(JsonUtil.GetString(obj, "outputDir", null), baseDir);
            req.DtsOutputDir = ResolveOptionalPath(JsonUtil.GetString(obj, "dtsOutputDir", null), baseDir);
            req.IsoPath = ResolveOptionalPath(JsonUtil.GetString(obj, "isoPath", null), baseDir);
            req.VolumeLabel = JsonUtil.GetString(obj, "volumeLabel", "DVD");
            req.Artist = JsonUtil.GetString(obj, "artist", string.Empty);
            req.Album = JsonUtil.GetString(obj, "album", string.Empty);
            req.Date = JsonUtil.GetString(obj, "date", string.Empty);
            req.Genre = JsonUtil.GetString(obj, "genre", string.Empty);
            req.Comment = JsonUtil.GetString(obj, "comment", string.Empty);
            req.Template = JsonUtil.GetString(obj, "template", PipelineRequest.DefaultTemplate);
            req.DtsBitrateKbps = JsonUtil.GetInt(obj, "dtsBitrateKbps", 1536);
            req.OverwriteDts = JsonUtil.GetBool(obj, "overwriteDts", true);
            req.AutoTrackNumbers = JsonUtil.GetBool(obj, "autoTrackNumbers", false);
            req.TrackNumberTotal = JsonUtil.GetBool(obj, "trackNumberTotal", false);
            req.ConvertOnly = JsonUtil.GetBool(obj, "convertOnly", false);
            req.BuildIso = JsonUtil.GetBool(obj, "buildIso", true);
            req.KeepTemp = JsonUtil.GetBool(obj, "keepTemp", false);
            req.ToolsDirOverride = ResolveOptionalPath(JsonUtil.GetString(obj, "toolsDirOverride", null), baseDir);
            req.WorkDirOverride = ResolveOptionalPath(JsonUtil.GetString(obj, "workDirOverride", null), baseDir);
            req.PresetId = JsonUtil.GetString(obj, "presetId", JsonUtil.GetString(obj, "preset", null));
            req.Deterministic = JsonUtil.GetBool(obj, "deterministic", false);

            object tracksVal;
            if (obj.TryGetValue("tracks", out tracksVal) && tracksVal is List<object>)
            {
                List<object> list = (List<object>)tracksVal;
                for (int i = 0; i < list.Count; i++)
                {
                    Dictionary<string, object> td = list[i] as Dictionary<string, object>;
                    if (td != null)
                    {
                        TrackSpec t = new TrackSpec();
                        t.SourcePath = ResolveOptionalPath(JsonUtil.GetString(td, "sourcePath", JsonUtil.GetString(td, "source", null)), baseDir);
                        t.DtsPath = ResolveOptionalPath(JsonUtil.GetString(td, "dtsPath", null), baseDir);
                        t.Artist = JsonUtil.GetString(td, "artist", null);
                        t.Album = JsonUtil.GetString(td, "album", null);
                        t.Date = JsonUtil.GetString(td, "date", null);
                        t.Genre = JsonUtil.GetString(td, "genre", null);
                        t.Comment = JsonUtil.GetString(td, "comment", null);
                        t.Title = JsonUtil.GetString(td, "title", null);
                        t.TrackNumber = JsonUtil.GetString(td, "trackNumber", null);
                        t.DurationOverride = JsonUtil.GetString(td, "durationOverride", JsonUtil.GetString(td, "duration", null));
                        t.BitRateKbpsOverride = JsonUtil.GetInt(td, "bitRateKbpsOverride", JsonUtil.GetInt(td, "bitRateKbps", 0));
                        req.Tracks.Add(t);
                    }
                    else if (list[i] is string)
                    {
                        TrackSpec ts = new TrackSpec();
                        ts.SourcePath = ResolveOptionalPath((string)list[i], baseDir);
                        req.Tracks.Add(ts);
                    }
                }
            }
            return req;
        }

        private static string ResolveOptionalPath(string path, string baseDir)
        {
            if (string.IsNullOrEmpty(path) || string.Equals(path, "DEFAULT", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }
            if (!Path.IsPathRooted(path) && !string.IsNullOrEmpty(baseDir))
            {
                return Path.GetFullPath(Path.Combine(baseDir, path));
            }
            return path;
        }

        private static PipelineRequest BuildRequestFromArgs(string[] args, bool requireValidPreset)
        {
            string configPath = GetOption(args, "--config", null);
            string presetsFile = GetOption(args, "--presets-file", null);
            HashSet<string> explicitFields;
            PipelineRequest req;
            if (!string.IsNullOrEmpty(configPath))
            {
                req = ParseJobJson(configPath, out explicitFields);
            }
            else
            {
                req = new PipelineRequest();
                explicitFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            string cliPreset = GetOption(args, "--preset", null);
            string effectivePresetId = !string.IsNullOrEmpty(cliPreset) ? cliPreset : req.PresetId;
            if (!string.IsNullOrEmpty(effectivePresetId))
            {
                ConversionPreset preset = requireValidPreset
                    ? PresetCatalog.RequirePreset(effectivePresetId, presetsFile)
                    : PresetCatalog.FindPreset(effectivePresetId, presetsFile);
                if (preset != null)
                {
                    PresetCatalog.ApplyPresetWithOverrides(req, preset, explicitFields);
                }
                else
                {
                    req.PresetId = effectivePresetId;
                }
            }

            if (!HasOption(args, "--overwrite-dts") && !HasFlag(args, "--skip-existing-dts"))
            {
                if (string.IsNullOrEmpty(configPath) && string.IsNullOrEmpty(effectivePresetId))
                {
                    req.OverwriteDts = true;
                }
            }
            if (HasFlag(args, "--skip-existing-dts")) req.OverwriteDts = false;
            if (HasFlag(args, "--overwrite-dts")) req.OverwriteDts = true;

            string cover = GetOption(args, "--cover", null);
            if (!string.IsNullOrEmpty(cover)) req.CoverImagePath = cover;

            string outDir = GetOption(args, "--out-dir", null);
            if (!string.IsNullOrEmpty(outDir)) req.OutputDir = outDir;

            string dtsDir = GetOption(args, "--dts-dir", null);
            if (!string.IsNullOrEmpty(dtsDir)) req.DtsOutputDir = dtsDir;

            string iso = GetOption(args, "--iso", null);
            if (!string.IsNullOrEmpty(iso)) req.IsoPath = iso;

            string vol = GetOption(args, "--volume-label", null);
            if (!string.IsNullOrEmpty(vol)) req.VolumeLabel = vol;

            string artist = GetOption(args, "--artist", null);
            if (artist != null) req.Artist = artist;

            string album = GetOption(args, "--album", null);
            if (album != null) req.Album = album;

            string date = GetOption(args, "--date", null);
            if (date != null) req.Date = date;

            string genre = GetOption(args, "--genre", null);
            if (genre != null) req.Genre = genre;

            string comment = GetOption(args, "--comment", null);
            if (comment != null) req.Comment = comment;

            string template = GetOption(args, "--template", null);
            if (template != null) req.Template = template;

            string toolsDir = GetOption(args, "--tools-dir", null);
            if (!string.IsNullOrEmpty(toolsDir)) req.ToolsDirOverride = toolsDir;

            string workDir = GetOption(args, "--work-dir", null);
            if (!string.IsNullOrEmpty(workDir)) req.WorkDirOverride = workDir;

            if (HasFlag(args, "--auto-numbers")) req.AutoTrackNumbers = true;
            if (HasFlag(args, "--no-iso")) req.BuildIso = false;
            if (HasFlag(args, "--keep-temp")) req.KeepTemp = true;
            if (HasFlag(args, "--convert-only")) req.ConvertOnly = true;
            if (HasFlag(args, "--deterministic")) req.Deterministic = true;

            List<string> inputs = GetAllOptions(args, "--input");
            List<string> titles = GetAllOptions(args, "--title");
            List<string> trackNumbers = GetAllOptions(args, "--track-number");
            List<string> durations = GetAllOptions(args, "--duration");

            if (inputs.Count > 0)
            {
                req.Tracks.Clear();
                for (int i = 0; i < inputs.Count; i++)
                {
                    TrackSpec t = new TrackSpec();
                    t.SourcePath = inputs[i];
                    if (i < titles.Count) t.Title = titles[i];
                    if (i < trackNumbers.Count) t.TrackNumber = trackNumbers[i];
                    if (i < durations.Count) t.DurationOverride = durations[i];
                    req.Tracks.Add(t);
                }
            }

            return req;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("DtsDvdMuxer - Automated SurCode 1536kbps DTS / core DTS / AC3 + AudioMuxer-matched NTSC DVD ISO builder");
            Console.WriteLine();
            Console.WriteLine("Usage:");
            Console.WriteLine("  DtsDvdMuxer.exe                           Launch desktop UI");
            Console.WriteLine("  DtsDvdMuxer.exe gui [--config job.json]   Launch desktop UI preloaded");
            Console.WriteLine("  DtsDvdMuxer.exe doctor [--json]           Check toolchain availability");
            Console.WriteLine("  DtsDvdMuxer.exe schema                    Print sample job JSON config");
            Console.WriteLine("  DtsDvdMuxer.exe presets [--presets-file <path>] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe show-preset --preset <id> [--presets-file <path>] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe validate (--config <job.json> | --input ...) [--preset <id>] [--presets-file <path>] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe probe --input <file> [...] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe convert-dts --input <wav> [...] [--dts-dir <dir>] [--skip-existing-dts] [--preset <id>] [--deterministic] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe render-slide --cover <img> --out <bmp> [--artist ...] [--album ...] [--title ...] [--track-number ...] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe plan (--config <job.json> | --input ...) [--preset <id>] [--presets-file <path>] [--deterministic] [--json]");
            Console.WriteLine("  DtsDvdMuxer.exe build-iso (--config <job.json> | --input ...) [--preset <id>] [--presets-file <path>] [--json|--ndjson]");
            Console.WriteLine("  DtsDvdMuxer.exe run  (--config <job.json> | --input ...) [--preset <id>] [--presets-file <path>] [--deterministic] [--cover <img>] [--artist ...] [--title ...] [--out-dir <dir>] [--json|--ndjson]");
            Console.WriteLine();
            Console.WriteLine("Run options:");
            Console.WriteLine("  --preset <id>         Apply a conversion preset (explicit config/CLI values win)");
            Console.WriteLine("  --presets-file <path> Load custom preset definitions from JSON (merged with built-ins)");
            Console.WriteLine("  --deterministic       Use stable SHA-256 work dir and normalized metadata ordering");
            Console.WriteLine("  --input <path>        Repeatable WAV/FLAC/W64 (converted to 1536k DTS) or core .dts/.ac3 (muxed directly)");
            Console.WriteLine("  --title <text>        Repeatable track title matching --input order");
            Console.WriteLine("  --track-number <n>    Repeatable track number (optional)");
            Console.WriteLine("  --auto-numbers        Auto-fill 01, 02, ... when track-number omitted");
            Console.WriteLine("  --cover <img>         Cover image path (or DEFAULT for solid black)");
            Console.WriteLine("  --artist <name>       Album artist (baked into slide text)");
            Console.WriteLine("  --album <name>        Album name (optional)");
            Console.WriteLine("  --out-dir <dir>       Destination directory for DVD.iso (or VIDEO_TS with --no-iso)");
            Console.WriteLine("  --dts-dir <dir>       Directory to place converted .dts files");
            Console.WriteLine("  --iso <path>          Explicit output ISO path (default <out-dir>\\DVD.iso)");
            Console.WriteLine("  --no-iso              Author VIDEO_TS only without ImgBurn ISO build");
            Console.WriteLine("  --skip-existing-dts   Reuse existing .dts instead of re-encoding via SurCode");
            Console.WriteLine("  --keep-temp           Preserve VIDEO_TS and Encoding/Muxing staging files for inspection");
            Console.WriteLine("  --json / --ndjson     Machine-readable JSON output or streaming NDJSON events");
        }

        private static bool HasFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool HasOption(string[] args, string option)
        {
            return HasFlag(args, option);
        }

        private static string GetOption(string[] args, string name, string defaultValue)
        {
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return defaultValue;
        }

        private static List<string> GetAllOptions(string[] args, string name)
        {
            List<string> values = new List<string>();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    values.Add(args[i + 1]);
                }
            }
            return values;
        }

        private static string JoinInts(List<int> items)
        {
            string[] strs = new string[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                strs[i] = items[i].ToString(CultureInfo.InvariantCulture);
            }
            return string.Join(", ", strs);
        }
    }
}
