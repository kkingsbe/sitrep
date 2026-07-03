# SITREP — Nuclear Option Chat TTS

## Project Overview

**SITREP** is a Chat TTS companion app for the game *Nuclear Option*. It intercepts in-game chat messages via a BepInEx plugin and reads them aloud using Kokoro TTS, with a cockpit/HUD-themed UI overlay.

### Architecture

```
Game (Nuclear Option)
  ↓ Harmony patch in SitrepPlugin.cs
  ↓ Named pipe \\.\pipe\Sitrep (newline-delimited JSON)
  ↓
pipe.rs (Win32 ReadFile client via CreateFileW/ReadFile)
  ↓ mpsc::channel
  ↓
lib.rs (process_background thread)
  ↓ Per-player voice/DSP lookup, blacklist filtering
  ↓
tts.rs (kokoros TTS → Vec<f32> at 24kHz)
  ↓
audio.rs (rodio playback + multi-stage radio DSP effect)
  ↓
Speaker/headphones
```

The frontend communicates with the backend via **Tauri IPC** (29 invoke commands + 6 event listeners), providing controls for all settings and displaying the chat log in real-time.

### Data Flow

1. **Plugin** (`plugin/SitrepPlugin.cs`): BepInEx plugin hooks `ChatManager` via Harmony. Sends chat JSON over `\\.\pipe\Sitrep`.
2. **Pipe** (`src-tauri/src/pipe.rs`): Win32 named pipe client. Raw `CreateFileW`/`ReadFile`/`CloseHandle`. Reads newline-delimited JSON, sends `PipeMessage` structs via `mpsc::Sender`.
3. **Background Processor** (`src-tauri/src/lib.rs`): `process_background()` thread receives messages, applies blacklist filter, per-player voice/DSP overrides, queues TTS synthesis.
4. **TTS** (`src-tauri/src/tts.rs`): `TtsEngine` wraps `kokoros::TTSKoko` in `Arc<Mutex<Option<TTSKoko>>>`. 28 hardcoded voices. `synthesize()` returns raw `Vec<f32>` at 24kHz.
5. **Audio** (`src-tauri/src/audio.rs`): `AudioPlayer` wraps `rodio::Sink`. `play_with_radio()` runs a full DSP chain: HPF → compressor → saturation → LPF + resonant peak → noise/hum/flutter/dropouts/crackle → CVSD bitcrush. Deterministic per-player variation via DJB2 hash. Wet/dry mix via `dsp_depth`.
6. **Config** (`src-tauri/src/config.rs`): JSON persistence at `%APPDATA%/sitrep/config.json`.
7. **Download** (`src-tauri/src/download.rs`): Streaming download of TTS model files from GitHub releases with progress callbacks.
8. **Frontend** (`src/`): Vanilla JS over Tauri IPC. Init screen → file check → download → TTS load → cockpit UI. Custom voice dropdown with favorites, sliders, toggles, context menu, modals.

---

## Setup Commands

```powershell
# Install JavaScript dependencies
bun install

# Build and install the BepInEx plugin (requires game + .NET Framework 4.8 SDK)
scripts/build-plugin.ps1

# Run the Tauri app in development mode
bun run tauri dev

# Build the Tauri app for production
bun run tauri build
```

### Prerequisites

| Tool | Version | Purpose |
|------|---------|---------|
| [Rust](https://rustup.rs/) | 2021 edition | Tauri v2 backend |
| [Bun](https://bun.sh/) | Latest | JS runtime, package manager |
| .NET Framework 4.8 SDK | 4.8 | C# compiler (`csc.exe`) for plugin |
| [Nuclear Option](https://store.steampowered.com/app/2675620) | Any | Game to hook into |

### TTS Model Files

The app auto-downloads these on first launch from GitHub releases:
- `kokoro-v1.0.onnx` (~170MB)
- `voices-v1.0.bin` (~500MB)

Stored in `%APPDATA%/sitrep/`.

---

## Plugin Development

### Build

```powershell
scripts/build-plugin.ps1
```

Compiles `plugin/SitrepPlugin.cs` → `Sitrep.dll` → game's `BepInEx/plugins/` directory.

The script supports parameters for custom paths:
```powershell
# Custom paths
scripts/build-plugin.ps1 -SourceFile "..." -OutputDir "..." -GameManaged "..." -BepInExDir "..."
```

### Plugin Architecture (`plugin/SitrepPlugin.cs`)

- **BepInPlugin**: `dev.kilo.sitrep`
- **Pipe**: `NamedPipeServerStream` at `\\.\pipe\Sitrep`, single-instance, byte mode
- **Harmony Patches**: Dynamic `UserCode_*` method scanning on `ChatManager`:
  - `OnRpcServer` — server-side chat broadcasts (`msg` type)
  - `OnTargetReceive` — targeted client chat (`target` type, includes player name)
  - `SendChatMessage` — local chat echo (`local` type)
- **JSON Format**: `{"t":"<type>","p":"<player>","m":"<message>","r":<bool>,"d":null}\n`
- **Threading**: Background `AcceptorLoop` thread accepts one client, holds connection. On disconnect, recycles pipe.
- **Safety note** (from code comments): `OnDestroy`/`OnApplicationQuit` intentionally empty — pipe cleanup is left to OS process exit to avoid races with `WaitForConnection`.

---

## Backend — Rust (`src-tauri/src/`)

### Module Map

| File | Lines | Role |
|------|-------|------|
| `lib.rs` | ~680 | Central orchestration, 29 Tauri commands, `process_background()` |
| `pipe.rs` | 235 | Named pipe client (Win32 FFI) |
| `audio.rs` | 560 | `rodio` playback, radio DSP chain |
| `tts.rs` | ~210 | Kokoros TTS wrapper |
| `config.rs` | 98 | JSON settings persistence |
| `download.rs` | 49 | Streaming model downloads |
| `main.rs` | 5 | Entry point, `windows_subsystem = "windows"` on release |

### AppState (`lib.rs:19-28`)

```rust
struct AppState {
    config: RwLock<AppConfig>,
    tts: TtsEngine,
    audio: Arc<Mutex<AudioPlayer>>,
    pipe_client: PipeClient,
    pipe_running: RwLock<bool>,
    msg_tx: Sender<PipeMessage>,
    status_tx: Sender<bool>,
    tts_loaded: RwLock<bool>,
}
```

### Tauri IPC Commands (29 total)

All exposed via `invoke_handler` in `lib.rs:466-500`.

**Voice:**
- `get_available_voices` → `Vec<VoiceInfo>`
- `get_current_voice` → `String`
- `set_voice(voice: String)` → `()`
- `preview_voice(voice: String)` → `()`
- `test_voice(text: String)` → `()`
- `get_favorite_voices` → `Vec<String>`
- `toggle_favorite_voice(voice: String)` → `bool` (returns new state)

**Settings:**
- `get_speed` / `set_speed(speed: f32)` — range 0.5–2.0
- `get_volume` / `set_volume(volume: f32)` — range 0.0–10.0
- `get_radio_effect` / `set_radio_effect(enabled: bool)`
- `get_ui_scale` / `set_ui_scale(scale: f32)` — range 1.0–3.0
- `get_signal_quality` / `set_signal_quality(quality: f32)` — range 0.0–1.0
- `get_dsp_depth` / `set_dsp_depth(depth: f32)` — range 0.0–1.0
- `get_config` → `AppConfig`

**Pipe:**
- `start_pipe` → `()`
- `stop_pipe` → `()`

**Downloads:**
- `check_files` → `{model_exists, voices_exists, model_size, voices_size, model_path, voices_path}`
- `trigger_download` → `()` (emits `download-progress`, `download-complete`, `tts-loaded`)

**Blacklist:**
- `get_blacklisted_players` → `Vec<String>`
- `toggle_blacklist_player(player: String)` → `bool` (returns new state)

**Voice Overrides (per-player):**
- `get_player_voice_overrides` → `HashMap<String, String>`
- `set_player_voice_override(player: String, voice: String)` → `()`
- `remove_player_voice_override(player: String)` → `()`

**DSP Overrides (per-player):**
- `get_player_dsp_overrides` → `HashMap<String, PlayerDspConfig>`
- `set_player_dsp_override(player: String, overrides: PlayerDspConfig)` → `()`
- `remove_player_dsp_override(player: String)` → `()`

**Queue:**
- `get_queue_depth` → `usize`

### Events Emitted to Frontend

| Event | Payload | When |
|-------|---------|------|
| `pipe-status` | `{connected: bool}` | Pipe connect/disconnect |
| `chat-message` | `{msg_type, player, message, voice}` | New chat message received |
| `queue-update` | `{depth: usize}` | TTS queue depth changed |
| `download-progress` | `{file: string, downloaded: u64, total: u64}` | Download progress |
| `download-complete` | `{file: string}` | Single file download finished |
| `tts-loaded` | `{}` | TTS engine fully loaded |
| `speaking` | `{text: string}` | TTS started speaking |
| `error` | `{message: string}` | Error occurred |

### process_background() Loop (`lib.rs:476-605`)

The background thread:
1. Listens for `status_rx` messages → emits `pipe-status`
2. Listens for `msg_rx` messages → emits `chat-message` + enqueues
3. Processes queue one at a time:
   - Skips empty player names
   - Checks blacklist
   - Checks TTS loaded
   - Reads per-player voice override (or falls back to global)
   - Reads per-player DSP override (or generates deterministic from player name hash)
   - Synthesizes via `state.tts.synthesize()`
   - Plays via `audio.play_with_radio()` or `play_samples()`
4. Blocks on `msg_rx.recv_timeout(200ms)` when queue is empty

### Audio DSP Chain (`audio.rs:273-489`)

`RadioChannel` processes audio through these stages:
1. **Highpass filter** (300Hz Biquad) — removes low-end rumble
2. **Compressor/AGC** — envelope follower, threshold at 0.08, ratio 8:1, makeup gain 2x
3. **Soft clip saturation** — exponential waveshaper
4. **Lowpass filter** (3kHz Biquad) + **resonant peak** (2.3kHz peaking +5dB) — band-limits to radio fidelity
5. **Noise floor** (bandpassed white noise), **hum** (400Hz + harmonics), **flutter** (amplitude modulation), **dropouts** (random gain dips), **crackle** (bandpassed impulses) — all modulated by `signal_quality` (0.0–1.0)
6. **CVSD bitcrush** (16kbps emulation) — 1-bit delta-sigma encoding

Per-player deterministic DSP variation via `hash_player_name()` (DJB2) → `seed_f32()`.

### Config Persistence (`config.rs`)

- **Path**: `%APPDATA%/sitrep/config.json`
- **Fields**: `selected_voice`, `speed`, `volume`, `model_path`, `voices_path`, `favorite_voices`, `radio_effect`, `ui_scale`, `blacklisted_players`, `player_voice_overrides`, `signal_quality`, `player_dsp_overrides`, `dsp_depth`
- **Defaults**: voice `af_heart`, speed 1.0, volume 3.0, radio effect on, signal quality 0.7, dsp depth 1.0

### Download (`download.rs`)

- Downloads from `thewh1teagle/kokoro-onnx` GitHub releases
- `ProgressCallback`: `Arc<Mutex<Option<Box<dyn Fn(u64, u64) + Send>>>>`
- Streaming via `reqwest::Response::bytes_stream()` + `tokio::fs::File::write_all()`

---

## Frontend (`src/`)

### File Structure

| File | Lines | Role |
|------|-------|------|
| `index.html` | 227 | Two screens (init + cockpit), 4 modals, Google Fonts |
| `styles.css` | 1254 | HUD theme, Orbitron/Space Grotesk/JetBrains Mono, 40+ CSS custom props |
| `app.js` | 787 | All frontend logic, Tauri IPC calls, event listeners |
| `bridge.js` | 22 | Thin Tauri IPC wrapper (`__bridge.invoke`/`listen`) |

### HUD Theme (`styles.css`)

- **Color scheme**: Dark cockpit background (`#0a0e0f`), phosphor green (`#33ff99`), amber (`#ff9933`), red alerts
- **Typography**: Orbitron (display/headers), Space Grotesk (body), JetBrains Mono (mono/data)
- **Key custom properties**: `--green`, `--amber`, `--red`, `--bg`, `--surface`, `--border`, `--text`, `--text-dim`, `--font-display`, `--font-body`, `--font-mono`

### App Lifecycle (`app.js`)

1. `DOMContentLoaded` → `init()`
2. `checkFiles()` → invoke `check_files`, show model/voice status
3. If files missing → show download button, `startDownload()` → listen for `tts-loaded`
4. If files present → `loadTts()` → listen for `tts-loaded`, invoke `trigger_download` (which loads TTS if not already)
5. → `showCockpit()` → hide init screen, show cockpit
6. → `populateVoices()` → load favorites, rebuild voice dropdown
7. → `loadSettings()` → populate all sliders/toggles from backend

### UI Components

- **Init Screen**: System startup frame with model/voice status, download button, progress bar, loading spinner
- **Status Bar**: Connection indicator (green/red dot), app title, queue badge
- **Comms Config Panel**: Voice selector (custom dropdown with favorites + preview), speed/volume/zoom/signal/DSP sliders, radio toggle, blacklist count, overrides count, test input
- **Mission Log Panel**: Scrollable chat log with timestamps, player names, voice labels. Limited to 200 entries.
- **Context Menu**: Right-click on log entry → blacklist or voice override
- **Modals**: Blacklist management, voice override (per-player), overrides management

### IPC Bridge (`bridge.js`)

```javascript
window.__bridge.invoke('command_name', { arg: val })  // → Promise
window.__bridge.listen('event-name', callback)          // → Promise<unlistenFn>
```

Uses `window.__TAURI_INTERNALS__` directly (no `@tauri-apps/api` import in the app).

---

## Cargo Dependencies (`src-tauri/Cargo.toml`)

| Dependency | Version | Feature |
|------------|---------|---------|
| `tauri` | 2 | `tray-icon` |
| `tauri-plugin-shell` | 2 | — |
| `tauri-plugin-updater` | 2 | Auto-updates from R2 |
| `serde` | 1 | `derive` |
| `serde_json` | 1 | — |
| `rodio` | 0.20 | Audio playback |
| `tokio` | 1 | `sync`, `rt`, `macros` |
| `reqwest` | 0.12 | `stream` |
| `futures-util` | 0.3 | Stream processing |
| `rand` | 0.8 | RNG for DSP |
| `kokoros` | git | Kokoro ONNX TTS |

### Tauri Config (`src-tauri/tauri.conf.json`)

- **Window**: 480×640, centered, always-on-top, transparent, undecorated, skip taskbar, min 400×500
- **CSP**: `null` (disabled)
- **Frontend dist**: `../src` (static HTML served directly, no build step)
- **Bundle**: NSIS (Windows only), currentUser install mode, icon as ICO + PNG
- **Updater**: Active, endpoints point to `sitrep-mod-updates` R2 bucket, signed builds

### Capabilities (`src-tauri/capabilities/`)

| File | Permissions |
|------|-------------|
| `default.json` | `core:default`, `shell:allow-open` |
| `desktop.json` | `updater:default` (Windows/macOS/Linux) |

---

## Code Discovery

When locating code by concept, behavior, or intent — and you do NOT already know the exact symbol, string, file path, or config key — call the **`semantic_search`** tool FIRST, before falling back to `glob`/`grep`.

- **`semantic_search`** — preferred for open-ended questions ("how is X implemented", "where do we handle Y"), cross-cutting concerns, and unfamiliar codebase areas
- **`grep`/`glob`** — use only when you already know the exact identifier or literal to match

## Code Style Guidelines

### Rust
- Follow existing patterns: snake_case for functions/vars, CamelCase for types
- Error handling: return `Result<_, String>` from Tauri commands
- State access: use `tauri::State<'_, AppState>` with `RwLock` for config, `Mutex` for audio
- No `unsafe` except in `pipe.rs` for Win32 FFI
- Audio DSP is in `audio.rs` — add new effects via `RadioChannel`

### JavaScript
- ES5 syntax (no `const`/`let`/arrow functions) — the app targets an older engine
- Single `var` per function
- DOM queries via `document.getElementById()`
- Tauri IPC via `window.__bridge.invoke()` and `window.__bridge.listen()`

### C# (Plugin)
- .NET Framework 4.8
- Harmony postfix patches via `PatchUserCodes` dynamic method scanning
- Named pipe server with `System.IO.Pipes`

### CSS
- CSS custom properties for theme
- BEM-like class naming
- No CSS frameworks — all custom HUD styling

---

## Development Workflow

### Quick Start

```powershell
# Terminal 1: Tauri dev server
bun run tauri dev

# Terminal 2 (if testing plugin): Build plugin
scripts/build-plugin.ps1
```

### Build Order

1. Plugin is standalone — build via `scripts/build-plugin.ps1`, then launch the game
2. Tauri app is standalone — `bun run tauri dev` (or `bun run tauri build`)
3. The two sides connect via named pipe automatically when the game is running

### Important Notes

- The frontend is **static HTML/CSS/JS** — no build step, no bundler. Files in `src/` are served directly by Tauri.
- Window is **transparent and undecorated** — drag region is on `.cockpit`, interactive elements have `data-tauri-drag-region="false"`.
- The app uses `windows_subsystem = "windows"` in release builds to hide the console window.

---

## Testing

There are currently no automated tests. When adding tests:

- **Rust**: Add `#[cfg(test)]` modules in the relevant `src-tauri/src/` files
- **Frontend**: Manual testing via Tauri dev mode
- **Plugin**: Manual testing by launching the game

---

## Build and Deployment

### Plugin

```powershell
scripts/build-plugin.ps1
```

Output: `Sitrep.dll` → game's `BepInEx/plugins/` directory.

### Tauri App

```powershell
# Development
bun run tauri dev

# Production build (signed)
$env:TAURI_SIGNING_PRIVATE_KEY_PATH = "$HOME\.tauri\sitrep.key"
$env:TAURI_SIGNING_PRIVATE_KEY_PASSWORD = "your-key-password"
bun run tauri build
```

Output: `src-tauri/target/release/bundle/nsis/SITREP_<version>_x64-setup.exe`

### Publishing an Update

1. Bump `version` in `tauri.conf.json`
2. Build with signing env vars
3. Run the publish script:
   ```powershell
   bun scripts/publish-release.mjs
   ```
4. The script uploads the installer, signature, and updates `manifest.json` in R2 automatically
5. Users get the update dialog on next launch (auto-checked via `tauri-plugin-updater`)

### Signing Keys

Located at `~/.tauri/sitrep.key` (private) and `~/.tauri/sitrep.key.pub` (public). The private key is used at build time via `TAURI_SIGNING_PRIVATE_KEY_PATH` env var. The public key is baked into `tauri.conf.json` under `plugins.updater.pubkey`.

**Never commit the private key to the repo.**

---

## Design Docs

| File | Purpose |
|------|---------|
| `DESIGN.md` | Design philosophy and visual direction |
| `UI_OVERHAUL.md` | Planned UI improvements |
| `IMPLEMENTATION_PLAN.md` | Implementation roadmap |

---

## Pull Request Guidelines

- **Title format**: `[component] Brief description` (component: plugin, backend, frontend)
- Run `bun run tauri build` to verify no compilation errors
- For plugin changes, run `scripts/build-plugin.ps1` to verify C# compilation
- Keep the AGENTS.md updated when adding new Tauri commands, events, or changing the architecture
