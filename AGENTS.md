# SITREP — Nuclear Option Chat TTS (BepInEx Plugin)

A BepInEx plugin for *Nuclear Option* that reads in-game chat messages aloud using Kokoro TTS via ONNX Runtime, with an optional radio DSP effect and a cockpit/HUD uGUI overlay + IMGUI settings panel. Everything runs in-process inside Unity Mono — no external backend.

See `docs/architecture.md` for the full component layout and data flow.

---

## Setup

### Set the game path (one-time, persistent user env var)

```powershell
[Environment]::SetEnvironmentVariable("NuclearOptionRoot", "D:\SteamLibrary\steamapps\common\Nuclear Option", "User")
```

Or copy `plugin/Directory.Build.user.props.example` to `plugin/Directory.Build.user.props` and edit the path locally.

### Build + auto-deploy (Debug)

```powershell
dotnet build plugin\Sitrep.csproj -c Debug
```

This copies (when `NuclearOptionRoot` is set):
- `plugin/bin/Debug/*.dll` (excluding `onnxruntime*.dll`) → `<game>/BepInEx/plugins/`
- `plugin/bin/Debug/Sitrep.dll` → `<game>/BepInEx/scripts/` (hot-reload target)
- `plugin/bin/Debug/onnxruntime.dll` → `<game>/` (next to `NuclearOption.exe`)

### Build without deploy (Release)

```powershell
dotnet build plugin\Sitrep.csproj -c Release
```

---

## Prerequisites

| Tool | Version | Purpose |
|------|---------|---------|
| [.NET SDK](https://dotnet.microsoft.com/en-us/download) | 8.0+ | Build the plugin (targets net472) |
| .NET Framework 4.8 SDK | 4.8 | Target framework for BepInEx compatibility |
| [Nuclear Option](https://store.steampowered.com/app/2675620) | Any | Game to hook into |
| [BepInEx](https://github.com/BepInEx/BepInEx) | 5.x (Mono) | Plugin loader |
| [BepInEx.Debug ScriptEngine](https://github.com/BepInEx/BepInEx.Debug/releases) | r11.1 (optional) | F6 hot reload from `BepInEx/scripts/` |

### TTS Model Files

Auto-downloaded on first launch from GitHub releases, or placed manually:
- `kokoro-v1.0.onnx` (~310 MB)
- `voices-v1.0.bin` (~26 MB, ZIP of NPY voice embeddings)
- `espeak-ng` binaries + data bundled inside `plugin/espeak/` (copied to `<game>/BepInEx/plugins/espeak/` on Debug build)

All state stored in `%APPDATA%/sitrep/`.

---

## Project Structure

```
plugin/
  SitrepPlugin.cs           # Entry point + Harmony
  Sitrep.csproj             # SDK-style, net472, x64
  Directory.Build.props     # Shared MSBuild, default NuclearOptionRoot
  Directory.Build.user.props.example
  espeak/                   # Bundled espeak-ng + data
  src/
    MyPluginInfo.cs
    Audio/                  # NAudio playback + DSP
    Config/                 # JSON config model
    Core/                   # MessageQueue, VoiceResolver
    Download/               # ModelDownloader
    Tts/                    # TtsEngine, VoiceMetadata
    Ui/                     # ChatOverlay, SettingsPanel
  test/TtsTest/             # Standalone harness (links src/**)

scripts/build-plugin.ps1    # Wrapper for dotnet build

docs/architecture.md        # Component layout + data flow
AGENTS.md                   # this file
README.md

.github/workflows/release-build.yml  # Release build: SteamCMD refs, NOMM zip, GitHub Release
```

---

## Development Workflow

### Build + hot reload

1. Launch Nuclear Option; BepInEx loads Sitrep from `plugins/`
2. Edit code under `plugin/src/`
3. `dotnet build plugin\Sitrep.csproj -c Debug` — auto-deploys to the game
4. Press **F6** in-game — ScriptEngine hot-reloads `Sitrep.dll` from `BepInEx/scripts/`

### Contract tests (no game instance required)

The workflow contract suite verifies queue correctness, voice-style selection, token batching, audio backpressure, espeak path resolution, verified downloads, shutdown ordering, load coordination, and per-player DSP overrides:

```powershell
dotnet run --project plugin\test\Sitrep.TtsWorkflowTests -c Release
dotnet run --project plugin\test\Sitrep.UiContractTests -c Release
```

The full automated verification set is:

```powershell
dotnet run --project plugin\test\Sitrep.TtsWorkflowTests -c Release
dotnet run --project plugin\test\Sitrep.UiContractTests -c Release
dotnet build plugin\test\TtsTest\TtsTest.csproj -c Release
dotnet build plugin\Sitrep.csproj -c Release
```

Run the contracts before the harness and plugin builds so regressions surface first. CI runs the workflow contracts in `.github/workflows/release-build.yml`.

### F6 hot-reload verification

When verifying a hot reload, the acceptance step must include **one message actively synthesizing** and **one message queued behind it** — confirm the in-flight message is cancelled cleanly (no lingering espeak process, no disposed-object exception) and the queued message still speaks after the reload.

### TTS iteration outside the game (no game instance required)

The standalone harness at `plugin/test/TtsTest/` links the same TTS + Audio sources via `<Compile Include="..\..\src\**\*.cs">`:

```powershell
# Clean TTS output (writes %APPDATA%/sitrep/test-output.wav)
dotnet run --project plugin\test\TtsTest -c Release -- --play

# With radio DSP
dotnet run --project plugin\test\TtsTest -c Release -- --radio --play --quality 0.5 --depth 1.0

# Custom voice, bad signal, full DSP
dotnet run --project plugin\test\TtsTest -c Release -- --radio --play --voice bm_george --quality 0.2 --depth 1.0 --player "Alpha1"
```

Flags:

| Flag | Default | Description |
|------|---------|-------------|
| `--radio` / `-r` | off | Enable radio DSP chain |
| `--play` / `-p` | off | Play audio through speakers |
| `--voice` / `-v` | `af_heart` | Voice ID (e.g. `af_heart`, `bm_george`) |
| `--text` / `-t` | ... | Text to synthesize |
| `--quality` / `-q` | 0.7 | Signal quality 0.0–1.0 |
| `--depth` / `-d` | 1.0 | DSP wet/dry mix 0.0–1.0 |
| `--player` | `TestPilot` | Player name (affects DSP variation) |
| `--squelch` / `-s` | 200 | Squelch duration in ms |
| `--squelch-vol` | 1.0 | Squelch static volume 0.0–1.0 |

Output WAVs: `%APPDATA%/sitrep/test-output.wav` (clean) or `test-output-radio.wav` (with DSP).

---

## Config Persistence

- **Path**: `%APPDATA%/sitrep/config.json`
- **Fields**: `selected_voice`, `speed`, `volume`, `model_path`, `voices_path`, `favorite_voices`, `radio_effect`, `ui_scale`, `blacklisted_players`, `player_voice_overrides`, `signal_quality`, `player_dsp_overrides`, `dsp_depth`, `squelch_volume`
- **Defaults**: voice `af_heart`, speed 1.0, volume 3.0, radio effect on, signal quality 0.7, dsp depth 1.0, squelch volume 1.0

---

## Releases & CI

### CI build process (`.github/workflows/release-build.yml`)

The plugin is built on CI without a local game install by reconstructing the expected `NuclearOptionRoot` layout from reference assemblies:

1. **Checkout + Setup .NET 8.0.x** on `ubuntu-24.04`.
2. **Game reference assemblies** — the free Nuclear Option **dedicated server** (Steam app `3930080`) is downloaded via SteamCMD and cached to `~/nomod-managed` (key `nomod-managed-v1`). The workflow retries SteamCMD up to 3 times (clearing Steam appcache between attempts) since SteamCMD is flaky on CI.
3. **BepInEx core refs** — `BepInEx.dll` + `0Harmony.dll` from the official `BepInEx_win_x64_5.4.23.4.zip` release.
4. **Reconstruct game layout** — copies the managed assemblies into `<temp>/game/NuclearOption_Data/Managed/` and BepInEx core into `<temp>/game/BepInEx/core/`, then sets `NuclearOptionRoot` so `Sitrep.csproj` HintPaths resolve. This mirrors the local layout in `plugin/Sitrep.csproj` (lines 35–87).
5. **Build test harness** (`plugin/test/TtsTest/TtsTest.csproj`) as a compile smoke check of the shared `src/**` sources.
6. **Build plugin Release** (`dotnet build plugin/Sitrep.csproj -c Release`) — the `CreateDistZip` target produces `sitrep-<Version>.zip` (see below).
7. **Verify zip contents** — a python check asserts the zip contains `Sitrep.dll`, `Microsoft.ML.OnnxRuntime.dll`, `onnxruntime.dll`, and `espeak/espeak-ng.exe`.
8. **Publish** — artifact upload, then a GitHub Release (only when triggered by a tag).

### Trigger

- Push a `v*` tag (e.g. `v1.1.0`) → workflow builds, uploads an artifact, and creates a GitHub Release with the zip (auto-generated release notes).
- `workflow_dispatch` (manual run) → builds and uploads the artifact without creating a release.
- Concurrency: only one release build per ref at a time; newer runs cancel in-progress ones.

### Version bumps

Keep `plugin/Sitrep.csproj` `<Version>` and `plugin/src/MyPluginInfo.cs` `PLUGIN_VERSION` in sync and bump both per release (NOMNOM uses the DLL metadata version).

### Distribution layout (NOMM)

The zip is **flat** — `Sitrep.dll`, dependency DLLs, `onnxruntime.dll`, and `espeak/` at the archive root. NOMM extracts it into `BepInEx/plugins/Sitrep/`. On first run the plugin copies `onnxruntime.dll` to the game root (`EnsureOnnxRuntimeNative`) for native resolution; espeak is found via the `espeak/` folder next to the plugin. The Windows `onnxruntime.dll` is pulled from the NuGet package (`microsoft.ml.onnxruntime/*/runtimes/win-x64/native/`) so Linux CI ships the correct native binary.

### NOMM registry

After publishing a release, register SITREP in the NOMNOM manifest registry (https://github.com/KopterBuzz/NOMNOM) so NOMM can install it.

---

## Code Style Guidelines

- .NET Framework 4.8, LangVersion latest
- Harmony postfix patches via `PatchUserCodes` dynamic method scanning on `ChatManager`
- `Math.Clamp` not available in net472 — use a custom `Clamp` helper in the plugin source. (The standalone test harness at `plugin/test/TtsTest/` targets `net8.0` and may use `Math.Clamp` directly.)
- `StandardInputEncoding` not available in net472 — write UTF-8 bytes directly to `Process.StandardInput.BaseStream`
- No `unsafe` code
- NAudio 2.2.x for playback; `BufferedWaveProvider` for mixing
- `Microsoft.ML.OnnxRuntime` 1.20.x for ONNX inference
- espeak-ng subprocess for phonemization; fallback character passthrough if not found

### NuGet Dependencies (plugin)

- `Microsoft.ML.OnnxRuntime` (1.20.*) — ONNX inference (native `onnxruntime.dll` auto-copied via `PlatformTarget=x64`)
- `NAudio` (2.2.*) — Audio playback
- `System.Text.Json` (8.0.*) — Config serialization
- `System.Net.Http`, `System.IO.Compression`, `System.IO.Compression.ZipFile` — Model downloading + NPY extraction

---

## Test Harness vs Plugin Build

| Aspect | `plugin/Sitrep.csproj` | `plugin/test/TtsTest/TtsTest.csproj` |
|--------|------------------------|---------------------------------------|
| TFM    | net472                 | net8.0                                 |
| Purpose| BepInEx plugin (`plugins/`) | Console (`bin/`)                |
| Code   | Own sources            | `<Compile Include="..\..\src\**\*.cs">` |
| ONNX   | Bundled (`onnxruntime.dll` next to game exe) | Uses runtime package  |

---

## Pull Request Guidelines

- **Title format**: `[component] Brief description` (component: plugin, harness, docs)
- Run `dotnet build plugin\Sitrep.csproj -c Release` to verify compilation
- For DSP changes, verify with the test harness: `dotnet run --project plugin\test\TtsTest -c Release -- --radio --play`
- Keep `AGENTS.md` + `docs/architecture.md` updated when adding new features or changing architecture
- Never commit the user-local `Directory.Build.user.props` (gitignored)
