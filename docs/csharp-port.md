# C# Port: Full Native Rewrite

With **KokoroSharp** on NuGet, the entire backend (TTS + audio + pipe + config + downloads) can run directly in C# as a single BepInEx plugin — no Rust process, no inter-process pipe needed.

## Component Mapping

| Component | Rust (current) | C# Equivalent |
|-----------|---------------|---------------|
| **TTS synthesis** | `kokoros` crate wrapping Kokoro ONNX via `ort` | **KokoroSharp** (NuGet, v0.6.7+) — pure C# ONNX Runtime wrapper for the same model files |
| **Audio playback** | `rodio` (cpal + symphonia) | **NAudio** — `WasapiOut` + `ISampleProvider` chain |
| **Radio DSP** | Custom `RadioChannel` (Biquad HPF/LPF, compressor, saturation, noise, hum, flutter, dropouts, crackle, CVSD bitcrush) | NAudio has `BiQuadFilter` built-in. Roll custom `ISampleProvider` for compressor, saturation, noise effects — or implement same DSP logic directly |
| **Named pipe** | Raw Win32 FFI (`CreateFileW`/`ReadFile`) via `pipe.rs` | **`System.IO.Pipes`** — same `NamedPipeClientStream` used server-side in the plugin already (but pipe goes away entirely in a single-process model) |
| **Config persistence** | `serde_json` → `%APPDATA%/sitrep/config.json` | **`System.Text.Json`** → same path |
| **Model downloads** | `reqwest` streaming with progress callbacks | **`HttpClient`** + `HttpCompletionOption.ResponseHeadersRead` + `Stream.CopyToAsync` |

## Architecture Change

### Current (two processes)
```
Game (Nuclear Option)
  └─ BepInEx plugin (C#)
       └─ Named pipe server → \\.\pipe\Sitrep
                                │
  Tauri app (Rust)              │
  └─ pipe.rs ───────────────────┘
  └─ tts.rs (kokoros)
  └─ audio.rs (rodio + DSP)
  └─ config.rs
```

### Proposed (single process, in-game UI)
```
Game (Nuclear Option)
  └─ BepInEx plugin (C#)
       ├─ Harmony patches (unchanged)
       ├─ KokoroSharp (TTS)
       ├─ NAudio (playback + DSP)
       ├─ System.Text.Json (config)
       └─ Unity uGUI canvas (chat overlay, no external window)
```

## NuGet Packages Needed

- **KokoroSharp.CPU** (or .GPU/.DirectML for GPU) — TTS inference
- **NAudio** — audio playback and DSP chain
- No pipe package needed (pipe goes away)

## UI Options

The chat overlay can be rendered in two ways:

### Option A: In-Game uGUI (Recommended for C# port)

Render the chat log as a uGUI canvas inside the Unity game window — no separate process needed. Mods like MissileETA and no-autopilot-mod already prove this pattern works for overlay HUD elements.

```csharp
private GameObject CreateChatOverlay()
{
    var canvas = new GameObject("SitrepCanvas", typeof(Canvas), typeof(CanvasScaler));
    canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
    DontDestroyOnLoad(canvas);

    var log = new GameObject("ChatLog", typeof(Text));
    log.transform.SetParent(canvas.transform, false);
    var text = log.GetComponent<Text>();
    text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
    text.color = new Color(0.2f, 1f, 0.6f, 0.9f);
    text.fontSize = 14;
    // ... populate via Harmony patch callbacks
    return canvas;
}
```

**Pros**: No separate process, no IPC, no window management, more immersive (part of game HUD)
**Cons**: Can't render outside the game window, limited to Unity's rendering context

### Option B: External Transparent Window (Current approach)

Keep the Tauri overlay, or swap to a simpler WinForms/WPF window with `WS_EX_TRANSPARENT` / `WS_EX_LAYERED`. IPC becomes a lightweight named pipe or localhost socket.

**Pros**: Full control over rendering, can persist when game loses focus
**Cons**: Requires inter-process communication, separate window management, more deployment complexity

### Component Map (with embedded UI)

| Component | Current (Rust) | Proposed (C# in-process) |
|-----------|---------------|--------------------------|
| **Harmony patches** | C# plugin | Same (unchanged) |
| **Chat pipe/TCP** | TCP → Rust | None (direct call) |
| **TTS synthesis** | `kokoros` crate | KokoroSharp |
| **Audio playback** | rodio | NAudio |
| **Radio DSP** | `RadioChannel` | NAudio `ISampleProvider` chain |
| **Config persistence** | serde_json | System.Text.Json |
| **Model downloads** | reqwest | HttpClient |
| **UI overlay** | Tauri (Rust/JS) | Unity uGUI canvas, or lightweight external window |
