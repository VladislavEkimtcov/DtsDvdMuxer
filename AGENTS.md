# Agent Guide — DtsDvdMuxer

`DtsDvdMuxer.exe` provides deterministic, scriptable automation for the full AudioMuxer-equivalent DVD-Audio (`DVD.iso` / `VIDEO_TS`) pipeline with JSON I/O, NDJSON progress streaming, and non-zero exit codes on failure.

## Recommended Agent Sequence

1. **Check host tools**:
   ```cmd
   DtsDvdMuxer.exe doctor --json
   ```
   Verify `ok == true` (or check that `surcodedvd.exe` is only needed if converting `.wav`/`.flac`/`.w64`; plain `.dts` without HD addons and `.ac3` bypass SurCode).

2. **Inspect incoming tracks (optional)**:
   ```cmd
   DtsDvdMuxer.exe probe --input track01.dts --input track02.dts --json
   ```

3. **Dry-run plan (computes frame counts, chapter points, AVS, HCenc/BatchMux/ImgBurn args without invoking encoders)**:
   ```cmd
   DtsDvdMuxer.exe plan --config job.json --json
   ```

4. **Execute headless**:
   ```cmd
   DtsDvdMuxer.exe run --config job.json --ndjson
   ```
   Or purely via flags:
   ```cmd
   DtsDvdMuxer.exe run ^
     --input 01.wav --title "First Movement" ^
     --input 02.wav --title "Second Movement" ^
     --cover cover.png --artist "Weather Report" ^
     --out-dir .\dvd_out --json
   ```

## Notes for Automated Callers

- Because `DtsDvdMuxer.exe` uses `/target:winexe` so Explorer double-clicks have no console flash:
  - Python `subprocess.run(..., capture_output=True)`, Node `spawn`/`execFile`, and CMD redirection capture `stdout` and block until exit normally.
  - In PowerShell (`pwsh` / `powershell`), pipe or capture output (`& .\DtsDvdMuxer.exe run ... --json | Out-String`) or use `Start-Process -Wait`, otherwise PowerShell does not wait on GUI-subsystem EXEs.
- SurCode UI automation briefly launches `surcodedvd.exe` on the active desktop session, clicks `Encode`, monitors progress until completion, terminates it, and restores all `HKCU\Software\Minnetonka Audio Software\SurCode DVD-DTS\OPTIONS` registry values in `finally`. Avoid running two SurCode jobs concurrently.
- Plain core `.dts` (without HD/MA/HRA/Express/DTS:X addons) and valid DVD `.ac3` (`<= 448 kbps`, `48000 Hz`) are accepted as direct passthrough streams without SurCode conversion. All tracks in one title must share the same audio format family (`DTS` or `AC3`), channel count, and sample rate.

- After a successful ISO build the intermediate `VIDEO_TS` folder and ImgBurn `.mds` sidecar are deleted and the report's `VideoTsDir` is `null`; use `IsoPath`. Pass `--no-iso` or `--keep-temp` to retain `VIDEO_TS`.

## Development & Release Policy

- **Push Major Additions Proactively**: Agents are encouraged to commit and push every major addition (feature, behavior change, UI rework, significant fix) to `origin/main` as soon as it is verified, without waiting to be asked. Prefer several focused commits over one large one, and finish by checking `git status` so no completed work is left uncommitted or unpushed. If the working tree holds changes you did not make, do not mix them into your commit: point them out to the user.
- **Instant Push & Release**: Do not leave completed features or fixes sitting locally. After any large chunk of work is finished and verified:
  1. Build `Release` cleanly via `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe DtsDvdMuxer.csproj /p:Configuration=Release /v:minimal`.
  2. Compile and run `tests\UnitTests.cs` (`csc.exe` + `UnitTests.exe`) and confirm all tests pass.
  3. Commit and immediately push to `origin/main`.
  4. Immediately publish a new GitHub Release tag (e.g., `gh release create vX.Y.Z bin\Release\DtsDvdMuxer.exe ...`) with changelog notes and the freshly compiled single-file binary attached.
