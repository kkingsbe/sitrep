# SITREP — Rust/Tauri Architecture

## Overview

Rust/Tauri v2 companion app for Nuclear Option that reads in-game chat from a named pipe, runs TTS via Kokoro, and plays audio through speakers. Frontend is a cockpit/HUD-themed UI.

## Architecture

```
┌─────────────────────────────────────────────────┐
│                  Tauri Frontend                  │
│  (HTML/CSS/JS — voice dropdown, status, test)    │
├─────────────────────────────────────────────────┤
│              Tauri Rust Backend                   │
│  ┌─────────┐  ┌──────────┐  ┌─────────────────┐ │
│  │  pipe.rs │  │  tts.rs  │  │   audio.rs      │ │
│  │ (named   │  │(Kokoros) │  │   (rodio)       │ │
│  │  pipe    │  │          │  │                  │ │
│  │  client) │  │          │  │                  │ │
│  └────┬─────┘  └────┬─────┘  └────────┬────────┘ │
│       │              │                 │          │
│       └──────┬───────┘                 │          │
│              │ audio samples           │          │
│              └─────────────────────────┘          │
│                                                    │
│  ┌──────────┐  ┌─────────────┐  ┌───────────────┐ │
│  │config.rs │  │download.rs  │  │  lib.rs        │ │
│  │ (settings│  │(model/voice │  │  (Tauri cmds)  │ │
│  │  persis- │  │ download)   │  │                │ │
│  │  tence)  │  │             │  │                │ │
│  └──────────┘  └─────────────┘  └───────────────┘ │
├─────────────────────────────────────────────────┤
│              Named Pipe ─── Sitrep               │
│           ─── NuclearOption (game) ───────────── │
└─────────────────────────────────────────────────┘
```

## Component Details

### 1. `pipe.rs` — Named Pipe Client
- **Protocol**: JSON lines (`\n` delimited) over `\\.\pipe\Sitrep`
- **JSON format**: `{"t":"type","p":"player","m":"message","r":bool}`
  - `t`: type (`"msg"`, `"local"`, `"target"`)
  - `p`: player name
  - `m`: message text
  - `r`: run TTS flag
- **Behavior**: Retry connection every 3s on error/close
- **Trigger**: On receiving a message with `r: true` (or all messages), enqueue for TTS

### 2. `tts.rs` — Kokoros Wrapper
- **Model**: `TTSKoko::new(model_path, voices_path).await`
- **Voices**: `get_available_voices()` returns sorted list from loaded `.npz`
- **Inference**: `tts_raw_audio(text, "en-us", voice_name, speed, ...)` -> `Vec<f32>` (24kHz mono PCM)
- **Concurrency**: Single model instance, locked behind `Arc<Mutex<>>`
- **Model files**: Stored in app data directory (`%APPDATA%/sitrep/`)

### 3. `audio.rs` — rodio Playback
- **Output stream**: Single `rodio::OutputStream` shared across the app
- **Playback**: `rodio::Sink` for queue management
- **Format**: Convert `Vec<f32>` to `rodio::Source` (24kHz, mono, f32)
- **Queue**: Append-only via `sink.append()` — never call `sink.stop()` so audio plays sequentially
- **Depth**: Reported via `sink.len()`

### 4. `download.rs` — Model/Voice Downloader
- **Model URL**: `https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/kokoro-v1.0.onnx`
- **Voices URL**: `https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/voices-v1.0.bin`
- **Mechanism**: Stream download with progress reporting to frontend via Tauri events

### 5. `config.rs` — Settings Persistence
- **Format**: JSON file in app data directory
- **Fields**: `selected_voice`, `speed`, `volume`, `radio_effect`, `ui_scale`, `favorite_voices`, `blacklisted_players`, `player_voice_overrides`

### 6. `lib.rs` — Tauri Commands & Events

Commands: `get_available_voices`, `get_current_voice`, `set_voice`, `get_speed`, `set_speed`, `get_volume`, `set_volume`, `start_pipe`, `stop_pipe`, `test_voice`, `get_config`, `check_files`, `trigger_download`, `get_queue_depth`, `get_radio_effect`, `set_radio_effect`, `get_favorite_voices`, `toggle_favorite_voice`, `get_ui_scale`, `set_ui_scale`, `get_blacklisted_players`, `toggle_blacklist_player`, `get_player_voice_overrides`, `set_player_voice_override`, `remove_player_voice_override`

Events: `pipe-status`, `queue-update`, `chat-message`, `speaking`, `download-progress`, `download-complete`, `tts-loaded`, `error`

## Data Flow

```
Game sends chat msg
  → BepInEx plugin intercepts
    → Writes JSON to named pipe
      → Rust pipe.rs reads JSON line
        → Parses message
          → If should TTS: enqueue in tts.rs
            → Kokoros generates audio samples (Vec<f32>)
              → audio.rs plays via rodio Sink
```

## Message FIFO Queue

Overlapping messages handled via a two-stage queue:

```
Pipe message received
  → Push to VecDeque<PipeMessage> (message FIFO)
    → Pop one at a time in background loop
      → synthesize TTS (blocking, serialized)
        → append samples to rodio Sink (never stop/clear)
          → rodio plays sequentially, automatically
```

## Radio Effect

Toggleable effect wrapping TTS audio with static squelch bursts and band-limited filter simulating voice through a radio speaker.

## Favorite Voices

Star toggle next to voice dropdown sorts favorites to top and persists across sessions.

## TTS Blacklist

Right-click context menu on log entries to blacklist/unblacklist players. Blacklisted messages still appear in log but skip TTS synthesis.

## Per-Player Voice Overrides

Assign specific voices to individual players via context menu. Overrides are persisted in config and applied when that player sends a message.
