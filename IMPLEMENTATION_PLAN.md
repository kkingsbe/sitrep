# Implementation Plan — SITREP

## Phase 1: Project Scaffolding

### 1.1 Initialize Tauri v2 project
- Set up `src-tauri/` with minimal config targeting Windows
- Use vanilla HTML/JS frontend

**Files to create:**
- `src-tauri/Cargo.toml`
- `src-tauri/tauri.conf.json`
- `src-tauri/build.rs`
- `src-tauri/src/main.rs`
- `src/index.html`
- `src/styles.css`
- `src/app.js`
- `package.json`

### 1.2 Create project structure
```
src/
  index.html
  styles.css
  app.js
src-tauri/
  Cargo.toml
  tauri.conf.json
  build.rs
  capabilities/default.json
  icons/
  src/
    main.rs
    lib.rs
    tts.rs
    pipe.rs
    audio.rs
    config.rs
    download.rs
```

---

## Phase 2: Core Backend Modules

### 2.1 `config.rs` — Settings Persistence
- Struct `AppConfig` with `serde` derive
- `ConfigManager` with `load()` and `save()` methods
- Default paths: `%APPDATA%/sitrep/`

### 2.2 `download.rs` — Model/Voice Downloader
- `async fn download_file(url, dest, on_progress)` using `reqwest`
- URLs from kokoros defaults

### 2.3 `tts.rs` — Kokoros TTS Wrapper
- Struct `TtsEngine` wrapping `TTSKoko` behind `Arc<Mutex<>>`
- `synthesize(text, voice, speed)` -> `Result<Vec<f32>>`

### 2.4 `pipe.rs` — Named Pipe Client
- `PipeClient` with Win32 named pipe connection via `windows-sys`
- JSON parsing with `serde_json`
- Reconnection: on disconnect/error, wait 3s and retry

### 2.5 `audio.rs` — rodio Audio Playback
- `AudioPlayer` with `play_samples`, `stop`, `queue_depth`
- `FloatWaveSource` implementing `rodio::Source`

### 2.6 `lib.rs` — Tauri Commands
- Register all commands and state management

---

## Phase 3: Frontend

### 3.1 `index.html` — Minimal HUD-themed page
### 3.2 `styles.css` — Dark cockpit theme
### 3.3 `app.js` — Wire UI to Tauri commands/events

---

## Phase 4: Message FIFO Queue

### 4.1 Remove `sink.stop()` from audio.rs
### 4.2 Implement two-stage queue in `lib.rs`:
- `VecDeque<PipeMessage>` as message FIFO
- `synthesizing` flag serializing TTS inference
- Loop structure draining channels and processing queue
### 4.3 Frontend — queue-update events

---

## Phase 5: Integration & Polish

### 5.1 Startup: load config → check files → init TTS → populate voices → auto-start pipe
### 5.2 Error handling: GUI error display, auto-retry pipe, skip failed TTS
### 5.3 Exit: stop pipe, save config, clean shutdown

---

## Phase 6: Features

### 6.1 Radio Effect
- Squelch generation, bandpass filter, play_with_radio()
- Toggle in config and UI

### 6.2 Favorite Voices
- Star button, sorted dropdown, persisted

### 6.3 TTS Blacklist
- Context menu on log entries
- Management modal

### 6.4 Per-Player Voice Overrides
- Assign voice per player via context menu
- Persisted in config with HashMap

---

## Phase 7: Cleanup

- Remove old bun exploration code
- Update README with Rust build instructions
- Document dependency requirements
