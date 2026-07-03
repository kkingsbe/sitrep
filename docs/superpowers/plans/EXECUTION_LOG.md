# Execution Log: Linux Support

**Plan File:** `./docs/superpowers/plans/2026-07-03-linux-support.md`
**Started:** 2026-07-03 13:10
**Last Updated:** 2026-07-03 13:10
**Status:** Completed

## Progress Summary

| # | Subtask | Status |
|---|---------|--------|
| 1 | Rewrite pipe.rs — Win32 named pipe → TCP client | ✅ Done |
| 2 | Rewrite SitrepPlugin.cs — NamedPipeServerStream → TcpListener | ✅ Done |
| 3 | Cross-platform config paths in config.rs + add dirs crate | ✅ Done |
| 4 | Platform-gate Steam detection + executable names in lib.rs | ✅ Done |
| 5 | Update tauri.conf.json bundle targets + main.rs | ✅ Done |
| 6 | Update publish-release.mjs for Linux artifacts | ✅ Done |

## Session Log

### Session 1: 2026-07-03 13:10
**Subtasks:** All 6
**Files Changed:**
- `src-tauri/src/pipe.rs` — Full rewrite: Win32 FFI → TCP client on 127.0.0.1:49152
- `plugin/SitrepPlugin.cs` — NamedPipeServerStream → TcpListener on 127.0.0.1:49152
- `src-tauri/Cargo.toml` — Added `dirs = "6.0"` dependency
- `src-tauri/src/config.rs` — Platform-gated `dirs_or_default()`: `%APPDATA%` on Windows, XDG config dir on Linux
- `src-tauri/src/lib.rs` — Gated `read_registry` behind `#[cfg(target_os = "windows")]`, added Linux Steam path detection, made game exe name platform-aware in `set_game_path`
- `src-tauri/tauri.conf.json` — Added appimage/deb/rpm bundle targets + Linux config
- `src-tauri/src/main.rs` — Gated `windows_subsystem` with `target_os = "windows"`
- `scripts/publish-release.mjs` — Platform-aware installer paths, conditional plugin build, cross-platform `buildTauriApp`, added linux-x86_64 to manifest

**Verification:** `cargo check -p sitrep` passes on Windows with 0 errors (4 pre-existing warnings).

**Summary:** All 6 tasks implemented. The app now uses TCP (127.0.0.1:49152) instead of Win32 named pipes, uses XDG config dirs on Linux, has platform-gated Steam detection, and Linux bundle targets in Tauri config. The publish script is cross-platform.
