# Enhanced Radio Effect — Design & Implementation Plan

## Overview

Extend the existing DSP chain in `audio.rs` with 7 new stages (continuous noise floor, compressor/AGC, PTT clicks, 400 Hz hum, resonant peak, signal-quality macro, CVSD bitcrush, per-player variation) behind a `RadioChannel` struct. Add frontend signal-quality slider, per-player DSP config, and distance field in the named-pipe protocol.

## Files to Modify

| File | Changes |
|------|---------|
| `src-tauri/src/audio.rs` | Major rewrite: `RadioChannel` struct, `Compressor`, `NoiseGenerator`, `CvsdCodec`, extended squelch, PTT clicks, signal quality modulation, per-player seeding |
| `src-tauri/src/config.rs` | Add `signal_quality: f32` (default 0.7), `PlayerDspConfig` struct, `player_dsp_overrides: HashMap<String, PlayerDspConfig>` |
| `src-tauri/src/lib.rs` | Add 6 Tauri commands (signal quality + player DSP overrides), update `test_voice` and `process_background` to pass player name + DSP params |
| `src-tauri/src/pipe.rs` | Add `distance: Option<f32>` to `PipeMessage` |
| `plugin/SitrepPlugin.cs` | Derive distance from game state in `SendToAll` |
| `src/index.html` | Add signal-quality slider row to comms panel |
| `src/app.js` | Wire up signal quality slider load/save/events |
| `src/styles.css` | Styles for signal quality slider (reuses existing patterns) |

## Proposed Signal Chain

```
Kokoro TTS output (24 kHz mono)
    │
    ▼
HP 300 Hz (existing Biquad)
    │
    ▼
Compressor / AGC (new — feed-forward, 8:1 ratio, fast attack)
    │
    ▼
Soft-clip saturation (existing, now fed a consistently hot signal)
    │
    ▼
LP 3 kHz + resonant peak 2.3 kHz (modified Biquad, Q≈2, +4–6 dB)
    │
    ▼
Mix in: continuous noise floor (bandpass 1 kHz) + 400 Hz hum + 800 Hz harmonic
         + crackle/flutter/dropouts, all scaled by signal_quality & player seed
    │
    ▼
CVSD bitcrush (new — 1-bit delta modulation @ ~16 kbit/s)
    │
    ▼
Squelch bursts (existing, now continuous noise bed) + PTT click transients (new)
    │
    ▼
Volume multiply → FloatWaveSource → rodio Sink
```

## Key Types

### `RadioChannel` struct (audio.rs)
```rust
pub struct RadioChannel {
    sample_rate: f32,
    highpass: Biquad,
    lowpass: Biquad,
    resonant_peak: Biquad,
    compressor: Compressor,
    cvsd_codec: CvsdCodec,
    // Set per-utterance
    signal_quality: f32,
    player_seed: PlayerSeed,
}
```

### `PlayerDspConfig` (config.rs)
```rust
pub struct PlayerDspConfig {
    pub voice_id: Option<String>,         // folded from voice overrides
    pub filter_offset: Option<f32>,       // -1..1, ±10% corner freq shift
    pub noise_floor_offset: Option<f32>,
    pub hum_offset: Option<f32>,
    pub drive_offset: Option<f32>,
}
```

### `PipeMessage` (pipe.rs)
```rust
pub struct PipeMessage {
    pub msg_type: String,
    pub player: String,
    pub message: String,
    pub run_tts: bool,
    pub distance: Option<f32>,  // NEW
}
```

## Implementation Order

### Phase 1: RadioChannel struct + config
1. Add `signal_quality` + `PlayerDspConfig` + `player_dsp_overrides` to `AppConfig`
2. Build `RadioChannel` struct with existing HP/LP/saturation chain moved inside
3. Update `AudioPlayer::play_with_radio` to use `RadioChannel`

### Phase 2: DSP stages (in impact order)
4. Continuous noise floor (reuse squelch bandpass generator, continuous for utterance length)
5. Feed-forward compressor/AGC (envelope follower, 8:1 ratio, makeup gain)
6. PTT click transients + 400 Hz hum + 800 Hz harmonic
7. Resonant peak (modify LP stage: peaking biquad @ 2.3 kHz, Q=2, +4–6 dB)
8. Signal-quality macro (dropouts, crackle, flutter driven by single parameter)
9. CVSD bitcrush (encode then decode @ ~16 kbit/s)

### Phase 3: Per-player + distance
10. Per-player seeding (hash player name → deterministic variation of filter/noise/hum/drive)
11. Distance field in `PipeMessage` + C# plugin
12. Wire distance → signal_quality modulation in `process_background`

### Phase 4: Frontend
13. Signal-quality slider in HTML + CSS
14. Tauri commands for get/set signal_quality
15. Wire slider events in app.js

## Validation

- `cargo build` must pass at each phase
- Manual test: `test_voice` command produces audibly different output with new chain vs old
- Manual test: signal quality slider changes noise/crackle level in real-time
- Manual test: different player names produce slightly different DSP character
