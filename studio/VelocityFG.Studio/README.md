# VelocityFG 3.0.0 — Studio Edition

A clean-start Windows companion application for the LARP runtime in this repository.

This is a foundation preview, not a finished 3.0.0 release. It introduces a separate WPF application rather than reusing the previous Darner-focused VelocityFG code.

## Current foundation

- Dark WPF dashboard with Overview, Graphics, Frame Generation, Performance, Profiles, Diagnostics, and Settings pages.
- Selects and validates a FULL LARP runtime folder (series-s.cmd, series-x.cmd, and bin/larp.exe).
- Reads the LARP game-dir.txt marker without copying or modifying game files.
- Launches the selected LARP script with documented environment variables:
  - LARP_FG_BACKEND=ngx|streamline
  - LARP_FG_HUDLESS=0|1
  - LARP_FG_PACE_MADE=0|1
  - LARP_STREAMLINE_DIR=<path> when Streamline is selected.
- Captures launcher stdout/stderr, requests a stop for the launched process tree, reads the documented LARP logs, and invokes larp.exe zip-logs.
- Stores only Studio preferences in %LOCALAPPDATA%/VelocityFG/settings.json.
- Does not replace LARP binaries, edit saves, delete shader caches, inject into the game, download proprietary graphics DLLs, or include game data.

## Build

Requires the .NET 10 SDK and Windows Desktop build components.

    dotnet restore studio/VelocityFG.Studio/VelocityFG.Studio.csproj
    dotnet build studio/VelocityFG.Studio/VelocityFG.Studio.csproj -c Release

For a self-contained Windows x64 publish:

    dotnet publish studio/VelocityFG.Studio/VelocityFG.Studio.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true

The repository workflow also builds the project on windows-latest.

## Important compatibility warning

LARP's own troubleshooting documentation says GTX 10-series and GTX 16-series GPUs do not meet the runtime's DXR / mesh-shader requirements. A GTX 1650 is in the GTX 16-series. Studio detects this family by adapter name and displays a warning; it cannot add missing hardware capabilities. Unknown GPU families remain unverified, not automatically supported.

## Control boundaries

The LARP in-game F10 menu remains the source of truth for the actual upscaler and frame-generation mode. Studio only selects the documented frame-generation backend and pacing environment options. The LARP runtime performs its own optional Streamline signature and component checks.

No FPS, latency, or GPU utilisation figures are fabricated. PresentMon-backed telemetry is a future milestone.

## Baseline

The clean branch was created from LARP main at commit:

    c048b3a54c9539a79e781dd6c46a09a08603256f

See the architecture and roadmap in docs/velocityfg-studio-3.0-architecture.md.

## License

This project lives in the repository's GPL-3.0-or-later workspace. See the repository LICENSE. LARP and its upstream contributors retain their existing attribution.
