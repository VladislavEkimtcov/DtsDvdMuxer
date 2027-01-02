using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DtsDvdMuxer.Core
{
    /// <summary>
    /// Strongly typed conversion preset defining reproducible workflow defaults
    /// for SurCode DTS encoding, direct passthrough, DVD authoring, and slide formatting.
    /// </summary>
    public sealed class ConversionPreset
    {
        public ConversionPreset()
        {
            VolumeLabel = "DVD";
            Template = PipelineRequest.DefaultTemplate;
        }

        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string AudioMode { get; set; }
        public int DtsBitrateKbps { get; set; }
        public int SampleRateHz { get; set; }
        public int Channels { get; set; }
        public bool ConvertOnly { get; set; }
        public bool BuildIso { get; set; }
        public bool KeepTemp { get; set; }
        public bool AutoTrackNumbers { get; set; }
        public bool TrackNumberTotal { get; set; }
        public string VolumeLabel { get; set; }
        public string Template { get; set; }
        public bool DefaultOverwriteDts { get; set; }
        public string Notes { get; set; }
    }

    /// <summary>
    /// Built-in conversion preset catalog, custom JSON loader, and safe override applicator.
    /// </summary>
    public static class PresetCatalog
    {
        public const string AudioModeSurcodeDts = "surcode-dts";
        public const string AudioModeDtsPassthrough = "dts-passthrough";
        public const string AudioModeAc3Passthrough = "ac3-passthrough";
        public const string AudioModeQuadTo51Dts = "quad-to-51-dts";

        public static List<ConversionPreset> GetBuiltInPresets()
        {
            List<ConversionPreset> list = new List<ConversionPreset>();

            list.Add(new ConversionPreset
            {
                Id = "dts-1536-iso",
                DisplayName = "DTS 1536 kbps -> DVD ISO",
                Description = "Full SurCode 1536 kbps 48 kHz 5.1 DTS -> NTSC 16:9 DVD ISO (default AudioMuxer-parity workflow).",
                AudioMode = AudioModeSurcodeDts,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = false,
                BuildIso = true,
                KeepTemp = false,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = true,
                Notes = "Default AudioMuxer-parity workflow. Converts WAV/FLAC/W64 via eac3to + SurCode DVD-DTS; plain core .dts/.ac3 inputs bypass conversion."
            });

            list.Add(new ConversionPreset
            {
                Id = "dts-core-passthrough-iso",
                DisplayName = "Core DTS Passthrough -> DVD ISO",
                Description = "Direct plain core .dts passthrough -> NTSC 16:9 DVD ISO (no SurCode required).",
                AudioMode = AudioModeDtsPassthrough,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = false,
                BuildIso = true,
                KeepTemp = false,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = false,
                Notes = "Accepts plain core .dts (48 kHz, no DTS-HD MA/HRA/Express/DTS:X addons). Bypasses SurCode DVD-DTS completely."
            });

            list.Add(new ConversionPreset
            {
                Id = "ac3-448-iso",
                DisplayName = "AC3 Passthrough (<=448 kbps) -> DVD ISO",
                Description = "Direct .ac3 (48 kHz, <= 448 kbps) passthrough -> NTSC 16:9 DVD ISO.",
                AudioMode = AudioModeAc3Passthrough,
                DtsBitrateKbps = 0,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = false,
                BuildIso = true,
                KeepTemp = false,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = false,
                Notes = "Accepts DVD-compliant .ac3 (48 kHz, <= 448 kbps). Bypasses SurCode DVD-DTS. Do not mix with .dts in one title."
            });

            list.Add(new ConversionPreset
            {
                Id = "quad-to-51-dts-iso",
                DisplayName = "4.0 Quad -> 5.1 DTS 1536 -> DVD ISO",
                Description = "4.0 Quad WAV/FLAC -> 5.1 1536 kbps DTS -> NTSC 16:9 DVD ISO.",
                AudioMode = AudioModeQuadTo51Dts,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 4,
                ConvertOnly = false,
                BuildIso = true,
                KeepTemp = false,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = true,
                Notes = "Channel mapping note: SurCode DVD-DTS encodes 6 mono channels (L, R, SL/BL, SR/BR, C, LFE). Ensure 4.0 quad inputs include silent C/LFE channels before encoding; eac3to -down6 alone may fail if C/LFE channels are absent."
            });

            list.Add(new ConversionPreset
            {
                Id = "dts-1536-only",
                DisplayName = "Convert WAV/FLAC -> DTS 1536 Only",
                Description = "Batch convert WAV/FLAC/W64 -> 1536 kbps .dts only (no DVD authoring).",
                AudioMode = AudioModeSurcodeDts,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = true,
                BuildIso = false,
                KeepTemp = false,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = true,
                Notes = "Runs eac3to + SurCode + post-normalization only. Does not run MediaInfo, AviSynth, HCenc, BatchMux, MuxMan, or ImgBurn."
            });

            list.Add(new ConversionPreset
            {
                Id = "video-ts-only",
                DisplayName = "Author VIDEO_TS Only (No ISO)",
                Description = "Author VIDEO_TS only (no ISO, keeps VIDEO_TS folder).",
                AudioMode = AudioModeSurcodeDts,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = false,
                BuildIso = false,
                KeepTemp = true,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = true,
                Notes = "Skips ImgBurn ISO creation and retains the authored VIDEO_TS folder in outputDir."
            });

            list.Add(new ConversionPreset
            {
                Id = "archive-iso-keep-temp",
                DisplayName = "Archive ISO (Keep Temp & VIDEO_TS)",
                Description = "Build ISO and retain VIDEO_TS + staging intermediates for inspection/QA.",
                AudioMode = AudioModeSurcodeDts,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = false,
                BuildIso = true,
                KeepTemp = true,
                AutoTrackNumbers = false,
                TrackNumberTotal = false,
                VolumeLabel = "DVD",
                Template = PipelineRequest.DefaultTemplate,
                DefaultOverwriteDts = true,
                Notes = "Preserves VIDEO_TS, ImgBurn .mds sidecar, EncAVS.avs, Encoding.log, BatchMux.log, and rendered slide BMPs."
            });

            list.Add(new ConversionPreset
            {
                Id = "car-demo-compilation",
                DisplayName = "Car Demo Compilation -> DVD ISO",
                Description = "Multi-artist compilation with artist/title slide template, auto track numbers with total count, and ISO build.",
                AudioMode = AudioModeSurcodeDts,
                DtsBitrateKbps = 1536,
                SampleRateHz = 48000,
                Channels = 6,
                ConvertOnly = false,
                BuildIso = true,
                KeepTemp = false,
                AutoTrackNumbers = true,
                TrackNumberTotal = true,
                VolumeLabel = "CAR_DEMO",
                Template = "%album%\r\n%tracknumber% %-% %artist% %-% %title%",
                DefaultOverwriteDts = true,
                Notes = "Formats slides as album on line 1 and '01/12 - Artist - Title' on line 2. Provide per-track artist fields for multi-artist compilations."
            });

            return list;
        }

        public static List<ConversionPreset> LoadAllPresets(string customPresetsFilePath)
        {
            List<ConversionPreset> presets = GetBuiltInPresets();
            if (string.IsNullOrEmpty(customPresetsFilePath))
            {
                return presets;
            }

            List<ConversionPreset> custom = LoadCustomPresetsFromFile(customPresetsFilePath);
            for (int i = 0; i < custom.Count; i++)
            {
                ConversionPreset item = custom[i];
                int existingIdx = -1;
                for (int j = 0; j < presets.Count; j++)
                {
                    if (string.Equals(presets[j].Id, item.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        existingIdx = j;
                        break;
                    }
                }
                if (existingIdx >= 0)
                {
                    presets[existingIdx] = item;
                }
                else
                {
                    presets.Add(item);
                }
            }
            return presets;
        }

        public static List<ConversionPreset> LoadCustomPresetsFromFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("Presets file path cannot be empty.");
            }
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Custom presets file not found.", path);
            }
            string raw = File.ReadAllText(path, Encoding.UTF8);
            return ParseCustomPresetsJson(raw);
        }

        public static List<ConversionPreset> ParseCustomPresetsJson(string rawJson)
        {
            object parsed = JsonUtil.Parse(rawJson);
            List<ConversionPreset> result = new List<ConversionPreset>();

            List<object> array = parsed as List<object>;
            if (array != null)
            {
                for (int i = 0; i < array.Count; i++)
                {
                    Dictionary<string, object> dict = array[i] as Dictionary<string, object>;
                    if (dict == null)
                    {
                        throw new FormatException("Preset entry at index " + i + " must be a JSON object.");
                    }
                    result.Add(PresetFromDictionary(dict));
                }
                return result;
            }

            Dictionary<string, object> root = parsed as Dictionary<string, object>;
            if (root != null)
            {
                object presetsVal;
                if (root.TryGetValue("presets", out presetsVal))
                {
                    List<object> nested = presetsVal as List<object>;
                    if (nested == null)
                    {
                        throw new FormatException("Expected 'presets' property to be a JSON array.");
                    }
                    for (int i = 0; i < nested.Count; i++)
                    {
                        Dictionary<string, object> dict = nested[i] as Dictionary<string, object>;
                        if (dict == null)
                        {
                            throw new FormatException("Preset entry at index " + i + " must be a JSON object.");
                        }
                        result.Add(PresetFromDictionary(dict));
                    }
                    return result;
                }

                result.Add(PresetFromDictionary(root));
                return result;
            }

            throw new FormatException("Custom presets JSON must be an array of presets or an object.");
        }

        public static ConversionPreset FindPreset(string presetId, string customPresetsFilePath)
        {
            if (string.IsNullOrEmpty(presetId))
            {
                return null;
            }
            string trimmed = presetId.Trim();
            List<ConversionPreset> all = LoadAllPresets(customPresetsFilePath);
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
            return null;
        }

        public static ConversionPreset RequirePreset(string presetId, string customPresetsFilePath)
        {
            ConversionPreset found = FindPreset(presetId, customPresetsFilePath);
            if (found != null)
            {
                return found;
            }
            List<ConversionPreset> all = LoadAllPresets(customPresetsFilePath);
            string[] ids = new string[all.Count];
            for (int i = 0; i < all.Count; i++) ids[i] = all[i].Id;
            throw new ArgumentException(
                "Unknown preset '" + presetId + "'. Available presets: " + string.Join(", ", ids));
        }

        /// <summary>
        /// Applies preset values onto req. When overwriteExplicitValues is false,
        /// non-default values already supplied on req are preserved.
        /// </summary>
        public static void ApplyPreset(PipelineRequest req, ConversionPreset preset, bool overwriteExplicitValues)
        {
            if (req == null) throw new ArgumentNullException("req");
            if (preset == null) throw new ArgumentNullException("preset");

            req.PresetId = preset.Id;

            if (overwriteExplicitValues)
            {
                if (preset.DtsBitrateKbps > 0)
                {
                    req.DtsBitrateKbps = preset.DtsBitrateKbps;
                }
                req.ConvertOnly = preset.ConvertOnly;
                req.BuildIso = preset.BuildIso;
                req.KeepTemp = preset.KeepTemp;
                req.AutoTrackNumbers = preset.AutoTrackNumbers;
                req.TrackNumberTotal = preset.TrackNumberTotal;
                req.OverwriteDts = preset.DefaultOverwriteDts;
                if (!string.IsNullOrEmpty(preset.VolumeLabel))
                {
                    req.VolumeLabel = preset.VolumeLabel;
                }
                if (!string.IsNullOrEmpty(preset.Template))
                {
                    req.Template = preset.Template;
                }
                return;
            }

            if (preset.DtsBitrateKbps > 0 && req.DtsBitrateKbps == 1536)
            {
                req.DtsBitrateKbps = preset.DtsBitrateKbps;
            }
            if (!req.ConvertOnly)
            {
                req.ConvertOnly = preset.ConvertOnly;
            }
            if (req.BuildIso)
            {
                req.BuildIso = preset.BuildIso;
            }
            if (!req.KeepTemp)
            {
                req.KeepTemp = preset.KeepTemp;
            }
            if (!req.AutoTrackNumbers)
            {
                req.AutoTrackNumbers = preset.AutoTrackNumbers;
            }
            if (!req.TrackNumberTotal)
            {
                req.TrackNumberTotal = preset.TrackNumberTotal;
            }
            if (!req.OverwriteDts)
            {
                req.OverwriteDts = preset.DefaultOverwriteDts;
            }
            if (!string.IsNullOrEmpty(preset.VolumeLabel) &&
                (string.IsNullOrEmpty(req.VolumeLabel) || string.Equals(req.VolumeLabel, "DVD", StringComparison.Ordinal)))
            {
                req.VolumeLabel = preset.VolumeLabel;
            }
            if (!string.IsNullOrEmpty(preset.Template) &&
                (string.IsNullOrEmpty(req.Template) || string.Equals(req.Template, PipelineRequest.DefaultTemplate, StringComparison.Ordinal)))
            {
                req.Template = preset.Template;
            }
        }

        /// <summary>
        /// Applies preset values onto req while skipping any field name listed in explicitFields
        /// (case-insensitive camelCase names matching PipelineRequest JSON properties).
        /// </summary>
        public static void ApplyPresetWithOverrides(PipelineRequest req, ConversionPreset preset, ICollection<string> explicitFields)
        {
            if (req == null) throw new ArgumentNullException("req");
            if (preset == null) throw new ArgumentNullException("preset");

            HashSet<string> skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (explicitFields != null)
            {
                foreach (string name in explicitFields)
                {
                    if (!string.IsNullOrEmpty(name)) skip.Add(name);
                }
            }

            req.PresetId = preset.Id;

            if (!skip.Contains("dtsBitrateKbps") && preset.DtsBitrateKbps > 0)
            {
                req.DtsBitrateKbps = preset.DtsBitrateKbps;
            }
            if (!skip.Contains("convertOnly"))
            {
                req.ConvertOnly = preset.ConvertOnly;
            }
            if (!skip.Contains("buildIso"))
            {
                req.BuildIso = preset.BuildIso;
            }
            if (!skip.Contains("keepTemp"))
            {
                req.KeepTemp = preset.KeepTemp;
            }
            if (!skip.Contains("autoTrackNumbers"))
            {
                req.AutoTrackNumbers = preset.AutoTrackNumbers;
            }
            if (!skip.Contains("trackNumberTotal"))
            {
                req.TrackNumberTotal = preset.TrackNumberTotal;
            }
            if (!skip.Contains("overwriteDts"))
            {
                req.OverwriteDts = preset.DefaultOverwriteDts;
            }
            if (!skip.Contains("volumeLabel") && !string.IsNullOrEmpty(preset.VolumeLabel))
            {
                req.VolumeLabel = preset.VolumeLabel;
            }
            if (!skip.Contains("template") && !string.IsNullOrEmpty(preset.Template))
            {
                req.Template = preset.Template;
            }
        }

        private static ConversionPreset PresetFromDictionary(Dictionary<string, object> dict)
        {
            string id = JsonUtil.GetString(dict, "id", null);
            if (string.IsNullOrEmpty(id) || id.Trim().Length == 0)
            {
                throw new FormatException("Custom preset is missing required non-empty 'id'.");
            }

            ConversionPreset p = new ConversionPreset();
            p.Id = id.Trim();
            p.DisplayName = JsonUtil.GetString(dict, "displayName", p.Id);
            p.Description = JsonUtil.GetString(dict, "description", string.Empty);
            p.AudioMode = JsonUtil.GetString(dict, "audioMode", AudioModeSurcodeDts);
            p.DtsBitrateKbps = JsonUtil.GetInt(dict, "dtsBitrateKbps", string.Equals(p.AudioMode, AudioModeAc3Passthrough, StringComparison.OrdinalIgnoreCase) ? 0 : 1536);
            p.SampleRateHz = JsonUtil.GetInt(dict, "sampleRateHz", 48000);
            p.Channels = JsonUtil.GetInt(dict, "channels", 6);
            p.ConvertOnly = JsonUtil.GetBool(dict, "convertOnly", false);
            p.BuildIso = JsonUtil.GetBool(dict, "buildIso", !p.ConvertOnly);
            p.KeepTemp = JsonUtil.GetBool(dict, "keepTemp", false);
            p.AutoTrackNumbers = JsonUtil.GetBool(dict, "autoTrackNumbers", false);
            p.TrackNumberTotal = JsonUtil.GetBool(dict, "trackNumberTotal", false);
            p.VolumeLabel = JsonUtil.GetString(dict, "volumeLabel", "DVD");
            p.Template = JsonUtil.GetString(dict, "template", PipelineRequest.DefaultTemplate);
            p.DefaultOverwriteDts = JsonUtil.GetBool(dict, "defaultOverwriteDts", string.Equals(p.AudioMode, AudioModeSurcodeDts, StringComparison.OrdinalIgnoreCase) || string.Equals(p.AudioMode, AudioModeQuadTo51Dts, StringComparison.OrdinalIgnoreCase));
            p.Notes = JsonUtil.GetString(dict, "notes", string.Empty);
            return p;
        }
    }
}
