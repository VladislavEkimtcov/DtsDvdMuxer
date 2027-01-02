using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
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
            bool normalize = req.Deterministic;

            for (int i = 0; i < total; i++)
            {
                TrackSpec src = req.Tracks[i];
                TrackSpec t = new TrackSpec();
                t.SourcePath = normalize ? TrimOrNull(src.SourcePath) : src.SourcePath;
                t.DtsPath = normalize ? TrimOrNull(src.DtsPath) : src.DtsPath;
                t.Artist = FirstNonEmpty(src.Artist, req.Artist);
                t.Album = FirstNonEmpty(src.Album, req.Album);
                t.Date = FirstNonEmpty(src.Date, req.Date);
                t.Genre = FirstNonEmpty(src.Genre, req.Genre);
                t.Comment = FirstNonEmpty(src.Comment, req.Comment);
                t.DurationOverride = normalize ? TrimOrNull(src.DurationOverride) : src.DurationOverride;
                t.BitRateKbpsOverride = src.BitRateKbpsOverride;

                if (normalize)
                {
                    t.Artist = (t.Artist ?? string.Empty).Trim();
                    t.Album = (t.Album ?? string.Empty).Trim();
                    t.Date = (t.Date ?? string.Empty).Trim();
                    t.Genre = (t.Genre ?? string.Empty).Trim();
                    t.Comment = (t.Comment ?? string.Empty).Trim();
                }

                string defaultTitle = !string.IsNullOrEmpty(t.SourcePath)
                    ? Path.GetFileNameWithoutExtension(t.SourcePath)
                    : (!string.IsNullOrEmpty(t.DtsPath) ? Path.GetFileNameWithoutExtension(t.DtsPath) : "");
                string rawTitle = !string.IsNullOrEmpty(src.Title) ? src.Title : defaultTitle;
                t.Title = normalize ? (rawTitle ?? string.Empty).Trim() : rawTitle;

                if (!string.IsNullOrEmpty(src.TrackNumber))
                {
                    t.TrackNumber = normalize ? src.TrackNumber.Trim() : src.TrackNumber;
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
        /// Computes a stable, reproducible working directory path (&lt;out-dir&gt;\_work_&lt;sha256_prefix_8&gt;)
        /// derived deterministically from normalized request and track inputs.
        /// </summary>
        public static string ComputeDeterministicWorkDir(PipelineRequest req, IList<TrackSpec> resolvedTracks)
        {
            if (req == null) throw new ArgumentNullException("req");

            StringBuilder canonical = new StringBuilder();
            canonical.Append("preset=").Append(NormalizeToken(req.PresetId)).Append('\n');
            canonical.Append("volumeLabel=").Append((req.VolumeLabel ?? string.Empty).Trim()).Append('\n');
            canonical.Append("artist=").Append((req.Artist ?? string.Empty).Trim()).Append('\n');
            canonical.Append("album=").Append((req.Album ?? string.Empty).Trim()).Append('\n');
            canonical.Append("date=").Append((req.Date ?? string.Empty).Trim()).Append('\n');
            canonical.Append("genre=").Append((req.Genre ?? string.Empty).Trim()).Append('\n');
            canonical.Append("comment=").Append((req.Comment ?? string.Empty).Trim()).Append('\n');
            canonical.Append("template=").Append((req.Template ?? PipelineRequest.DefaultTemplate).Replace("\r\n", "\n")).Append('\n');
            canonical.Append("dtsBitrateKbps=").Append(req.DtsBitrateKbps.ToString(CultureInfo.InvariantCulture)).Append('\n');
            canonical.Append("overwriteDts=").Append(req.OverwriteDts ? "1" : "0").Append('\n');
            canonical.Append("autoTrackNumbers=").Append(req.AutoTrackNumbers ? "1" : "0").Append('\n');
            canonical.Append("trackNumberTotal=").Append(req.TrackNumberTotal ? "1" : "0").Append('\n');
            canonical.Append("convertOnly=").Append(req.ConvertOnly ? "1" : "0").Append('\n');
            canonical.Append("buildIso=").Append(req.BuildIso ? "1" : "0").Append('\n');
            canonical.Append("keepTemp=").Append(req.KeepTemp ? "1" : "0").Append('\n');
            canonical.Append("cover=").Append(NormalizePathKey(req.CoverImagePath)).Append('\n');
            canonical.Append("outputDir=").Append(NormalizePathKey(req.OutputDir)).Append('\n');
            canonical.Append("dtsOutputDir=").Append(NormalizePathKey(req.DtsOutputDir)).Append('\n');
            canonical.Append("isoPath=").Append(NormalizePathKey(req.IsoPath)).Append('\n');

            if (resolvedTracks != null)
            {
                for (int i = 0; i < resolvedTracks.Count; i++)
                {
                    TrackSpec t = resolvedTracks[i];
                    canonical.Append("track[").Append(i.ToString(CultureInfo.InvariantCulture)).Append("]=")
                        .Append(NormalizePathKey(t.SourcePath)).Append('|')
                        .Append(NormalizePathKey(t.DtsPath)).Append('|')
                        .Append((t.TrackNumber ?? string.Empty).Trim()).Append('|')
                        .Append((t.Title ?? string.Empty).Trim()).Append('|')
                        .Append((t.Artist ?? string.Empty).Trim()).Append('|')
                        .Append((t.Album ?? string.Empty).Trim()).Append('|')
                        .Append((t.Date ?? string.Empty).Trim()).Append('|')
                        .Append((t.Genre ?? string.Empty).Trim()).Append('|')
                        .Append((t.Comment ?? string.Empty).Trim()).Append('|')
                        .Append((t.DurationOverride ?? string.Empty).Trim()).Append('|')
                        .Append(t.BitRateKbpsOverride.ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                }
            }

            string hash8;
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes(canonical.ToString());
                byte[] digest = sha.ComputeHash(bytes);
                StringBuilder hex = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                {
                    hex.Append(digest[i].ToString("x2", CultureInfo.InvariantCulture));
                }
                hash8 = hex.ToString();
            }

            string baseDir = null;
            if (!string.IsNullOrEmpty(req.OutputDir))
            {
                baseDir = SafeFullPath(req.OutputDir);
            }
            if (string.IsNullOrEmpty(baseDir) && resolvedTracks != null && resolvedTracks.Count > 0)
            {
                string firstPath = !string.IsNullOrEmpty(resolvedTracks[0].DtsPath)
                    ? resolvedTracks[0].DtsPath
                    : resolvedTracks[0].SourcePath;
                if (!string.IsNullOrEmpty(firstPath))
                {
                    string fullFirst = SafeFullPath(firstPath);
                    if (!string.IsNullOrEmpty(fullFirst))
                    {
                        baseDir = Path.GetDirectoryName(fullFirst);
                    }
                }
            }
            if (string.IsNullOrEmpty(baseDir))
            {
                baseDir = Path.GetTempPath();
            }

            return Path.Combine(baseDir, "_work_" + hash8);
        }

        /// <summary>
        /// Performs deterministic preflight validation without invoking any external encoders.
        /// Checks preset validity, input files, format compatibility, template syntax, and output paths.
        /// </summary>
        public static ValidationResult ValidateRequest(PipelineRequest req, string customPresetsFilePath)
        {
            ValidationResult result = new ValidationResult();
            if (req == null)
            {
                AddIssue(result.Errors, "error", "null_request", "request", "Pipeline request is null.");
                return result;
            }

            result.PresetId = req.PresetId ?? string.Empty;
            result.Deterministic = req.Deterministic;

            ConversionPreset activePreset = null;
            if (!string.IsNullOrEmpty(req.PresetId))
            {
                try
                {
                    activePreset = PresetCatalog.FindPreset(req.PresetId, customPresetsFilePath);
                    if (activePreset == null)
                    {
                        AddIssue(result.Errors, "error", "unknown_preset", "presetId",
                            "Unknown preset '" + req.PresetId + "'.");
                    }
                    else if (string.Equals(activePreset.AudioMode, PresetCatalog.AudioModeQuadTo51Dts, StringComparison.OrdinalIgnoreCase))
                    {
                        AddIssue(result.Warnings, "warning", "quad_channel_mapping", "presetId",
                            "Preset '" + activePreset.Id + "' expects 4.0 quad sources with 6-channel mapping (ensure silent C/LFE channels are supplied for SurCode).");
                    }
                }
                catch (Exception ex)
                {
                    AddIssue(result.Errors, "error", "presets_file_error", "presetId", ex.Message);
                }
            }

            List<TrackSpec> resolved = BuildResolvedTracks(req);
            result.TrackCount = resolved.Count;

            if (resolved.Count == 0)
            {
                AddIssue(result.Errors, "error", "no_tracks", "tracks", "At least one audio track is required.");
            }

            bool hasDtsDirect = false;
            bool hasAc3Direct = false;
            bool hasConvertInput = false;

            for (int i = 0; i < resolved.Count; i++)
            {
                TrackSpec t = resolved[i];
                string field = "tracks[" + i.ToString(CultureInfo.InvariantCulture) + "]";
                string path = !string.IsNullOrEmpty(t.DtsPath) ? t.DtsPath : t.SourcePath;

                if (string.IsNullOrEmpty(path))
                {
                    AddIssue(result.Errors, "error", "missing_track_path", field,
                        "Track " + (i + 1) + " has no sourcePath or dtsPath.");
                    continue;
                }

                if (HasInvalidPathChars(path))
                {
                    AddIssue(result.Errors, "error", "invalid_track_path", field,
                        "Track " + (i + 1) + " path contains invalid characters: " + path);
                    continue;
                }

                if (!File.Exists(path))
                {
                    AddIssue(result.Errors, "error", "missing_file", field,
                        "Track " + (i + 1) + " file not found: " + path);
                }

                string ext = Path.GetExtension(path).ToLowerInvariant();
                bool isSupported = ext == ".wav" || ext == ".flac" || ext == ".w64" || ext == ".dts" || ext == ".ac3";
                if (!isSupported)
                {
                    AddIssue(result.Errors, "error", "unsupported_format", field,
                        "Track " + (i + 1) + " has unsupported audio extension '" + ext + "' (" + Path.GetFileName(path) + "). Supported: .wav, .flac, .w64, .dts, .ac3.");
                }
                else
                {
                    if (ext == ".dts") hasDtsDirect = true;
                    else if (ext == ".ac3") hasAc3Direct = true;
                    else hasConvertInput = true;

                    if (activePreset != null)
                    {
                        if (string.Equals(activePreset.AudioMode, PresetCatalog.AudioModeDtsPassthrough, StringComparison.OrdinalIgnoreCase) && ext != ".dts")
                        {
                            AddIssue(result.Errors, "error", "preset_format_mismatch", field,
                                "Preset '" + activePreset.Id + "' requires plain core .dts inputs, but track " + (i + 1) + " is '" + ext + "'.");
                        }
                        else if (string.Equals(activePreset.AudioMode, PresetCatalog.AudioModeAc3Passthrough, StringComparison.OrdinalIgnoreCase) && ext != ".ac3")
                        {
                            AddIssue(result.Errors, "error", "preset_format_mismatch", field,
                                "Preset '" + activePreset.Id + "' requires .ac3 inputs, but track " + (i + 1) + " is '" + ext + "'.");
                        }
                    }
                }

                if (!string.IsNullOrEmpty(t.DurationOverride) && !IsValidClockDuration(t.DurationOverride))
                {
                    AddIssue(result.Errors, "error", "invalid_duration", field + ".durationOverride",
                        "Track " + (i + 1) + " durationOverride '" + t.DurationOverride + "' is not a valid clock duration (expected HH:MM:SS.mmm or MM:SS).");
                }
            }

            if (hasDtsDirect && hasAc3Direct)
            {
                AddIssue(result.Errors, "error", "conflicting_audio_formats", "tracks",
                    "Cannot mix direct .dts and .ac3 tracks in a single DVD title.");
            }
            if (hasConvertInput && hasAc3Direct)
            {
                AddIssue(result.Errors, "error", "conflicting_audio_formats", "tracks",
                    "Cannot mix WAV/FLAC/W64 (converted to DTS) with .ac3 tracks in a single DVD title.");
            }
            if (hasConvertInput && hasDtsDirect)
            {
                AddIssue(result.Warnings, "warning", "mixed_passthrough_and_convert", "tracks",
                    "Mixing converted WAV/FLAC/W64 tracks with direct .dts tracks; ensure sample rate, channels, and bitrate match.");
            }

            bool isAc3Mode = activePreset != null &&
                string.Equals(activePreset.AudioMode, PresetCatalog.AudioModeAc3Passthrough, StringComparison.OrdinalIgnoreCase);
            if (!isAc3Mode)
            {
                if (req.DtsBitrateKbps < 0 || req.DtsBitrateKbps > 1536)
                {
                    AddIssue(result.Errors, "error", "invalid_bitrate", "dtsBitrateKbps",
                        "Invalid DTS bitrate " + req.DtsBitrateKbps + " kbps (expected 768 or 1536 kbps).");
                }
                else if (req.DtsBitrateKbps > 0 && req.DtsBitrateKbps != 768 && req.DtsBitrateKbps != 1536)
                {
                    AddIssue(result.Warnings, "warning", "nonstandard_dts_bitrate", "dtsBitrateKbps",
                        "Non-standard DTS bitrate " + req.DtsBitrateKbps + " kbps; SurCode DVD-DTS typically uses 768 or 1536 kbps.");
                }
            }

            if (!string.IsNullOrEmpty(req.CoverImagePath) &&
                !string.Equals(req.CoverImagePath, "DEFAULT", StringComparison.OrdinalIgnoreCase))
            {
                if (HasInvalidPathChars(req.CoverImagePath))
                {
                    AddIssue(result.Errors, "error", "invalid_cover_path", "coverImagePath",
                        "Cover image path contains invalid characters: " + req.CoverImagePath);
                }
                else if (!File.Exists(req.CoverImagePath))
                {
                    AddIssue(result.Errors, "error", "missing_cover", "coverImagePath",
                        "Cover image file not found: " + req.CoverImagePath);
                }
            }

            ValidateTemplate(req.Template, result);

            if (!string.IsNullOrEmpty(req.DtsOutputDir))
            {
                if (HasInvalidPathChars(req.DtsOutputDir))
                {
                    AddIssue(result.Errors, "error", "invalid_dts_dir", "dtsOutputDir",
                        "DTS output directory contains invalid characters: " + req.DtsOutputDir);
                }
                else if (File.Exists(req.DtsOutputDir))
                {
                    AddIssue(result.Errors, "error", "dts_dir_is_file", "dtsOutputDir",
                        "DTS output directory points to an existing file: " + req.DtsOutputDir);
                }
            }

            if (!req.ConvertOnly)
            {
                if (!string.IsNullOrEmpty(req.OutputDir))
                {
                    if (HasInvalidPathChars(req.OutputDir))
                    {
                        AddIssue(result.Errors, "error", "invalid_output_dir", "outputDir",
                            "Output directory contains invalid characters: " + req.OutputDir);
                    }
                    else if (File.Exists(req.OutputDir))
                    {
                        AddIssue(result.Errors, "error", "output_dir_is_file", "outputDir",
                            "Output directory points to an existing file: " + req.OutputDir);
                    }
                    else if (!Directory.Exists(req.OutputDir))
                    {
                        AddIssue(result.Warnings, "warning", "output_dir_will_be_created", "outputDir",
                            "Output directory does not exist yet and will be created: " + req.OutputDir);
                    }
                }
                else if (resolved.Count > 0)
                {
                    AddIssue(result.Warnings, "warning", "output_dir_defaulted", "outputDir",
                        "outputDir not specified; defaults to the first track's parent directory.");
                }

                if (req.BuildIso && !string.IsNullOrEmpty(req.IsoPath))
                {
                    if (HasInvalidPathChars(req.IsoPath))
                    {
                        AddIssue(result.Errors, "error", "invalid_iso_path", "isoPath",
                            "ISO path contains invalid characters: " + req.IsoPath);
                    }
                    else if (Directory.Exists(req.IsoPath))
                    {
                        AddIssue(result.Errors, "error", "iso_path_is_directory", "isoPath",
                            "ISO path points to an existing directory: " + req.IsoPath);
                    }
                    else if (!req.IsoPath.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))
                    {
                        AddIssue(result.Warnings, "warning", "iso_extension", "isoPath",
                            "Output ISO path does not end with '.iso': " + req.IsoPath);
                    }
                }

                if (req.BuildIso && !string.IsNullOrEmpty(req.VolumeLabel) && req.VolumeLabel.Length > 32)
                {
                    AddIssue(result.Warnings, "warning", "volume_label_too_long", "volumeLabel",
                        "Volume label exceeds 32 characters and may be truncated by ISO9660/UDF tools.");
                }
            }

            if (resolved.Count > 0)
            {
                try
                {
                    result.DeterministicWorkDir = ComputeDeterministicWorkDir(req, resolved);
                }
                catch { }
            }

            return result;
        }

        private static void ValidateTemplate(string template, ValidationResult result)
        {
            if (template == null)
            {
                return;
            }
            if (template.Trim().Length == 0)
            {
                AddIssue(result.Warnings, "warning", "empty_template", "template",
                    "Template is empty; default template will be used.");
                return;
            }

            string normalized = template.Replace("\r\n", "\n").Replace("\n", "\r\n").Replace("%cr%", "\r\n");
            string[] lines = normalized.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                string mainPart = lines[i].Split('|')[0];
                int percentCount = 0;
                for (int c = 0; c < mainPart.Length; c++)
                {
                    if (mainPart[c] == '%') percentCount++;
                }
                if ((percentCount % 2) != 0)
                {
                    AddIssue(result.Errors, "error", "invalid_template", "template",
                        "Template line " + (i + 1) + " has an unbalanced '%' placeholder token: " + mainPart);
                }
            }
        }

        private static bool IsValidClockDuration(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            string[] parts = s.Split(':');
            if (parts.Length < 2 || parts.Length > 3) return false;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                int v;
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out v) || v < 0)
                {
                    return false;
                }
            }
            double sec;
            if (!double.TryParse(parts[parts.Length - 1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out sec) || sec < 0)
            {
                return false;
            }
            return true;
        }

        private static bool HasInvalidPathChars(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            char[] invalid = Path.GetInvalidPathChars();
            for (int i = 0; i < invalid.Length; i++)
            {
                if (path.IndexOf(invalid[i]) >= 0) return true;
            }
            return false;
        }

        private static void AddIssue(List<ValidationIssue> target, string severity, string code, string field, string message)
        {
            ValidationIssue issue = new ValidationIssue();
            issue.Severity = severity;
            issue.Code = code;
            issue.Field = field;
            issue.Message = message;
            target.Add(issue);
        }

        private static string NormalizeToken(string value)
        {
            return (value ?? string.Empty).Trim().ToLowerInvariant();
        }

        private static string NormalizePathKey(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string trimmed = path.Trim();
            if (string.Equals(trimmed, "DEFAULT", StringComparison.OrdinalIgnoreCase)) return "default";
            string resolved = SafeFullPath(trimmed);
            if (!string.IsNullOrEmpty(resolved)) trimmed = resolved;
            return trimmed.Replace('\\', '/').ToLowerInvariant();
        }

        private static string SafeFullPath(string path)
        {
            if (string.IsNullOrEmpty(path) || HasInvalidPathChars(path)) return null;
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return null;
            }
        }

        private static string TrimOrNull(string value)
        {
            return value == null ? null : value.Trim();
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
            List<TrackSpec> preResolved = BuildResolvedTracks(req);
            string workDir;
            if (!string.IsNullOrEmpty(req.WorkDirOverride))
            {
                workDir = Path.GetFullPath(req.WorkDirOverride);
            }
            else if (req.Deterministic)
            {
                workDir = ComputeDeterministicWorkDir(req, preResolved);
                createdTempWorkDir = true;
            }
            else
            {
                workDir = Path.Combine(Path.GetTempPath(), "DDM_" + Guid.NewGuid().ToString("N").Substring(0, 6));
                createdTempWorkDir = true;
            }
            report.WorkDir = workDir;

            try
            {
                List<TrackSpec> resolvedTracks = preResolved;
                if (resolvedTracks.Count == 0)
                {
                    throw new InvalidOperationException("No input audio tracks provided.");
                }
                if (logger != null && (req.Deterministic || !string.IsNullOrEmpty(req.PresetId)))
                {
                    logger.Log("Mode: deterministic=" + (req.Deterministic ? "true" : "false") +
                        ", preset=" + (string.IsNullOrEmpty(req.PresetId) ? "(none)" : req.PresetId) +
                        ", workDir=" + workDir);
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
