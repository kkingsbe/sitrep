# Research: Architecture Simplification

This directory contains research on simplifying the SITREP architecture by eliminating the Rust backend and improving the development workflow.

## Documents

| Doc | Topic | Link |
|-----|-------|------|
| **C# Port Feasibility** | Replacing Rust TTS + audio + pipe with KokoroSharp + NAudio in-process | [csharp-port.md](./csharp-port.md) |
| **Live Reload** | Hot-reloading the BepInEx plugin without restarting the game | [live-reload.md](./live-reload.md) |
| **Open Source Mods** | Existing Nuclear Option mod ecosystem and key repos | [open-source-mods.md](./open-source-mods.md) |
| **Modding Guide** | Engine details, setup, workflow, and community resources | [modding-guide.md](./modding-guide.md) |
| **Mod Patterns** | Code patterns extracted from 15+ open source mods | [mod-patterns.md](./mod-patterns.md) |

## Summary

All documents converge on a simplified architecture:

```
Current:  Game → BepInEx plugin (TCP) → Rust (TTS + audio + pipe)
Future:   Game → BepInEx plugin (KokoroSharp + NAudio) → speakers
```

- **KokoroSharp** (NuGet) eliminates the need for a separate Rust TTS process
- **ScriptEngine** + proper `OnDestroy()` cleanup eliminates game restarts during plugin development
- The Rust backend (`src-tauri/`) would remain only for the optional UI overlay, which can be replaced by an in-game Unity uGUI canvas (used by MissileETA, no-autopilot-mod, etc.)
- The game is **Unity Mono** (not IL2CPP), making BepInEx + Harmony modding straightforward
- **Mursisru** is the most prolific mod author (15+ repos); **nikkorap** also has a notable mod collection
- No other public mod hooks `ChatManager` — SITREP's approach is novel
- No mod creates an external transparent overlay — all UI renders inside the game window via uGUI or IMGUI
