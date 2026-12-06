# VelocityFG native render path

This branch adds a first-party upscaler path and selects LARP's existing first-party MVFG frame interpolator by default. Neither path needs NVIDIA NGX, DLSS Frame Generation, Streamline, or AMD's FidelityFX runtime.

## VelocitySR

`crates/larp-gpu/src/velocity_sr.rs` owns a D3D12 compute pipeline and dispatches `velocity_sr.hlsl` into the title's FidelityFX upscaler output. The first version is a **spatial Lanczos-2 reconstruction filter** with a local neighbourhood clamp to reduce ringing. It uses the title's colour, depth and motion-vector resource handles, but only colour is sampled by the spatial reconstruction pass; depth and motion vectors are forwarded to MVFG.

This is not a neural or temporal upscaler and should not be marketed as DLSS-quality. A later temporal version must first validate jitter conventions, exposure, camera history, resource lifetimes, HDR formats and reset behaviour.

## MVFG

The in-tree MVFG implementation in `crates/larp-gpu/src/mvfg.rs` is the non-vendor frame interpolation path. It uses the game's depth, motion vectors and camera transforms. This branch changes automatic selection to prefer MVFG and lets Studio request one generated frame per rendered frame (2x) by default. The runtime still refuses to generate when required inputs or capability checks are unavailable.

## Runtime variables

- `LARP_UPSCALER=velocity` enables VelocitySR; `off` leaves the title's normal upscaler path alone.
- `LARP_FG_GENERATOR=mvfg` selects MVFG.
- `LARP_FG_GENERATED=0..3` requests zero to three generated frames per title frame.

Studio sets these values in the child launch process. It does not place proprietary runtime DLLs in the game folder.

## Hardware and testing notes

The D3D12 compute path is vendor-neutral in design, but that does not add hardware features required by the game renderer. A GPU may support these compute shaders and still be unable to run the title through LARP due to missing DXR, mesh-shader or other required D3D12 capabilities.

The Windows CI job checks Rust compilation and creates a runtime executable. It does not execute the game, prove frame pacing on a particular GPU, or validate visual quality. The spatial filter and MVFG must be tested in-game on supported hardware before being treated as production-ready.
