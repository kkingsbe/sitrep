# SITREP Architecture

SITREP is a BepInEx plugin for Nuclear Option that reads in-game chat aloud via Kokoro TTS, with an optional radio DSP effect and a cockpit/HUD uGUI chat overlay + tabbed uGUI settings console. Everything runs in-process inside Unity Mono — no external backend, no IPC, no installer.

## Data Flow

```
Game (Nuclear Option)
  ↓ Harmony patch (SitrepPlugin.cs → ChatManager)
  ↓ Direct method interception
  ↓
MessageQueue (background thread)
  ↓ Per-player voice/DSP lookup, blacklist filtering
  ↓
TtsEngine (Microsoft.ML.OnnxRuntime + Kokoro model)
  ↓ float[] samples at 24 kHz
  ↓
AudioPlayer (NAudio → WaveOutEvent)
  ↓ RadioChannel DSP chain (optional)
  ↓
Speaker/headphones
```

1. **Plugin** (`SitrepPlugin.cs`): BepInEx plugin Harmony-patches `ChatManager` to intercept chat messages in-memory.
2. **MessageQueue** (`src/Core/MessageQueue.cs`): Background thread applies the blacklist filter and per-player voice/DSP overrides, then enqueues TTS synthesis jobs. Its engine reference can be replaced after a first-run model download completes.
3. **TtsEngine** (`src/Tts/TtsEngine.cs`): Kokoro ONNX pipeline — loads voice embeddings from a ZIP of NPY files, phonemizes text via an espeak-ng subprocess, runs `session.Run()` inference, and returns `float[]` at 24 kHz.
4. **Audio** (`src/Audio/AudioPlayer.cs`): NAudio `WaveOutEvent` playback. `RadioChannel.cs` provides the multi-stage radio DSP chain.
5. **Config** (`src/Config/AppConfig.cs`): JSON persistence at `%APPDATA%/sitrep/config.json`.
6. **Download** (`src/Download/ModelDownloader.cs`): Downloads TTS model files from GitHub releases with progress callbacks.
7. **UI**: uGUI `ChatOverlay` (in-game chat log canvas) + tabbed uGUI `SettingsPanel` comms console (voice browser, radio DSP, player overrides, overlay controls). `UiPresentationPolicy` owns deterministic preview, preset, and engine-status presentation rules without depending on Unity.

## Component Layout

| Path | Role |
|------|------|
| `plugin/SitrepPlugin.cs` | Plugin entry point, `[BepInPlugin]`, Harmony setup |
| `plugin/src/MyPluginInfo.cs` | Assembly metadata (replaces `BepInEx.PluginInfoProps`) |
| `plugin/src/Audio/AudioPlayer.cs` | `WaveOutEvent` wrapper with volume control |
| `plugin/src/Audio/BiquadFilter.cs` | HP/LP/BP/Peaking biquad IIR filter |
| `plugin/src/Audio/CvsdCodec.cs` | 16 kbps CVSD bitcrush emulation |
| `plugin/src/Audio/RadioChannel.cs` | Full DSP chain |
| `plugin/src/Config/AppConfig.cs` | JSON-serialized config model |
| `plugin/src/Config/PlayerDspConfig.cs` | Per-player DSP override model |
| `plugin/src/Core/MessageQueue.cs` | TTS job queue + background processing loop, including per-message preview voice/radio overrides |
| `plugin/src/Core/VoiceResolver.cs` | Per-player voice/DSP override resolution + DJB2 hash seeding |
| `plugin/src/Download/ModelDownloader.cs` | Streaming GitHub release downloader |
| `plugin/src/Tts/TtsEngine.cs` | Kokoro ONNX pipeline + espeak-ng phonemizer |
| `plugin/src/Tts/VoiceMetadata.cs` | 28 hardcoded voice definitions |
| `plugin/src/Ui/ChatOverlay.cs` | uGUI cockpit/HUD chat log overlay (max 200 entries, auto-scroll) |
| `plugin/src/Ui/SettingsPanel.cs` | Tabbed uGUI comms console for voice, radio, players, and overlay settings |
| `plugin/src/Ui/UiFactory.cs` | Reusable programmatic uGUI control builders for the comms console |
| `plugin/src/Ui/UiPresentationPolicy.cs` | Unity-free preview-mode, radio-preset, and TTS-status presentation rules |
| `plugin/test/TtsTest/` | Standalone TTS + DSP test harness (links plugin sources) |
| `plugin/test/Sitrep.UiContractTests/` | .NET 8 contract tests for Unity-free UI presentation rules |

## Settings Console State Flow

`SettingsPanel` owns a session-only Clean/Radio preview mode. Both the footer Preview action and each voice-row speaker pass an explicit radio override through `SitrepPlugin.TestVoice` to `MessageQueue`, so samples always use the mode shown in the footer. This preview choice does not modify the saved global radio setting.

The Radio tab derives its selected preset from `radio_effect`, `signal_quality`, and `dsp_depth`. Clean is the sole bypass state; exact preset values select their named card, while manual values display Custom. The header reads a `TtsStatusSnapshot` supplied by `SitrepPlugin`, distinguishing model download/loading, ready, and actionable error states.

## Audio DSP Chain

`RadioChannel.ProcessBuffer()` runs each sample through:

1. **Highpass** (300 Hz biquad) — removes low-end rumble
2. **Compressor/AGC** — envelope follower, threshold 0.08, ratio 8:1, +2× makeup gain
3. **Soft-clip saturation** — exponential waveshaper
4. **Lowpass** (3 kHz biquad) + **resonant peak** (2.3 kHz peaking, +5 dB)
5. **Noise / hum / flutter / dropouts / crackle** — modulated by `signal_quality` (0.0–1.0)
6. **CVSD bitcrush** — 16 kbps 1-bit delta-sigma encoding

Per-player deterministic DSP variation via `hash_player_name()` (DJB2) → `seed_f32()`. Wet/dry mix via `dsp_depth`.

## Why no external backend?

Historically SITREP shipped as a Rust/Tauri v2 desktop app that communicated with a separate BepInEx plugin over a named pipe. The current DLL-only architecture hooks directly via Harmony inside the game process, eliminating IPC, a separate binary, and installer/update infrastructure. See `git log` for the full conversion history.

## Release Packaging & CI

Release builds are produced by the GitHub Actions workflow `.github/workflows/release-build.yml`. CI obtains game reference assemblies from the free Nuclear Option dedicated server via SteamCMD and reconstructs `NuclearOption_Data/Managed/` + `BepInEx/core/` for the existing `$(NuclearOptionRoot)` HintPaths — no game DLLs are committed.

`CreateDistZip` (Release) stages a flat, NOMM-compatible archive:
`Sitrep.dll` + managed deps + `onnxruntime.dll` (sourced from the OnnxRuntime NuGet `runtimes/win-x64/native/`) + `espeak/` at the zip root. NOMM extracts this into `BepInEx/plugins/Sitrep/`. At startup `SitrepPlugin.EnsureOnnxRuntimeNative()` copies `onnxruntime.dll` from the plugin folder to the game root so the native library is findable; `TtsEngine.FindEspeakBinary` resolves espeak from the `espeak/` folder next to the assembly.

Tag `v*` pushes trigger the workflow and create a GitHub Release with the zip.
