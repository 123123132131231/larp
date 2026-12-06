# Project Leonida Windows Setup

This GUI builds the experimental source and replaces only bin/larp.exe in an existing LARP runtime. It creates a timestamped backup first. It does not modify game files, saves, caches, or Xbox package files. It is not a prebuilt signed release.

## Requirements
- Git for Windows
- Rust via rustup (the repository pins Rust 1.98.1)
- Visual Studio 2022 Build Tools with Desktop development with C++ and a Windows SDK

## Install
1. Download and extract the ZIP of the project-leonida/dev branch.
2. Open the tools folder and double-click INSTALL.bat.
3. Click Browse and select the LARP runtime root containing bin/larp.exe (not the bin folder).
4. Click Build & Install. The first build can take several minutes and needs internet access.
5. The previous executable is backed up beside the original as larp.exe.backup-TIMESTAMP.

## GTX 1650 profile
Add this flag to your usual LARP run command:
```text
larp.exe run "C:\path\to\game_scarlett_master.exe" --execute --profile gtx1650-laptop
```
The profile selects the Series S path and experimental memory budgets. It does not enable FSR or frame generation and does not guarantee higher FPS.

## Roll back
Close LARP, rename the new bin/larp.exe, then rename the timestamped backup back to larp.exe.

## Troubleshooting
If git or cargo is missing, install Git for Windows and Rust, then reopen the setup app. For linker or SDK errors, add the MSVC C++ workload and Windows SDK in Visual Studio Installer. If stability worsens, roll back and remove the profile flag.
