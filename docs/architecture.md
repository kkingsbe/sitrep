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
2. **MessageQueue** (`src/Core/MessageQueue.cs`): Background thread. `Enqueue` captures an immutable `SpeechJob` snapshot (message + resolved voice, blacklist state, copied per-player DSP override, scalar settings) synchronously, then the worker synthesizes and plays each job. `RunTts=false` messages still raise the overlay event but never reach synthesis. Each job is wrapped in an exception boundary so one failure reports via `OnError` and cannot stop later jobs. `Dispose` cancels the queue token, calls `CancelActiveRun` on the engine, wakes the worker, and joins it (5 s diagnostic timeout) before any native resource is torn down. The engine reference can be replaced after a first-run model download completes.
3. **TtsEngine** (`src/Tts/TtsEngine.cs`): Kokoro ONNX pipeline — loads voice embeddings from a ZIP of NPY files, phonemizes text via the bounded `EspeakPhonemizer` child process, batches long token streams, runs cancellable `session.Run()` inference (`RunOptions.Terminate` wired to the caller token), and returns `float[]` at 24 kHz. The style row fed to each batch is selected by that batch's unpadded token count.
4. **Audio** (`src/Audio/AudioPlayer.cs`): NAudio `WaveOutEvent` playback. PCM is written into a bounded `BufferedWaveProvider` through `BufferedAudioWriter.WriteAll`, which applies producer backpressure (`DiscardOnBufferOverflow` is off — audio is never silently dropped) and observes cancellation/disposal. `RadioChannel.cs` provides the multi-stage radio DSP chain with per-player overrides resolved deterministically.
5. **Config** (`src/Config/AppConfig.cs`): JSON persistence at `%APPDATA%/sitrep/config.json`. `CreateSpeechJob` captures settings at enqueue time so the worker never reads mutable collections.
6. **Download** (`src/Download/ModelDownloader.cs`): Downloads TTS model files from GitHub releases to a unique same-directory `.download` temp file, validates exact size and SHA-256 (`ModelResource`), then atomically replaces the destination. Model initialization and downloads run on background tasks that observe the plugin lifetime token.
7. **UI**: uGUI `ChatOverlay` (in-game chat log canvas) + tabbed uGUI `SettingsPanel` comms console (voice browser, radio DSP, player overrides, overlay controls). `UiPresentationPolicy` owns deterministic preview, preset, and engine-status presentation rules without depending on Unity.

## Component Layout

| Path | Role |
|------|------|
| `plugin/SitrepPlugin.cs` | Plugin entry point, `[BepInPlugin]`, Harmony setup |
| `plugin/src/MyPluginInfo.cs` | Assembly metadata (replaces `BepInEx.PluginInfoProps`) |
| `plugin/src/Audio/AudioPlayer.cs` | `WaveOutEvent` wrapper implementing `IAudioPlayer`; lossless bounded buffering |
| `plugin/src/Audio/BufferedAudioWriter.cs` | Backpressure writer for `BufferedWaveProvider` (never discards PCM) |
| `plugin/src/Audio/BiquadFilter.cs` | HP/LP/BP/Peaking biquad IIR filter |
| `plugin/src/Audio/CvsdCodec.cs` | 16 kbps CVSD bitcrush emulation |
| `plugin/src/Audio/IAudioPlayer.cs` | Cancellable playback seam (worker + tests) |
| `plugin/src/Audio/RadioChannel.cs` | Full DSP chain with all per-player overrides applied |
| `plugin/src/Config/AppConfig.cs` | JSON-serialized config model + `CreateSpeechJob` snapshot |
| `plugin/src/Config/PlayerDspConfig.cs` | Per-player DSP override model (`Copy()` for worker snapshots) |
| `plugin/src/Core/ITtsEngine.cs` | Cancellable synthesis seam (worker + tests) |
| `plugin/src/Core/MessageQueue.cs` | Immutable `SpeechJob` queue + background processing loop, failure isolation, cooperative shutdown |
| `plugin/src/Core/SpeechJob.cs` | Immutable per-message settings snapshot |
| `plugin/src/Core/TtsLoadCoordinator.cs` | Unity-free `TtsLoadResult`/coordinator for background TTS init |
| `plugin/src/Core/VoiceResolver.cs` | Per-player voice/DSP override resolution + DJB2 hash seeding |
| `plugin/src/Download/ModelDownloader.cs` | Verified, atomic GitHub release asset installer |
| `plugin/src/Download/ModelResource.cs` | Versioned asset metadata (URL, size, SHA-256) + validation |
| `plugin/src/Tts/EspeakPhonemizer.cs` | Bounded, cancellable espeak-ng child-process phonemizer |
| `plugin/src/Tts/TokenBatcher.cs` | Lossless token batching for the model's 510-token limit |
| `plugin/src/Tts/TtsEngine.cs` | Kokoro ONNX pipeline + batching + cancellable runs |
| `plugin/src/Tts/VoiceEmbedding.cs` | NPY-shape-preserving style rows (row = token count) |
| `plugin/src/Tts/VoiceMetadata.cs` | 28 hardcoded voice definitions |
| `plugin/src/Ui/ChatOverlay.cs` | uGUI cockpit/HUD chat log overlay (max 200 entries, auto-scroll) |
| `plugin/src/Ui/SettingsPanel.cs` | Tabbed uGUI comms console for voice, radio, players, and overlay settings |
| `plugin/src/Ui/UiFactory.cs` | Reusable programmatic uGUI control builders for the comms console |
| `plugin/src/Ui/UiPresentationPolicy.cs` | Unity-free preview-mode, radio-preset, and TTS-status presentation rules |
| `plugin/test/TtsTest/` | Standalone TTS + DSP test harness (links plugin sources) |
| `plugin/test/Sitrep.UiContractTests/` | .NET 8 contract tests for Unity-free UI presentation rules |
| `plugin/test/Sitrep.TtsWorkflowTests/` | .NET 8 contract tests for the TTS workflow (queue, embedding, batching, backpressure, espeak paths, verified downloads, shutdown, load coordinator, DSP overrides) |

## Settings Console State Flow

`SettingsPanel` owns a session-only Clean/Radio preview mode. Both the footer Preview action and each voice-row speaker pass an explicit radio override through `SitrepPlugin.TestVoice` to `MessageQueue`, so samples always use the mode shown in the footer. This preview choice does not modify the saved global radio setting.

The Radio tab derives its selected preset from `radio_effect`, `signal_quality`, and `dsp_depth`. Clean is the sole bypass state; exact preset values select their named card, while manual values display Custom. `squelch_volume` scales the pre/post static burst independently of the preset mapping, so preset cards stay highlighted while it is adjusted. The header reads a `TtsStatusSnapshot` supplied by `SitrepPlugin`, distinguishing model download/loading, ready, and actionable error states.

## Audio DSP Chain

`RadioChannel.ProcessBuffer()` runs each sample through:

1. **Highpass** (300 Hz biquad) — removes low-end rumble
2. **Compressor/AGC** — envelope follower, threshold 0.08, ratio 8:1, +2× makeup gain
3. **Soft-clip saturation** — exponential waveshaper
4. **Lowpass** (3 kHz biquad) + **resonant peak** (2.3 kHz peaking, +5 dB)
5. **Noise / hum / flutter / dropouts / crackle** — modulated by `signal_quality` (0.0–1.0)
6. **CVSD bitcrush** — 16 kbps 1-bit delta-sigma encoding

Per-player deterministic DSP variation via `hash_player_name()` (DJB2) → `seed_f32()`. All four per-player offsets — `filter`, `noise floor`, `hum`, and `drive` — are resolved once in the channel constructor from explicit overrides (clamped to 0..1) or the player-derived seed, and every one is applied to its stage. Wet/dry mix via `dsp_depth`. Each transmission is wrapped in a bandpassed static burst (`GenerateSquelch`) scaled by `squelch_volume` (0.0–1.0), with a short click at the leading edge.

## Reliability Invariants

These are enforced by the contract suite (`plugin/test/Sitrep.TtsWorkflowTests/`) and must not regress:

- `RunTts=false` messages still reach the overlay but never reach synthesis.
- Queue jobs contain immutable configuration snapshots captured at enqueue time; the worker never reads live `List`/`Dictionary` instances.
- A failed job reports one error and does not terminate the worker; later jobs still speak.
- Kokoro style row equals the unpadded token count for each batch (model limit 510 + 2 pads).
- NAudio uses a bounded buffer with producer backpressure (`DiscardOnBufferOverflow` off); PCM is never discarded.
- espeak and ONNX runs observe the plugin lifetime token; both are cancellable during an F6 ScriptEngine reload.
- Shutdown stops the worker (and cancels the active native run) before audio/session disposal.
- Model files are accepted only after exact size and SHA-256 validation and are installed atomically; a corrupt or partial asset is never treated as installed.

## Why no external backend?

Historically SITREP shipped as a Rust/Tauri v2 desktop app that communicated with a separate BepInEx plugin over a named pipe. The current DLL-only architecture hooks directly via Harmony inside the game process, eliminating IPC, a separate binary, and installer/update infrastructure. See `git log` for the full conversion history.

## Release Packaging & CI

Release builds are produced by the GitHub Actions workflow `.github/workflows/release-build.yml`. CI obtains game reference assemblies from the free Nuclear Option dedicated server via SteamCMD and reconstructs `NuclearOption_Data/Managed/` + `BepInEx/core/` for the existing `$(NuclearOptionRoot)` HintPaths — no game DLLs are committed.

`CreateDistZip` (Release) stages a flat, NOMM-compatible archive:
`Sitrep.dll` + managed deps + `onnxruntime.dll` (sourced from the OnnxRuntime NuGet `runtimes/win-x64/native/`) + `espeak/` at the zip root. NOMM extracts this into `BepInEx/plugins/Sitrep/`. At startup `SitrepPlugin.EnsureOnnxRuntimeNative()` copies `onnxruntime.dll` from the plugin folder to the game root so the native library is findable. `EspeakPhonemizer.FindEspeakBinary` resolves espeak from the explicit root passed by `SitrepPlugin` — the `espeak/` folder next to the assembly (or `BepInEx/plugins/espeak/` under ScriptEngine where `Assembly.Location` is empty) — with `%APPDATA%/sitrep/espeak` and `PATH` as fallbacks.

Tag `v*` pushes trigger the workflow and create a GitHub Release with the zip.
