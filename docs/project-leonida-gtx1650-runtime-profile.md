# Project Leonida — GTX 1650 Laptop runtime profile

The runtime now has an opt-in profile flag:

```powershell
larp.exe run "C:\path\to\game_scarlett_master.exe" --execute --profile gtx1650-laptop
```

Use the normal full Larp package and launch context (including its existing shader-replacement, FSR/DLSS, cache, and data directories). This flag is not a standalone launcher.

## What the profile changes

When selected, and only where a higher-priority choice has not already been supplied, it selects:

- Console model: **Series S**
- Streamed title-memory budget: **750 MB**
- Host-card budget: **3072 MB**

The profile is opt-in. It does not detect the GPU or inspect the laptop model. It does not change the F10 texture-detail setting, disable ray tracing, force an output resolution, enable an upscaler, or turn on frame generation.

## Override order

- Explicit `--console`, `--stream-budget`, and `--card-budget` arguments take precedence.
- Values already selected in Larp's existing settings menu are retained for the two budgets.
- Without this flag, the existing default behaviour is unchanged.

Example with a custom stream budget:

```powershell
larp.exe run "C:\path\to\game_scarlett_master.exe" --execute --profile gtx1650-laptop --stream-budget 900
```

## Why conservative values?

The GTX 1650 Laptop GPU has 4 GB dedicated VRAM, below the project's documented 6 GB tight-minimum profile. These values are cautious starting points only. They have not been validated on this laptop or this game build. Too-low budgets can cause texture/geometry quality loss or streaming problems; too-high budgets can cause memory pressure and stutter.

Do not apply the project's 1024 MiB / 2048 MiB NVIDIA shader-heap recommendations for 8–12 GB+ cards to this 4 GB GPU.

## Testing procedure

1. Back up saves and keep the existing shader/pipeline cache.
2. Launch once with `--profile gtx1650-laptop`, with frame generation disabled for the baseline.
3. Record native FPS, frame pacing, input latency, VRAM use, and any missing/late assets.
4. Repeat the same route without the profile to compare.
5. Change only one budget at a time if tuning is needed.

A generated/displayed FPS counter is not the same as native rendered FPS. Frame generation remains a separate optional experiment and is not enabled by this profile.

**Implementation status:** this is an actual CLI profile integrated into the existing `Run` command. It is not a GUI, automatic GPU detector, or a claim of verified performance. A Windows build and in-game test are still required.
