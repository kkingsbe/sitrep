# SITREP

A BepInEx plugin for Nuclear Option that reads in-game chat aloud via Kokoro TTS, with an optional radio DSP effect and a cockpit/HUD uGUI overlay. Everything runs in-process inside Unity Mono — no external backend, no IPC, no installer.

## Features

- Real-time game chat interception via Harmony patching (`plugin/SitrepPlugin.cs`)
- 28 Kokoro TTS voices (male/female, English) via ONNX Runtime
- Per-player voice overrides, voice favorites, player blacklist
- Multi-stage radio DSP: HPF → compressor → saturation → LPF + peak → noise/hum/flutter/dropouts → CVSD bitcrush
- Cockpit/HUD-style uGUI chat overlay + tabbed uGUI settings console
- Configurable speed, volume, signal quality, DSP depth, UI scale
- JSON config at `%APPDATA%/sitrep/config.json`
- Auto-downloads TTS model files from GitHub releases on first launch

See `docs/architecture.md` for the full data flow and component breakdown, and `AGENTS.md` for the development workflow.

## Prerequisites

| Tool | Version | Purpose |
|------|---------|---------|
| [.NET SDK](https://dotnet.microsoft.com/en-us/download) | 8.0+ | Build the plugin (targets net472) |
| .NET Framework 4.8 SDK | 4.8 | Target framework for BepInEx compatibility |
| [Nuclear Option](https://store.steampowered.com/app/2675620) | Any | Game to hook |
| [BepInEx](https://github.com/BepInEx/BepInEx) | 5.x (Mono) | Plugin loader |
| [espeak-ng](https://github.com/espeak-ng/espeak-ng) | bundled | Phonemization (bundled in `plugin/espeak/`) |

## Build

Set the game install path once:

```powershell
[Environment]::SetEnvironmentVariable("NuclearOptionRoot", "D:\SteamLibrary\steamapps\common\Nuclear Option", "User")
```

Build and auto-deploy to the game (Debug, only when `NuclearOptionRoot` is set):

```powershell
dotnet build plugin\Sitrep.csproj -c Debug
```

Build without deploy (Release):

```powershell
dotnet build plugin\Sitrep.csproj -c Release
```

To override the game path locally without an env var, copy `plugin/Directory.Build.user.props.example` to `plugin/Directory.Build.user.props` and edit it.

## Install (manual, without auto-deploy)

1. Copy `plugin/bin/Release/*.dll` (except `onnxruntime*.dll`) into `<game>/BepInEx/plugins/`
2. Copy `plugin/bin/Release/onnxruntime.dll` to the game root (next to `NuclearOption.exe`)
3. Launch the game — SITREP downloads the TTS models on first run

## Usage

- Open chat in-game — messages are read aloud with the selected voice
- Press **F6** (with [BepInEx.Debug ScriptEngine](https://github.com/BepInEx/BepInEx.Debug) r11.1 installed) to hot-reload the plugin from `BepInEx/scripts/`
- Open the in-game settings console from ModBar's **SIT** item or press **Ctrl+F1** / **Ctrl+Insert**. The console controls voice, speed, volume, radio signal, and per-player overrides.

## Development

### TTS iteration outside the game

Use the standalone harness at `plugin/test/TtsTest/` (links the same TTS + Audio sources):

```powershell
dotnet run --project plugin\test\TtsTest -c Release -- --play
dotnet run --project plugin\test\TtsTest -c Release -- --radio --play --quality 0.5 --depth 1.0
```

Flags: `--radio/-r`, `--play/-p`, `--voice/-v <id>`, `--text/-t "..."`, `--quality/-q 0..1`, `--depth/-d 0..1`, `--player <name>`, `--squelch/-s <ms>`

### Plugin hot-reload

1. Launch the game; BepInEx loads SITREP from `plugins/`
2. Edit code under `plugin/src/`
3. `dotnet build plugin\Sitrep.csproj -c Debug` — auto-deploys
4. Press **F6** in-game to reload from `BepInEx/scripts/`

See `AGENTS.md` for the full development workflow and code style guidelines.
