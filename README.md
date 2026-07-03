# SITREP

A Chat TTS companion app for **Nuclear Option**. Intercepts in-game chat via a BepInEx plugin and reads messages aloud using Kokoro TTS, with a cockpit/HUD-themed UI.

## Components

- **`plugin/`** — BepInEx Harmony patcher that hooks game chat and sends JSON over a named pipe
- **`src-tauri/`** — Rust Tauri v2 backend: named pipe client, Kokoro TTS, rodio audio playback
- **`src/`** — Frontend (HTML/CSS/JS) with a military HUD aesthetic

## Prerequisites

- [Rust](https://www.rust-lang.org/) (latest stable)
- [Bun](https://bun.sh) (for Tauri CLI)
- [.NET Framework 4.8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) (for plugin compilation)

## Distribution

SITREP is distributed as a Windows NSIS installer via **Cloudflare R2**, with built-in auto-updates via `tauri-plugin-updater`.

### Installer Build

```powershell
$env:TAURI_SIGNING_PRIVATE_KEY_PATH = "$HOME\.tauri\sitrep.key"
$env:TAURI_SIGNING_PRIVATE_KEY_PASSWORD = "your-key-password"
bun run tauri build
```

Output: `src-tauri/target/release/bundle/nsis/SITREP_<version>_x64-setup.exe`

### Publishing a Release

1. Bump `version` in `src-tauri/tauri.conf.json`
2. Run the signed build above
3. Run the publish script:
   ```powershell
   bun scripts/publish-release.mjs
   ```
4. Users auto-update on next launch via the built-in update dialog

### Code Signing

Without a code signing certificate, Windows SmartScreen will warn users. To sign, set `TAURI_WINDOWS_SIGNING_CERTIFICATE` or configure `bundle.windows.certificateThumbprint` in `tauri.conf.json`.

## Getting Started

### 1. Build & Install the Plugin

```powershell
.\scripts\build-plugin.ps1
```

This compiles `plugin/SitrepPlugin.cs` and places `Sitrep.dll` in the game's BepInEx plugins directory.

### 2. Run the Tauri App

```bash
bun install
bun run tauri dev
```

The app will:
1. Check for TTS model files and download them if missing
2. Connect to the game's named pipe `\\.\pipe\Sitrep`
3. Display the SITREP cockpit UI for voice/speed/volume control

## Project Structure

```
├── plugin/
│   └── SitrepPlugin.cs          # BepInEx game plugin
├── scripts/
│   └── build-plugin.ps1         # Plugin build script
├── src/
│   ├── index.html               # Tauri frontend entry
│   ├── styles.css               # HUD-themed CSS
│   └── app.js                   # Frontend logic
├── src-tauri/
│   ├── Cargo.toml
│   ├── tauri.conf.json
│   └── src/
│       ├── lib.rs               # Tauri commands + message queue
│       ├── pipe.rs              # Named pipe client
│       ├── tts.rs               # Kokoro TTS wrapper
│       ├── audio.rs             # rodio playback + radio effect
│       ├── config.rs            # Settings persistence
│       └── download.rs          # Model/voice file downloader
└── package.json
```

## Features

- Real-time game chat interception via Harmony patching
- 28 Kokoro TTS voices (male/female, English)
- Voice favorites, per-player voice overrides, player blacklist
- Radio effect toggle (squelch + bandpass filter)
- Adjustable speed (0.5x–2.0x), volume, and UI zoom
- Named pipe protocol for game ↔ app communication
- Auto-reconnection, message queuing, overlapping synthesis/playback
- Cockpit/HUD-inspired dark UI with phosphor green accents
