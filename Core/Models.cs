using System;
using System.Collections.Generic;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Resolved paths to the external toolchain executables and libraries required by the pipeline.
    /// </summary>
    public sealed class ToolPaths
    {
        public string AudioMuxerAppDataDir { get; set; }
        public string Eac3toExe { get; set; }
        public string SurcodeExe { get; set; }
        public string SurcodeHomeDir { get; set; }
        public string HCencExe { get; set; }
        public string HCIni { get; set; }
        public string BatchMuxExe { get; set; }
        public string MuxManExe { get; set; }
        public string MuxManDir { get; set; }
        public string MuxManPalette { get; set; }
        public string MediaInfoExe { get; set; }
        public string ImgBurnExe { get; set; }
        public string AviSynthDll { get; set; }
    }

    /// <summary>
    /// Single health check entry emitted by the doctor command.
    /// </summary>
    public sealed class DiagnosticCheck
    {
        public string Name { get; set; }
        public bool Found { get; set; }
        public string Path { get; set; }
        public string Details { get; set; }
    }

    /// <summary>
    /// Audio metadata extracted identically to AudioMuxer's MediaInfo CustomView pass.
    /// </summary>
    public sealed class AudioProbeInfo
    {
        public string FilePath { get; set; }
        public string Duration { get; set; }
        public string SampleRate { get; set; }
        public string BitRateString { get; set; }
        public int BitRateKbps { get; set; }
        public string Channels { get; set; }
        public string Format { get; set; }
        public string BitDepth { get; set; }
        public string FormatProfile { get; set; }
        public string StreamId { get; set; }
        public string ChannelPositions { get; set; }
        public string GeneralFormat { get; set; }
        public string AudioListFormat { get; set; }
        public bool? DtsFrameSizeOk { get; set; }
    }

    /// <summary>
    /// Track entry within an album DVD authoring request.
    /// </summary>
    public sealed class TrackSpec
    {
        public string SourcePath { get; set; }
        public string DtsPath { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string Date { get; set; }
        public string Genre { get; set; }
        public string Comment { get; set; }
        public string Title { get; set; }
        public string TrackNumber { get; set; }
        public string DurationOverride { get; set; }
        public int BitRateKbpsOverride { get; set; }
    }

    /// <summary>
    /// Complete request parameters matching AudioMuxer's DVD NTSC 16:9 baked-in-text ISO workflow.
    /// </summary>
    public sealed class PipelineRequest
    {
        public const string DefaultTemplate = "%artist% %-% %album%\r\n%tracknumber% %-% %title%";

        public PipelineRequest()
        {
            Tracks = new List<TrackSpec>();
            VolumeLabel = "DVD";
            Template = DefaultTemplate;
            DtsBitrateKbps = 1536;
            BuildIso = true;
        }

        public List<TrackSpec> Tracks { get; set; }
        public string CoverImagePath { get; set; }
        public string OutputDir { get; set; }
        public string DtsOutputDir { get; set; }
        public string IsoPath { get; set; }
        public string VolumeLabel { get; set; }
        public string Artist { get; set; }
        public string Album { get; set; }
        public string Date { get; set; }
        public string Genre { get; set; }
        public string Comment { get; set; }
        public string Template { get; set; }
        public int DtsBitrateKbps { get; set; }
        public bool OverwriteDts { get; set; }
        public bool AutoTrackNumbers { get; set; }
        public bool TrackNumberTotal { get; set; }
        public bool ConvertOnly { get; set; }
        public bool BuildIso { get; set; }
        public bool KeepTemp { get; set; }
        public string ToolsDirOverride { get; set; }
        public string WorkDirOverride { get; set; }
        public string PresetId { get; set; }
        public bool Deterministic { get; set; }
    }

    /// <summary>
    /// Single diagnostic item returned by deterministic preflight validation.
    /// </summary>
    public sealed class ValidationIssue
    {
        public string Severity { get; set; }
        public string Code { get; set; }
        public string Field { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// Result of deterministic preflight validation (no external encoders invoked).
    /// </summary>
    public sealed class ValidationResult
    {
        public ValidationResult()
        {
            Errors = new List<ValidationIssue>();
            Warnings = new List<ValidationIssue>();
        }

        public bool Ok
        {
            get { return Errors.Count == 0; }
        }

        public string PresetId { get; set; }
        public bool Deterministic { get; set; }
        public int TrackCount { get; set; }
        public string DeterministicWorkDir { get; set; }
        public List<ValidationIssue> Errors { get; set; }
        public List<ValidationIssue> Warnings { get; set; }
    }

    /// <summary>
    /// Planned intermediate scripts, frame timings, and CLI arguments for verification and dry runs.
    /// </summary>
    public sealed class PipelinePlan
    {
        public PipelinePlan()
        {
            TrackFrames = new List<int>();
            ChapterFrames = new List<int>();
            SlideFiles = new List<string>();
            RenderedTexts = new List<string>();
            DtsFiles = new List<string>();
        }

        public string WorkDir { get; set; }
        public string EncodingDir { get; set; }
        public string MuxingDir { get; set; }
        public string VideoTsDir { get; set; }
        public string StagingVideoTsDir { get; set; }
        public string IsoPath { get; set; }
        public string StagingIsoPath { get; set; }
        public string AudioListFormat { get; set; }
        public int AudioBitRateKbps { get; set; }
        public int MaxVideoBitRateKbps { get; set; }
        public int TotalFrames { get; set; }
        public string TotalDuration { get; set; }
        public List<int> TrackFrames { get; set; }
        public List<int> ChapterFrames { get; set; }
        public List<string> SlideFiles { get; set; }
        public List<string> RenderedTexts { get; set; }
        public List<string> DtsFiles { get; set; }
        public string EncAvsContent { get; set; }
        public string HCencArgs { get; set; }
        public string MuxManBatchContent { get; set; }
        public string BatchMuxArgs { get; set; }
        public string ImgBurnArgs { get; set; }
    }

    /// <summary>
    /// Final execution report returned by CLI / agent automation.
    /// </summary>
    public sealed class PipelineReport
    {
        public PipelineReport()
        {
            AudioFiles = new List<string>();
            DtsFiles = new List<string>();
            StepTimingsMs = new Dictionary<string, long>();
        }

        public bool Success { get; set; }
        public string Error { get; set; }
        public string OutputDir { get; set; }
        public string VideoTsDir { get; set; }
        public string IsoPath { get; set; }
        public string WorkDir { get; set; }
        public List<string> AudioFiles { get; set; }
        public List<string> DtsFiles { get; set; }
        public PipelinePlan Plan { get; set; }
        public Dictionary<string, long> StepTimingsMs { get; set; }
    }

    /// <summary>
    /// Progress notification callback contract shared between UI and CLI.
    /// </summary>
    public interface IPipelineLogger
    {
        void Stage(string stageName, int percent, string message);
        void Log(string message);
    }

    /// <summary>
    /// Simple cancellation token compatible with .NET 4.8 C# 5 patterns.
    /// </summary>
    public sealed class CancelToken
    {
        private volatile bool _cancelled;

        public bool IsCancelled
        {
            get { return _cancelled; }
        }

        public void Cancel()
        {
            _cancelled = true;
        }

        public void ThrowIfCancelled()
        {
            if (_cancelled)
            {
                throw new OperationCanceledException("Operation cancelled.");
            }
        }
    }
}
