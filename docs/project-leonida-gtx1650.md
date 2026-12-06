# Project Leonida — GTX 1650 Laptop profile

This is a conservative **experimental starting point**, not a validated performance preset. The GTX 1650 Laptop GPU has 4 GB of dedicated VRAM and is below the 6 GB tight-minimum profile documented by this project. Expect compatibility limits, texture pressure, shader-compilation stalls, and performance that varies by laptop power limit and cooling.

## Recommended first test

1. Use the **Series S** launcher/profile. Do not use the Series X profile on a 4 GB card.
2. Start at **1280×720 output** or 1920×1080 with the title's lowest available render scale. Prefer the lower output resolution for the first stability test.
3. In the title's F10 menu, use the lowest texture detail and disable ray tracing if the menu exposes that control.
4. Keep frame generation **off** for the first baseline. Frame generation cannot create real GPU performance; on a GTX 1650 it may add latency, uneven pacing, or fail to initialise depending on the installed backend. Do not enable DLSS Frame Generation or Multi Frame Generation: this GPU has no RTX hardware.
5. Test a short repeatable route before changing more than one setting at a time.

## Optional memory-budget experiment

The runtime exposes these actual command-line options:

- `--stream-budget <MB>`: lower title streaming memory budget.
- `--card-budget <MB>`: lower the memory budget the layer assumes for the host card.

For a first experiment only, try:

```text
--console series-s --stream-budget 750 --card-budget 3072
```

These are deliberately conservative **test values**, not guaranteed optimal values. If the title becomes unstable or assets fail to stream, remove the overrides and return to the package's normal Series S launcher. Do not raise the budgets above physical capacity.

## NVIDIA shader heap — important

**Do not apply the 1024 MiB or 2048 MiB NVIDIA shader-heap values from the 8–12 GB recommendations to this 4 GB GPU.** Those recommendations are for larger cards. Leave the driver setting unchanged unless a GTX 1650-specific tested value is published.

## Upscaling and frame generation

- Prefer the available spatial upscaler at a low render scale, if it works in your exact package.
- Do not assume DLSS is available: the GTX 1650 is not an RTX GPU.
- Treat any FSR frame-generation option as experimental and optional. Compare input latency and frame pacing, not just the displayed FPS counter.
- Record native FPS separately from generated/displayed FPS.

## Laptop checks

- Set Windows Graphics preference for `larp.exe` to **High performance**.
- Plug the laptop into AC power and use the manufacturer's performance profile.
- Close browsers, capture tools, and GPU-heavy overlays during the baseline test.
- Keep the shader/pipeline cache between runs. Do not delete it to try to improve performance; a cold cache can trigger lengthy recompilation.

## What to report when testing

Include the exact Larp release/commit, GPU driver version, laptop CPU, whether the game is on SSD, chosen launcher, output resolution, stream/card budgets, native FPS, and whether the issue is a crash, stutter, or input lag.

**Status:** no GTX 1650-specific preset has been validated by the upstream project. This guide intentionally avoids claiming otherwise.
