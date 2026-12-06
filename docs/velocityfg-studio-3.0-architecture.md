# VelocityFG 3.0.0 — Studio Edition architecture

## Purpose

VelocityFG Studio is a separate Windows companion application for the LARP runtime. It is not a forked copy of the old Darner-focused VelocityFG 2.4 code and it is not a replacement rendering engine.

The product boundary is deliberate:

- LARP owns the game compatibility layer, D3D12 device, upscaler hooks, frame-generation implementation, game input, and in-game F10/F9 interfaces.
- Studio owns runtime discovery, compatibility warnings, launch profiles, documented environment configuration, process lifecycle, log inspection, and later performance analysis.
- Proprietary game files and third-party graphics SDK/runtime DLLs remain user-supplied and are never committed or redistributed here.

## Source baseline

The foundation branch starts from LARP main at:

    c048b3a54c9539a79e781dd6c46a09a08603256f

The inspected source is a Rust 2024 workspace. The Studio application is intentionally placed under studio/VelocityFG.Studio/ rather than inside apps/*, so the C# desktop companion does not change the LARP Cargo workspace or the larp.exe build graph.

## Runtime contract

Studio recognises a FULL LARP runtime folder by its documented layout:

- series-s.cmd
- series-x.cmd
- bin/larp.exe
- bin/dlss/
- bin/fsr/
- game-dir.txt after the user has run configure.cmd

Studio starts the selected script from the runtime root, preserving the runtime's own launcher setup and current working directory. It does not call larp.exe directly for game launch.

Only documented launch variables are managed in the initial implementation:

| Variable | Studio behaviour |
|---|---|
| LARP_FG_BACKEND | ngx (default) or opt-in streamline |
| LARP_FG_HUDLESS | Explicit on/off, default on |
| LARP_FG_PACE_MADE | Explicit on/off, default on |
| LARP_STREAMLINE_DIR | Set only when the user selects Streamline |

The actual upscaler and frame-generation mode remains configured in LARP's in-game F10 menu. Studio must not present a setting as active when the runtime does not expose a supported external configuration contract for it.

## Hardware compatibility policy

The inspected LARP troubleshooting guide states that GTX 10-series and GTX 16-series hardware lacks the required DXR / mesh-shader features for the current graphics layer. The user's known GTX 1650 belongs to the GTX 16-series. This is a hard runtime compatibility concern, not a setting that can be optimised away.

Current Studio behaviour:

1. Detects display adapter names through Windows display enumeration.
2. Warns when a known GTX 10/16-series family is present.
3. Lets the user cancel, or explicitly continue a manual test after reading the warning.
4. Treats every other GPU as unverified until a future D3D12 capability probe checks the required feature tiers.

A successful name lookup is not a complete hardware certification. A future capability probe must query the active adapter, not assume the first display device is the discrete GPU.

## File safety and privacy

- Studio preferences are isolated in %LOCALAPPDATA%/VelocityFG/settings.json.
- No writes are made to Larp/data, Larp/cache, saves, or game files.
- No game assets or proprietary runtime DLLs are packaged.
- Diagnostic ZIP creation delegates to LARP's own zip-logs command, which is documented to sanitise the Windows username.
- The application runs as the current user (asInvoker); it does not request administrator rights.
- Stop affects only the process tree launched by Studio.

## UI areas

- Overview: runtime selection, hardware warning, launch/stop, session output.
- Graphics: DLSS/FSR/DittoSR runtime-folder checks; F10 selection remains inside LARP.
- Frame Generation: documented backend, HUD-less capture and pacing variables; Streamline directory validation.
- Performance: adapter/system facts; no fabricated FPS or latency.
- Profiles: Studio-only preferences.
- Diagnostics: log excerpts and sanitised LARP report generation.
- Settings: privacy and file safety information.

## Roadmap

### Phase 0 — Clean foundation
- [x] Separate Windows desktop project.
- [x] Runtime folder selection and basic layout checks.
- [x] Documented launch variables only.
- [x] Unsupported GPU family warning.
- [x] Log reading and LARP log-packager invocation.
- [ ] Windows CI build verified.
- [ ] Manual smoke test against a known-supported LARP GPU and runtime package.

### Phase 1 — Reliable LARP adapter
- Add a proper version/feature handshake rather than relying on filenames.
- Parse LARP logs into structured status categories.
- Add a dry-run mode that prints exactly which runtime, script and environment will be used.
- Add a safe backup/export for Studio profiles only.
- Add regression tests for path parsing, backend selection and process lifecycle.

### Phase 2 — Measured performance
- Integrate PresentMon for app/present/display frame metrics where supported.
- Clearly separate game application FPS, presents, displayed FPS, frame times and dropped frames.
- Capture baseline with frame generation off, then compare the exact same repeatable route with it on.
- Never claim input-to-photon latency improvements without a measured source.

### Phase 3 — Profiles and recovery
- Versioned profiles with import/export.
- Verify runtime version and file hashes before updates.
- Install updates into a new runtime folder; never overwrite a working install in place.
- Keep rollback to the prior runtime and preserve cache/data folders by explicit user choice.

### Phase 4 — Advanced graphics integration
- Expose only the features the active LARP build actually supports.
- Keep FSR/DLSS/Streamline/DittoSR packaging and licence boundaries explicit.
- Do not bundle signed or proprietary DLLs unless redistribution terms are reviewed and documented.
- Any native engine integration must be developed against the relevant LARP source interfaces and tested on supported hardware.

## Validation requirements before calling a release complete

- Windows x64 Release build succeeds in CI.
- App launches with no runtime folder configured.
- Path validation handles spaces and invalid paths.
- Both launcher scripts can be selected and launched.
- Unsupported adapter is clearly warned; unknown adapters remain unverified.
- Streamline cannot be selected without sl.interposer.dll.
- Process stop only affects the launched process tree.
- Diagnostics work when log files are absent, incomplete, or locked.
- Studio close does not unexpectedly kill the game.
- Profile save/load survives damaged JSON by falling back to defaults.
- No test writes to or deletes game saves or shader cache.

## Non-goals

- Do not claim to make unsupported GTX 16-series hardware compatible with LARP.
- Do not use external desktop frame interpolation as a substitute for correct native motion vectors, depth, HUD masks, or engine timing.
- Do not claim generated frames improve the game's simulation or input sampling rate.
- Do not patch or overwrite game binaries.
- Do not ship third-party game assets or proprietary upscaler/frame-generation DLLs.
