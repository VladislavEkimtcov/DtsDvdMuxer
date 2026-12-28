using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// End-to-end AudioMuxer-equivalent DVD-DTS authoring pipeline:
    /// WAV -> 1536 kbps DTS (SurCode + eac3to) -> MediaInfo probe -> GDI+ slides -> AviSynth -> HCenc -> BatchMux/MuxMan -> ImgBurn ISO.
    /// </summary>
    public static class DvdAuthorPipeline
    {
        public static List<TrackSpec> BuildResolvedTracks(PipelineRequest req)
        {
            List<TrackSpec> list = new List<TrackSpec>();
            if (req == null || req.Tracks == null) return list;

            int total = req.Tracks.Count;
            int digits = Math.Max(2, total.ToString(CultureInfo.InvariantCulture).Length);

            for (int i = 0; i < total; i++)
            {
                TrackSpec src = req.Tracks[i];
                TrackSpec t = new TrackSpec();
                t.SourcePath = src.SourcePath;
                t.DtsPath = src.DtsPath;
                t.Artist = FirstNonEmpty(src.Artist, req.Artist);
                t.Album = FirstNonEmpty(src.Album, req.Album);
                t.Date = FirstNonEmpty(src.Date, req.Date);
                t.Genre = FirstNonEmpty(src.Genre, req.Genre);
                t.Comment = FirstNonEmpty(src.Comment, req.Comment);
                t.DurationOverride = src.DurationOverride;
                t.BitRateKbpsOverride = src.BitRateKbpsOverride;

                string defaultTitle = !string.IsNullOrEmpty(src.SourcePath)
                    ? Path.GetFileNameWithoutExtension(src.SourcePath)
                    : (!string.IsNullOrEmpty(src.DtsPath) ? Path.GetFileNameWithoutExtension(src.DtsPath) : "");
                t.Title = !string.IsNullOrEmpty(src.Title) ? src.Title : defaultTitle;

                if (!string.IsNullOrEmpty(src.TrackNumber))
                {
                    t.TrackNumber = src.TrackNumber;
                }
                else if (req.AutoTrackNumbers)
                {
                    string num = (i + 1).ToString(new string('0', digits), CultureInfo.InvariantCulture);
                    t.TrackNumber = req.TrackNumberTotal
                        ? (num + "/" + total.ToString(new string('0', digits), CultureInfo.InvariantCulture))
                        : num;
                }
                else
                {
                    t.TrackNumber = string.Empty;
                }

                list.Add(t);
            }
            return list;
        }

        /// <summary>
        /// Computes exact scripts, frame numbers, chapter frames, bitrates, and external CLI args
        /// from a resolved list of tracks + AudioProbeInfos (supports dry-run planning cleanly).
        /// </summary>
        public static PipelinePlan ComputePlan(
            PipelineRequest req,
            IList<TrackSpec> resolvedTracks,
            IList<AudioProbeInfo> probes,
            string workDir)
        {
            if (resolvedTracks == null || resolvedTracks.Count == 0)
            {
                throw new ArgumentException("At least one audio track is required.");
            }
            if (probes == null || probes.Count != resolvedTracks.Count)
            {
                throw new ArgumentException("Probe list must match resolved track count.");
            }

            PipelinePlan plan = new PipelinePlan();
            plan.WorkDir = workDir;
            plan.EncodingDir = Path.Combine(workDir, "Encoding");
            plan.MuxingDir = Path.Combine(workDir, "Muxing");

            string outDir = string.IsNullOrEmpty(req.OutputDir)
                ? Path.GetDirectoryName(resolvedTracks[0].DtsPath ?? resolvedTracks[0].SourcePath)
                : Path.GetFullPath(req.OutputDir);
            if (string.IsNullOrEmpty(outDir)) outDir = Environment.CurrentDirectory;

            plan.VideoTsDir = Path.Combine(outDir, "VIDEO_TS");
            // BatchMux 1.3 rejects destination folder paths longer than ~120 chars or UNC paths; stage in short local temp dir if needed.
            bool needsLocalVideoTsStaging = plan.VideoTsDir.Length > 115
                || plan.VideoTsDir.StartsWith(@"\\", StringComparison.Ordinal);
            plan.StagingVideoTsDir = needsLocalVideoTsStaging
                ? Path.Combine(workDir, "VTS")
                : plan.VideoTsDir;
            plan.IsoPath = !string.IsNullOrEmpty(req.IsoPath)
                ? Path.GetFullPath(req.IsoPath)
                : Path.Combine(outDir, (string.IsNullOrEmpty(req.VolumeLabel) ? "DVD" : req.VolumeLabel) + ".iso");
            plan.StagingIsoPath = plan.IsoPath.StartsWith(@"\\", StringComparison.Ordinal)
                ? Path.Combine(workDir, Path.GetFileName(plan.IsoPath))
                : plan.IsoPath;

            List<string> allTitles = new List<string>();
            for (int i = 0; i < resolvedTracks.Count; i++)
            {
                allTitles.Add(resolvedTracks[i].Title ?? string.Empty);
            }

            AudioProbeInfo firstProbe = probes[0];
            plan.AudioListFormat = firstProbe.AudioListFormat ?? string.Empty;
            plan.AudioBitRateKbps = firstProbe.BitRateKbps > 0
                ? firstProbe.BitRateKbps
                : TimingMath.ParseAudioBitrateKbps(firstProbe.BitRateString);
            int maxVideo = 8000 - plan.AudioBitRateKbps;
            if (maxVideo > 4000) maxVideo = 4000;
            plan.MaxVideoBitRateKbps = maxVideo;

            // Exact CreateMuxFiles cumulative duration & ceiling frame calculation
            string strTimeSum = "00:00:00.000";
            long runningFrames = 0;
            StringBuilder avs = new StringBuilder();
            avs.AppendFormat(
                CultureInfo.InvariantCulture,
                "Framelist = ImageSource(\"TmpImage%03d.bmp\", start=1, end={0}, fps=29.970, use_DevIL = false)\r\n",
                resolvedTracks.Count);

            StringBuilder muxBatch = new StringBuilder();
            muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-d \"{0}\"\r\n", plan.StagingVideoTsDir);
            muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-muxman \"{0}\"\r\n", plan.MuxingDir);
            muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-l \"{0}\"\r\n", Path.Combine(plan.MuxingDir, "BatchMux.log"));
            muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-mxp \"{0}\"\r\n", Path.Combine(plan.MuxingDir, "BatchMux.mxp"));
            muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-palette \"{0}\"\r\n", Path.Combine(plan.MuxingDir, "MuxMan.Palette.txt"));
            muxBatch.AppendLine("-vidmode PS_LB");

            for (int i = 0; i < resolvedTracks.Count; i++)
            {
                TrackSpec track = resolvedTracks[i];
                AudioProbeInfo probe = probes[i];
                string dtsFile = !string.IsNullOrEmpty(track.DtsPath) ? track.DtsPath : track.SourcePath;
                plan.DtsFiles.Add(dtsFile);

                string dur = !string.IsNullOrEmpty(track.DurationOverride) ? track.DurationOverride : probe.Duration;
                if (string.IsNullOrEmpty(dur))
                {
                    throw new InvalidOperationException("Missing duration for track " + (i + 1) + " (" + dtsFile + ").");
                }

                long trackFrames;
                if (i == 0)
                {
                    strTimeSum = dur;
                    runningFrames = TimingMath.ConvertTimeToFrames(strTimeSum, TimingMath.NtscFps);
                    trackFrames = runningFrames;
                }
                else
                {
                    strTimeSum = TimingMath.TimeCalc(strTimeSum, dur, "+");
                    long newCumulative = TimingMath.ConvertTimeToFrames(strTimeSum, TimingMath.NtscFps);
                    trackFrames = newCumulative - runningFrames;
                    runningFrames = newCumulative;
                }

                plan.TrackFrames.Add((int)trackFrames);

                if (i + 1 < resolvedTracks.Count)
                {
                    plan.ChapterFrames.Add((int)(runningFrames - 1));
                }

                string slideFile = string.Format(
                    CultureInfo.InvariantCulture,
                    "TmpImage{0:000}.bmp",
                    i + 1);
                plan.SlideFiles.Add(Path.Combine(plan.EncodingDir, slideFile));

                string slideText = SlideRenderer.CreateImageText(
                    track.Artist,
                    track.Album,
                    track.Date,
                    track.Genre,
                    track.Comment,
                    track.Title,
                    track.TrackNumber,
                    req.Template,
                    allTitles,
                    i);
                plan.RenderedTexts.Add(slideText);

                // EncAVS.avs per-track clip
                avs.AppendFormat(CultureInfo.InvariantCulture, "Newvid = (Trim(Framelist, {0}, -1))\r\n", i);
                avs.AppendLine("Newvid = Spline64Resize(Newvid,720,480)");
                avs.AppendFormat(CultureInfo.InvariantCulture, "NewVid = Loop(NewVid,{0})\r\n", trackFrames);
                avs.AppendLine(i == 0 ? "ResultVid = NewVid" : "ResultVid = ResultVid + NewVid");

                // MuxManBatch.txt video & audio lines matching AudioMuxer CreateMuxFiles
                if (i == 0)
                {
                    muxBatch.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "-v \"{0}\"\r\n",
                        Path.Combine(plan.EncodingDir, "EncVid.m2v"));
                    muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-a1 \"{0}\"\r\n", dtsFile.Trim());
                    muxBatch.AppendLine("-a1lang en");
                    muxBatch.AppendLine("-a1ext 1");
                }
                else
                {
                    muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-a1_{0} \"{1}\"\r\n", i + 1, dtsFile.Trim());
                }
            }

            avs.AppendLine("ResultVid.ConvertToYV12().AssumeFPS(\"ntsc_video\")");
            plan.TotalFrames = (int)runningFrames;
            plan.TotalDuration = strTimeSum;
            plan.EncAvsContent = avs.ToString();

            if (resolvedTracks.Count > 1)
            {
                string encChPath = Path.Combine(plan.EncodingDir, "EncChFile.txt");
                muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-cellfr \"{0}\"\r\n", encChPath);
                muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-progfr \"{0}\"\r\n", encChPath);
                muxBatch.AppendFormat(CultureInfo.InvariantCulture, "-chapfr \"{0}\"\r\n", encChPath);
            }
            plan.MuxManBatchContent = muxBatch.ToString();

            StringBuilder hcArgs = new StringBuilder();
            hcArgs.AppendFormat(
                CultureInfo.InvariantCulture,
                "-i EncAVS.avs -o EncVid.m2v -aspectratio 16:9 -maxbitrate {0} -cq_maxbitrate 5 -dc_prec 9 -profile fast -noscene -closedgops -progressive -matrix mpeg -wait 0 -log Encoding.log -silent",
                plan.MaxVideoBitRateKbps);
            if (resolvedTracks.Count > 1)
            {
                hcArgs.Append(" -chapter EncChFile.txt");
            }
            plan.HCencArgs = hcArgs.ToString();

            string muxManBatchPath = Path.Combine(plan.EncodingDir, "MuxManBatch.txt");
            plan.BatchMuxArgs = "-arglist \"" + muxManBatchPath + "\"";

            string imgBurnLog = Path.Combine(plan.MuxingDir, "ImgBurn.log");
            string volLabel = string.IsNullOrEmpty(req.VolumeLabel) ? "DVD" : req.VolumeLabel;
            plan.ImgBurnArgs = string.Format(
                CultureInfo.InvariantCulture,
                "/MODE BUILD /BUILDINPUTMODE STANDARD /BUILDOUTPUTMODE IMAGEFILE /VOLUMELABEL \"{0}\" /FILESYSTEM \"ISO9660 + UDF\" /UDFREVISION \"1.02\" /OVERWRITE YES /TESTMODE NO /VERIFY NO /DELETEIMAGE NO /DELETESOURCE NO /START /CLOSE /NOIMAGEDETAILS /CERTIFICATEFOLDER NO /PRESERVEFULLPATHNAMES NO /RECURSESUBDIRECTORIES YES /NOSAVESETTINGS /WAITFORMEDIA /SRC \"{1}\\\" /DEST \"{2}\" /LOG \"{3}\"",
                volLabel,
                plan.StagingVideoTsDir,
                plan.StagingIsoPath,
                imgBurnLog);

            return plan;
        }

        /// <summary>
        /// Executes the complete pipeline (WAV->DTS, probing, slides, HCenc, BatchMux/MuxMan, ImgBurn ISO).
        /// </summary>
        public static bool IsDirectDvdAudioFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".dts" || ext == ".ac3";
        }

        public static PipelineReport Execute(
            PipelineRequest req,
            IPipelineLogger logger,
            CancelToken cancelToken)
        {
            if (req == null) throw new ArgumentNullException("req");
            if (cancelToken == null) cancelToken = new CancelToken();

            PipelineReport report = new PipelineReport();
            bool createdTempWorkDir = false;
            string workDir = !string.IsNullOrEmpty(req.WorkDirOverride)
                ? Path.GetFullPath(req.WorkDirOverride)
                : Path.Combine(Path.GetTempPath(), "DDM_" + Guid.NewGuid().ToString("N").Substring(0, 6));

            if (string.IsNullOrEmpty(req.WorkDirOverride))
            {
                createdTempWorkDir = true;
            }
            report.WorkDir = workDir;

            try
            {
                List<TrackSpec> resolvedTracks = BuildResolvedTracks(req);
                if (resolvedTracks.Count == 0)
                {
                    throw new InvalidOperationException("No input audio tracks provided.");
                }

                bool needsSurcodeConversion = false;
                for (int i = 0; i < resolvedTracks.Count; i++)
                {
                    string src = resolvedTracks[i].SourcePath ?? string.Empty;
                    string dts = resolvedTracks[i].DtsPath ?? string.Empty;
                    if (string.IsNullOrEmpty(dts) && !IsDirectDvdAudioFile(src))
                    {
                        needsSurcodeConversion = true;
                        break;
                    }
                }

                ToolPaths tools = ToolLocator.Discover(req.ToolsDirOverride);
                ToolLocator.EnsureRequiredTools(tools, needsSurcodeConversion, !req.ConvertOnly && req.BuildIso, req.ConvertOnly);

                Directory.CreateDirectory(workDir);
                string surcodeScratch = Path.Combine(workDir, "Surcode");
                string probeDir = Path.Combine(workDir, "MediaInfo");
                string encodingDir = Path.Combine(workDir, "Encoding");
                string muxingDir = Path.Combine(workDir, "Muxing");
                Directory.CreateDirectory(surcodeScratch);
                Directory.CreateDirectory(probeDir);
                Directory.CreateDirectory(encodingDir);
                Directory.CreateDirectory(muxingDir);

                // Stage 1: Multichannel WAV -> 1536 kbps DTS (plain core .dts and .ac3 pass through directly)
                Stopwatch stageWatch = Stopwatch.StartNew();
                if (needsSurcodeConversion)
                {
                    if (logger != null) logger.Stage("convert_dts", 10, "Converting input WAVs to 1536 kbps DTS...");
                }
                else
                {
                    if (logger != null) logger.Stage("convert_dts", 15, "Using existing DTS/AC3 input streams without conversion.");
                }

                for (int i = 0; i < resolvedTracks.Count; i++)
                {
                    cancelToken.ThrowIfCancelled();
                    TrackSpec track = resolvedTracks[i];
                    if (!string.IsNullOrEmpty(track.DtsPath))
                    {
                        track.DtsPath = Path.GetFullPath(track.DtsPath);
                    }
                    else if (IsDirectDvdAudioFile(track.SourcePath))
                    {
                        track.DtsPath = Path.GetFullPath(track.SourcePath);
                    }
                    else
                    {
                        string srcFull = Path.GetFullPath(track.SourcePath);
                        string dtsTargetDir = !string.IsNullOrEmpty(req.DtsOutputDir)
                            ? Path.GetFullPath(req.DtsOutputDir)
                            : Path.GetDirectoryName(srcFull);
                        string targetDts = Path.Combine(dtsTargetDir ?? "", Path.GetFileNameWithoutExtension(srcFull) + ".dts");
                        string trackScratch = Path.Combine(surcodeScratch, "t" + (i + 1));
                        track.DtsPath = SurcodeConverter.ConvertToDts1536(
                            tools,
                            srcFull,
                            targetDts,
                            trackScratch,
                            req.OverwriteDts,
                            req.DtsBitrateKbps > 0 ? req.DtsBitrateKbps : 1536,
                            logger,
                            cancelToken);
                    }

                    report.AudioFiles.Add(track.DtsPath);
                    if (track.DtsPath.EndsWith(".dts", StringComparison.OrdinalIgnoreCase))
                    {
                        report.DtsFiles.Add(track.DtsPath);
                    }
                }
                report.StepTimingsMs["convert_dts"] = stageWatch.ElapsedMilliseconds;

                if (req.ConvertOnly)
                {
                    report.Success = true;
                    return report;
                }

                // Stage 2: MediaInfo probe & validation
                stageWatch.Restart();
                if (logger != null) logger.Stage("probe", 35, "Probing audio streams with MediaInfo...");
                List<AudioProbeInfo> probes = new List<AudioProbeInfo>();
                for (int i = 0; i < resolvedTracks.Count; i++)
                {
                    cancelToken.ThrowIfCancelled();
                    AudioProbeInfo probe = MediaProber.Probe(tools, resolvedTracks[i].DtsPath, probeDir, cancelToken);
                    MediaProber.ValidateDirectDvdStream(probe);
                    probes.Add(probe);
                }
                MediaProber.EnsureTracksCompatible(probes);
                report.StepTimingsMs["probe"] = stageWatch.ElapsedMilliseconds;

                PipelinePlan plan = ComputePlan(req, resolvedTracks, probes, workDir);
                report.Plan = plan;
                report.OutputDir = Path.GetDirectoryName(plan.VideoTsDir);
                report.VideoTsDir = plan.VideoTsDir;
                report.IsoPath = req.BuildIso ? plan.IsoPath : null;

                // Stage 3: Render slide BMPs + write EncAVS.avs, EncFrames.txt, EncChFile.txt, MuxManBatch.txt
                stageWatch.Restart();
                if (logger != null) logger.Stage("render_slides", 50, "Rendering 853x480 album slides with baked-in track text...");
                for (int i = 0; i < resolvedTracks.Count; i++)
                {
                    cancelToken.ThrowIfCancelled();
                    SlideRenderer.RenderSlideToBmp(req.CoverImagePath, plan.RenderedTexts[i], plan.SlideFiles[i]);
                }

                WriteLatin1File(Path.Combine(plan.EncodingDir, "EncFrames.txt"), JoinLines(plan.TrackFrames));
                WriteLatin1File(Path.Combine(plan.EncodingDir, "EncChFile.txt"), JoinLines(plan.ChapterFrames));
                WriteLatin1File(Path.Combine(plan.EncodingDir, "EncAVS.avs"), plan.EncAvsContent);
                WriteLatin1File(Path.Combine(plan.EncodingDir, "MuxManBatch.txt"), plan.MuxManBatchContent);

                // Stage HC.ini and Muxing helpers so HCenc/BatchMux run cleanly in isolated workDir
                if (!string.IsNullOrEmpty(tools.HCIni) && File.Exists(tools.HCIni))
                {
                    File.Copy(tools.HCIni, Path.Combine(plan.EncodingDir, "HC.ini"), true);
                }
                else
                {
                    File.WriteAllBytes(Path.Combine(plan.EncodingDir, "HC.ini"), new byte[0]);
                }
                StageMuxingBinaries(tools, plan.MuxingDir);
                report.StepTimingsMs["render_slides"] = stageWatch.ElapsedMilliseconds;

                // Stage 4: HCenc_023 encoding -> EncVid.m2v
                stageWatch.Restart();
                if (logger != null) logger.Stage("encode_video", 65, "Encoding NTSC 16:9 MPEG-2 stream with HCenc...");
                string encLogPath = Path.Combine(plan.EncodingDir, "Encoding.log");
                if (File.Exists(encLogPath)) File.Delete(encLogPath);

                ProcessResult hcRes = ProcessRunner.Run(tools.HCencExe, plan.HCencArgs, plan.EncodingDir, delegate(string line)
                {
                    if (logger != null && !string.IsNullOrWhiteSpace(line)) logger.Log("HCenc> " + line);
                }, cancelToken);
                if (hcRes.Cancelled) throw new OperationCanceledException("Cancelled during HCenc encoding.");

                string encLog = File.Exists(encLogPath) ? File.ReadAllText(encLogPath, ProcessRunner.Latin1) : string.Empty;
                if (encLog.IndexOf("total elapsed time:", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    throw new InvalidOperationException("HCenc_023 failed. Log: " + encLog.Trim());
                }
                report.StepTimingsMs["encode_video"] = stageWatch.ElapsedMilliseconds;

                // Stage 5: BatchMux / MuxMan authoring -> VIDEO_TS
                stageWatch.Restart();
                if (logger != null) logger.Stage("mux_dvd", 80, "Authoring DVD VIDEO_TS with BatchMux + MuxMan...");
                if (Directory.Exists(plan.StagingVideoTsDir))
                {
                    Directory.Delete(plan.StagingVideoTsDir, true);
                }
                Directory.CreateDirectory(plan.StagingVideoTsDir);

                ProcessResult muxRes = ProcessRunner.Run(tools.BatchMuxExe, plan.BatchMuxArgs, plan.MuxingDir, delegate(string line)
                {
                    if (logger != null && !string.IsNullOrWhiteSpace(line)) logger.Log("BatchMux> " + line);
                }, cancelToken);
                if (muxRes.Cancelled) throw new OperationCanceledException("Cancelled during BatchMux authoring.");

                string batchLogPath = Path.Combine(plan.MuxingDir, "BatchMux.log");
                string batchLog = File.Exists(batchLogPath) ? File.ReadAllText(batchLogPath, ProcessRunner.Latin1) : string.Empty;
                if (!Directory.Exists(plan.StagingVideoTsDir) || Directory.GetFiles(plan.StagingVideoTsDir).Length == 0)
                {
                    string errDetail = !string.IsNullOrWhiteSpace(batchLog)
                        ? batchLog.Trim()
                        : ((muxRes.StdOut ?? "") + "\r\n" + (muxRes.StdErr ?? "")).Trim();
                    throw new InvalidOperationException("BatchMux/MuxMan failed to generate VIDEO_TS. Log: " + errDetail);
                }

                // With an ISO build, VIDEO_TS is only an intermediate: leave a staged copy in workDir.
                if (req.BuildIso)
                {
                    report.VideoTsDir = plan.StagingVideoTsDir;
                }
                else if (!string.Equals(Path.GetFullPath(plan.StagingVideoTsDir), Path.GetFullPath(plan.VideoTsDir), StringComparison.OrdinalIgnoreCase))
                {
                    if (Directory.Exists(plan.VideoTsDir))
                    {
                        Directory.Delete(plan.VideoTsDir, true);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(plan.VideoTsDir));
                    CopyDirectory(plan.StagingVideoTsDir, plan.VideoTsDir);
                }
                report.StepTimingsMs["mux_dvd"] = stageWatch.ElapsedMilliseconds;

                // Stage 6: ImgBurn ISO build
                if (req.BuildIso)
                {
                    stageWatch.Restart();
                    if (logger != null) logger.Stage("build_iso", 90, "Creating DVD.iso via ImgBurn...");
                    string mdsPath = Path.ChangeExtension(plan.StagingIsoPath, ".mds");
                    if (File.Exists(mdsPath)) File.Delete(mdsPath);
                    string isoStagingParent = Path.GetDirectoryName(plan.StagingIsoPath);
                    if (!string.IsNullOrEmpty(isoStagingParent)) Directory.CreateDirectory(isoStagingParent);

                    ProcessResult isoRes = ProcessRunner.Run(tools.ImgBurnExe, plan.ImgBurnArgs, Path.GetDirectoryName(tools.ImgBurnExe), delegate(string line)
                    {
                        if (logger != null && !string.IsNullOrWhiteSpace(line)) logger.Log("ImgBurn> " + line);
                    }, cancelToken);
                    if (isoRes.Cancelled) throw new OperationCanceledException("Cancelled during ImgBurn ISO creation.");

                    string imgBurnLogPath = Path.Combine(plan.MuxingDir, "ImgBurn.log");
                    string imgBurnLog = File.Exists(imgBurnLogPath) ? File.ReadAllText(imgBurnLogPath, ProcessRunner.Latin1) : string.Empty;
                    if (imgBurnLog.IndexOf("Operation Successfully Completed!", StringComparison.OrdinalIgnoreCase) < 0 || !File.Exists(plan.StagingIsoPath))
                    {
                        throw new InvalidOperationException("ImgBurn ISO build failed. Log: " + imgBurnLog.Trim());
                    }
                    if (!string.Equals(Path.GetFullPath(plan.StagingIsoPath), Path.GetFullPath(plan.IsoPath), StringComparison.OrdinalIgnoreCase))
                    {
                        string isoParent = Path.GetDirectoryName(plan.IsoPath);
                        if (!string.IsNullOrEmpty(isoParent)) Directory.CreateDirectory(isoParent);
                        File.Copy(plan.StagingIsoPath, plan.IsoPath, true);
                    }
                    if (!req.KeepTemp)
                    {
                        if (RemoveIntermediateVideoTs(plan.StagingVideoTsDir, plan.IsoPath, logger))
                        {
                            report.VideoTsDir = null;
                        }
                        // ImgBurn writes an .mds descriptor beside the ISO; the ISO is complete without it.
                        try { File.Delete(mdsPath); }
                        catch (Exception ex)
                        {
                            if (logger != null) logger.Log("Could not remove " + mdsPath + ": " + ex.Message);
                        }
                    }
                    report.StepTimingsMs["build_iso"] = stageWatch.ElapsedMilliseconds;
                }

                if (logger != null) logger.Stage("done", 100, "Completed successfully.");
                report.Success = true;
                return report;
            }
            catch (Exception ex)
            {
                report.Success = false;
                report.Error = ex.Message;
                return report;
            }
            finally
            {
                if (!req.KeepTemp && createdTempWorkDir && Directory.Exists(workDir))
                {
                    try { Directory.Delete(workDir, true); } catch { }
                }
            }
        }

        /// <summary>
        /// Deletes the VIDEO_TS folder once its ISO exists. A cleanup failure is logged, not fatal: the ISO is already good.
        /// </summary>
        internal static bool RemoveIntermediateVideoTs(string videoTsDir, string isoPath, IPipelineLogger logger)
        {
            string dirPrefix = Path.GetFullPath(videoTsDir).TrimEnd('\\') + "\\";
            if (!File.Exists(isoPath) || Path.GetFullPath(isoPath).StartsWith(dirPrefix, StringComparison.OrdinalIgnoreCase))
            {
                if (logger != null) logger.Log("Keeping VIDEO_TS: ISO is missing or stored inside it (" + videoTsDir + ").");
                return false;
            }
            try
            {
                if (Directory.Exists(videoTsDir)) Directory.Delete(videoTsDir, true);
                return true;
            }
            catch (Exception ex)
            {
                if (logger != null) logger.Log("Could not remove VIDEO_TS (" + videoTsDir + "): " + ex.Message);
                return false;
            }
        }

        private static void StageMuxingBinaries(ToolPaths tools, string muxingDir)
        {
            Directory.CreateDirectory(muxingDir);
            CopyRequired(tools.BatchMuxExe, Path.Combine(muxingDir, "BatchMux.exe"));
            CopyRequired(tools.MuxManExe, Path.Combine(muxingDir, "MuxMan.exe"));
            CopyRequired(tools.MuxManPalette, Path.Combine(muxingDir, "MuxMan.Palette.txt"));
        }

        private static void CopyRequired(string src, string dst)
        {
            if (string.IsNullOrEmpty(src) || !File.Exists(src))
            {
                throw new FileNotFoundException("Required muxing file missing.", src);
            }
            if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(src, dst, true);
            }
        }

        private static void WriteLatin1File(string path, string content)
        {
            using (StreamWriter sw = new StreamWriter(path, false, ProcessRunner.Latin1))
            {
                sw.Write(content ?? string.Empty);
            }
        }

        private static string JoinLines(List<int> items)
        {
            if (items == null || items.Count == 0) return string.Empty;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < items.Count; i++)
            {
                sb.Append(items[i].ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            }
            return sb.ToString();
        }

        private static void CopyDirectory(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            string[] files = Directory.GetFiles(sourceDir);
            for (int i = 0; i < files.Length; i++)
            {
                string name = Path.GetFileName(files[i]);
                File.Copy(files[i], Path.Combine(targetDir, name), true);
            }
            string[] dirs = Directory.GetDirectories(sourceDir);
            for (int i = 0; i < dirs.Length; i++)
            {
                string name = Path.GetFileName(dirs[i]);
                CopyDirectory(dirs[i], Path.Combine(targetDir, name));
            }
        }

        private static string FirstNonEmpty(string a, string b)
        {
            return !string.IsNullOrEmpty(a) ? a : (b ?? string.Empty);
        }
    }
}
