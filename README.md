# DtsDvdMuxer

Minimal, standalone `.NET Framework 4.8` Windows utility (single GUI + headless CLI executable) replicating AudioMuxer's exact multichannel **WAV -> 1536 kbps SurCode DTS** and **DTS / AC3 -> NTSC 16:9 DVD VIDEO_TS + ImgBurn ISO** authoring pipeline, built to target Windows 10/11 IoT Enterprise / LTSC with zero NuGet packages and zero `.NET SDK` required to compile.

## What It Replaces

Instead of clicking through AudioMuxer across multiple modal screens for every album:
1. `Tools > Audio Conversion`: multichannel WAVs -> 1536 kbps `.dts` via `eac3to` + `SurCode DVD-DTS` + post-SurCode `eac3to` normalization pass.
2. Main window: add high-res cover image + converted `.dts` (or existing plain core `.dts` without HD addons / `.ac3`), set Artist and per-track Titles/Track numbers.
3. Configure `DVD`, `NTSC (720x480) - 16:9`, uncheck `Blank Video` (baked-in text), check `Encode Images to Video`, check `Create ISO`.

**`DtsDvdMuxer.exe`** performs the entire path in one single-screen UI (with live `853x480` slide preview) OR via headless agent/CLI commands.

## AudioMuxer Output Parity Details

Engineered directly against `AudioMuxer.exe` behavior so generated elementary streams, DVD structures, and ISOs match AudioMuxer output:

- **Audio Conversion (`WAV` / `FLAC` / `W64` -> `1536 kbps DTS`)**:
  - `eac3to "<input>" "<base>.wavs" -down6 -resampleto48000 -down24` (splits 6 mono 24-bit 48 kHz WAVs using default SSRC).
  - Backs up `HKCU\Software\Minnetonka Audio Software\SurCode DVD-DTS\OPTIONS`, configures `WAVEFILE1..6` (`L, R, SL/BL, SR/BR, C, LFE`), `DTS BITRATE INDEX=1` (`1536 kbps`), `SAMPLING RATE=0`, `BITLENGTH=16`, `LFE CHANNEL ON=1`, `LFE FILTER=1`, automates `"DTS Encoder"` -> `"Encode"`, and always restores registry values on completion or error.
  - Runs AudioMuxer's post-SurCode normalization pass: `eac3to "<out.dts>" "<out.dts>.dts" -progressnumbers`.
- **Direct Passthrough Inputs**:
  - Accepts plain core `.dts` (validates against HD/MA/HRA/Express/DTS:X addons) and `.ac3` (`48000 Hz`, `<= 448 kbps`) directly without SurCode conversion.
- **Image & Baked-In Text Rendering (`853x480` -> `720x480`)**:
  - Aspect resize onto `#000000` canvas (`Format32bppArgb`, `HighQualityBicubic`, `HighQuality`, `ClearTypeGridFit`) with exact widescreen crop/center math.
  - Template `%artist% %-% %album%\r\n%tracknumber% %-% %title%` resolved with `ResolveRemainingTags` (`%-%` omitted cleanly unless text appears on both sides).
  - `Arial 36pt Bold` white (`#FFFFFF`) fill with `#808080` shadow (`+2, +2`), `5%` safe area, auto-shrinking font size when lines exceed bounds, bottom-up alignment matching `CreateBMPImages`.
- **Frame Timing, Video Encoding, Muxing & ISO**:
  - Ceiling frame rounding (`Round`) at `29.97002997003` fps cumulative across tracks; chapter frames written as `cumulativeFrames - 1`.
  - AviSynth `EncAVS.avs` (`Spline64Resize(Newvid,720,480)`, `Loop`, `ConvertToYV12().AssumeFPS("ntsc_video")`).
  - `HCenc_023.exe` (`-aspectratio 16:9 -maxbitrate min(4000, 8000 - kbps) -cq_maxbitrate 5 -dc_prec 9 -profile fast -noscene -closedgops -progressive -matrix mpeg -wait 0`).
  - `BatchMux.exe` + `MuxMan.exe` (`-vidmode PS_LB`, `-palette MuxMan.Palette.txt`, `-a1lang en -a1ext 1`, automatic temp VTS staging if output path exceeds BatchMux's ~120-char path limit).
  - `ImgBurn.exe` (`/VOLUMELABEL "DVD" /FILESYSTEM "ISO9660 + UDF" /UDFREVISION "1.02"`).
  - `VIDEO_TS` is an intermediate: once the ISO is built successfully it is deleted along with ImgBurn's `.mds` sidecar, leaving only the `.iso`. Use `--keep-temp` to retain both, or `--no-iso` to author `VIDEO_TS` only.

## Runtime Prerequisites

`DtsDvdMuxer` reuses the installed toolchain cleanly without modifying AudioMuxer configuration files:

- AudioMuxer companion tools (`%APPDATA%\AudioMuxer` or `--tools-dir` / `DTSDVDMUXER_TOOLS_DIR`):
  - `Eac3to\eac3to.exe` (required when converting WAVs)
  - `MediaInfo\MediaInfo.exe`
  - `Encoding\HCenc_023.exe` (+ `HC.ini`)
  - `Muxing\BatchMux.exe`, `MuxMan.exe`, `MuxMan.Palette.txt`
- **SurCode DVD-DTS** (`surcodedvd.exe`, discovered from registry) — only required when converting multichannel WAV/FLAC/W64 inputs; not required for direct core `.dts` or `.ac3` inputs.
- **AviSynth 32-bit** (`SysWOW64\avisynth.dll`).
- **ImgBurn** (`ImgBurn.exe`, required unless `--no-iso` / unchecked ISO).

Run `DtsDvdMuxer.exe doctor` (or click **Check Tools** in the UI) to verify all paths.

## Build From Source (No .NET SDK / No NuGet)

Compiles cleanly with the in-box Windows `.NET Framework 4.8` MSBuild (`ToolsVersion="4.0"`, C# 5):

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe" DtsDvdMuxer.csproj /p:Configuration=Release /v:minimal
```

Output binary: `bin\Release\DtsDvdMuxer.exe`.

Run unit tests:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /out:UnitTests.exe /reference:System.dll,System.Core.dll,System.Drawing.dll tests\UnitTests.cs Core\*.cs
.\UnitTests.exe
```

## GUI & CLI Usage

### Desktop UI
Launch `DtsDvdMuxer.exe` directly:
- Drag cover art onto the left preview box and multichannel `.wav` / `.dts` / `.ac3` files onto the track table.
- Fill `Artist` (and optional `Album`) and edit `Track Title` / `Track #` inline while inspecting the live `853x480` slide preview.
- Click **Build DTS + DVD + ISO** (or export/load reusable agent `job.json` files directly from the UI).

### Agent / CLI Examples

```cmd
DtsDvdMuxer.exe doctor --json
DtsDvdMuxer.exe schema
DtsDvdMuxer.exe probe --input track01.dts --json
DtsDvdMuxer.exe plan --config examples\job.example.json --json
DtsDvdMuxer.exe run --config examples\job.example.json --json
```

See [AGENTS.md](AGENTS.md) for programmatic automation details, NDJSON streaming events, and shell notes.
