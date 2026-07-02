# SITREP — Nuclear Option Chat TTS

## Project Overview

A Chat TTS (Text-to-Speech) companion app for Nuclear Option. Intercepts in-game chat messages via a BepInEx plugin and reads them aloud using Kokoro TTS, with a cockpit/HUD-themed UI.

### Architecture

- **`plugin/SitrepPlugin.cs`** — BepInEx plugin that hooks into `ChatManager` via Harmony. Sends chat JSON over a named pipe `\\.\pipe\Sitrep`.
- **`src-tauri/`** — Rust Tauri v2 backend that reads from the named pipe, runs TTS via `kokoros`, plays audio via `rodio`, and hosts a web frontend.
- **`src/`** — Frontend (HTML, CSS, vanilla JS).

### Compiling the Plugin

Build and install the C# BepInEx plugin with:

```
scripts/build-plugin.ps1
```

Compiles `plugin/SitrepPlugin.cs` and outputs `Sitrep.dll` to the game's BepInEx plugins directory.

### Key Files

| File | Purpose |
|------|---------|
| `plugin/SitrepPlugin.cs` | Game-side Harmony patcher, named pipe server |
| `src-tauri/src/pipe.rs` | Named pipe client (Win32 `CreateFileW`/`ReadFile`) |
| `src-tauri/src/tts.rs` | Kokoros TTS wrapper |
| `src-tauri/src/audio.rs` | rodio audio playback with radio effect |
| `src-tauri/src/lib.rs` | Tauri commands state management, message queue |
| `src-tauri/src/config.rs` | JSON settings persistence |
| `src/app.js` | Frontend logic |

### Running

- **Plugin**: Build via `scripts/build-plugin.ps1`, then launch the game.
- **Backend**: `cargo tauri dev` (starts the Tauri app).
