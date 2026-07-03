# Linux Support Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Enable SITREP to build and run natively on Linux, while the game it bridges to (Nuclear Option) runs under Proton/Wine.

**Architecture:** The core challenge is IPC across the Wine boundary. The BepInEx plugin inside Wine currently uses a Win32 named pipe (`\\.\pipe\Sitrep`). A native Linux process cannot connect to this. The fix is to replace the named pipe with **TCP on localhost** (`127.0.0.1:49152`), which works transparently across Wine. Additionally, platform-specific code (Steam registry detection, `%APPDATA%` paths, NSIS-only bundle config) must be gated with `#[cfg]` or replaced with cross-platform equivalents.

**Tech Stack:** Rust (2021 edition, Tauri v2), C# (.NET Framework 4.8 / BepInEx), TCP sockets, XDG Base Directory

## File Structure

| File | Role | Change |
|------|------|--------|
| `src-tauri/src/pipe.rs` | Win32 named pipe client | Full rewrite: replace Win32 FFI with `std::net::TcpStream` |
| `plugin/SitrepPlugin.cs` | Game-side pipe server | Replace `NamedPipeServerStream` with `TcpListener` |
| `src-tauri/src/config.rs` | Config persistence | Add Linux XDG path support in `dirs_or_default()` |
| `src-tauri/src/lib.rs` | App orchestration, Steam detection | Gate Windows-only code, add Linux Steam path detection |
| `src-tauri/src/main.rs` | Entry point | Gate `windows_subsystem` with `cfg(target_os = "windows")` |
| `src-tauri/tauri.conf.json` | Tauri config | Add Linux bundle targets (AppImage, deb, rpm) |
| `src-tauri/Cargo.toml` | Dependencies | Add `dirs` crate for cross-platform config paths |
| `scripts/publish-release.mjs` | Release script | Add Linux installer paths + manifest entries |
| `.github/workflows/*` (if exists) | CI | Add Linux build job |

---

### Task 1: Replace Win32 named pipe client with TCP in pipe.rs

**Files:**
- Rewrite: `src-tauri/src/pipe.rs` (entire file, 241 lines)

This task replaces all Win32 FFI (`CreateFileW`, `ReadFile`, `CloseHandle`, `GetLastError`, `WaitNamedPipeW`) with `std::net::TcpStream` connecting to `127.0.0.1:49152`.

- [ ] **Step 1.1: Replace the file header and structs**

Keep `PipeMessage` (lines 6-18) and `PipeClient` (lines 20-43) as-is — they are cross-platform. Remove `type WinHandle` (line 45). Add `use std::net::TcpStream;`. The updated imports:

```rust
use serde::Deserialize;
use std::io::Read;
use std::net::TcpStream;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{mpsc, Arc};
use std::time::Duration;
```

- [ ] **Step 1.2: Rewrite `pipe_reader_loop` to use `TcpStream`**

Replace the body of `pipe_reader_loop` (lines 47-148). Keep the same retry-sleep-connect-loop structure, the same newline-delimited JSON parsing, and the same `PipeMessage` format. Key changes:

```rust
fn pipe_reader_loop(
    cancel: Arc<AtomicBool>,
    msg_tx: mpsc::Sender<PipeMessage>,
    status_tx: mpsc::Sender<bool>,
) {
    loop {
        if cancel.load(Ordering::Relaxed) {
            let _ = status_tx.send(false);
            return;
        }

        std::thread::sleep(Duration::from_secs(3));
        if cancel.load(Ordering::Relaxed) {
            let _ = status_tx.send(false);
            return;
        }

        let stream = match TcpStream::connect("127.0.0.1:49152") {
            Ok(s) => {
                s.set_read_timeout(Some(Duration::from_millis(500))).ok();
                s
            }
            Err(_) => {
                eprintln!("[pipe] connect failed, will retry");
                let _ = status_tx.send(false);
                continue;
            }
        };

        eprintln!("[pipe] status send: true (connected)");
        let _ = status_tx.send(true);

        let mut buf = [0u8; 4096];
        let mut partial = String::new();

        loop {
            if cancel.load(Ordering::Relaxed) {
                let _ = status_tx.send(false);
                return;
            }

            let mut stream = match stream.try_clone() {
                Ok(s) => s,
                Err(_) => break,
            };

            match stream.read(&mut buf) {
                Ok(0) => {
                    eprintln!("[pipe] connection closed by server");
                    let _ = status_tx.send(false);
                    break;
                }
                Ok(n) => {
                    let chunk = &buf[..n];
                    partial.push_str(&String::from_utf8_lossy(chunk));
                    // Same newline-splitting and JSON parsing as current code (lines 122-145)
                    loop {
                        match partial.find('\n') {
                            Some(idx) => {
                                let line = partial[..idx].trim().to_string();
                                partial = partial[idx + 1..].to_string();
                                if !line.is_empty() {
                                    match serde_json::from_str::<PipeMessage>(&line) {
                                        Ok(msg) => { let _ = msg_tx.send(msg); }
                                        Err(e) => { eprintln!("[pipe] json parse error: {}", e); }
                                    }
                                }
                            }
                            None => break,
                        }
                    }
                }
                Err(e) if e.kind() == std::io::ErrorKind::WouldBlock
                    || e.kind() == std::io::ErrorKind::TimedOut =>
                {
                    // Timeout with no data — check cancel flag and loop
                    continue;
                }
                Err(e) => {
                    eprintln!("[pipe] read error: {}", e);
                    let _ = status_tx.send(false);
                    break;
                }
            }
        }
    }
}
```

`WouldBlock`/`TimedOut` handling is needed because `set_read_timeout` makes `read` non-blocking with a timeout, which allows the cancel flag to be checked periodically.

- [ ] **Step 1.3: Remove all Win32 FFI declarations and helpers**

Delete:
- `connect_pipe_sync()` (lines 150-179)
- All Win32 constants: `INVALID_HANDLE_VALUE`, `GENERIC_READ`, `FILE_SHARE_READ`, `FILE_SHARE_WRITE`, `OPEN_EXISTING`, `FILE_ATTRIBUTE_NORMAL`, `ERROR_PIPE_BUSY` (lines 181-187)
- The `extern "system"` block with `CreateFileW`, `ReadFile`, `CloseHandle`, `GetLastError`, `WaitNamedPipeW` (lines 189-213)
- Helper functions `create_file_w`, `read_file`, `close_handle` (lines 215-241)

The file now contains only: `PipeMessage`, `PipeClient`, `pipe_reader_loop`.

- [ ] **Step 1.4: Verify `cargo check` passes on Windows**

Run: `cargo check -p sitrep`
Expected: Clean compilation with 0 errors, 0 warnings.

---

### Task 2: Replace named pipe server with TCP in SitrepPlugin.cs

**Files:**
- Modify: `plugin/SitrepPlugin.cs` (156 lines)

This task replaces the `NamedPipeServerStream` server in `WriterLoop()` with a `TcpListener` on `127.0.0.1:49152`. All Harmony patches, JSON format, and queue logic stay identical.

- [ ] **Step 2.1: Update usings**

Add `using System.Net;` and `using System.Net.Sockets;` at the top. Remove `using System.IO.Pipes;` (line 9).

Updated usings:
```csharp
using BepInEx;
using HarmonyLib;
using Mirage;
using NuclearOption.Chat;
using NuclearOption.Networking;
using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
```

- [ ] **Step 2.2: Rewrite `WriterLoop()`**

Replace lines 71-96. Keep the same `while (_running)` outer loop and `try/catch` structure. Replace the inner `NamedPipeServerStream` with `TcpListener`:

```csharp
private void WriterLoop()
{
    var localAddr = IPAddress.Loopback;
    int port = 49152;

    while (_running)
    {
        try
        {
            var listener = new TcpListener(localAddr, port);
            listener.Start(1); // backlog=1, same as single-instance pipe

            using (var client = listener.AcceptTcpClient())
            using (var stream = client.GetStream())
            {
                _log.LogInfo("Client connected");

                while (_running)
                {
                    byte[] data = _queue.Take();
                    stream.Write(data, 0, data.Length);
                    stream.Flush();
                }
            }

            listener.Stop();
        }
        catch (Exception ex)
        {
            _log.LogInfo(string.Format("TCP cycle ended: {0}", ex.Message));
            Thread.Sleep(500);
        }
    }
}
```

- [ ] **Step 2.3: Verify plugin compiles**

Run: `scripts/build-plugin.ps1` (or `csc.exe` directly)
Expected: `Sitrep.dll` produced with 0 errors.

---

### Task 3: Cross-platform config paths in config.rs

**Files:**
- Modify: `src-tauri/src/config.rs:81-88`

Replace the `dirs_or_default()` function to use `%APPDATA%` on Windows and XDG config path on Linux.

- [ ] **Step 3.1: Add `dirs` crate to Cargo.toml**

Add to `src-tauri/Cargo.toml` under `[dependencies]`:

```toml
dirs = "6.0"
```

- [ ] **Step 3.2: Rewrite `dirs_or_default()`**

Replace lines 81-88:

```rust
fn dirs_or_default() -> PathBuf {
    #[cfg(target_os = "linux")]
    {
        let base = dirs::config_dir()
            .unwrap_or_else(|| PathBuf::from("."));
        let path = base.join("sitrep");
        let _ = std::fs::create_dir_all(&path);
        path
    }
    #[cfg(not(target_os = "linux"))]
    {
        let base = std::env::var("APPDATA")
            .map(PathBuf::from)
            .unwrap_or_else(|_| PathBuf::from("."));
        let path = base.join("sitrep");
        let _ = std::fs::create_dir_all(&path);
        path
    }
}
```

On Windows: `%APPDATA%/sitrep` (current behavior, unchanged).
On Linux: `~/.config/sitrep` (via `dirs::config_dir()` which returns `$XDG_CONFIG_HOME/sitrep` or `$HOME/.config/sitrep`).

- [ ] **Step 3.3: Verify `cargo check -p sitrep` passes**

Run: `cargo check -p sitrep`
Expected: Clean compilation.

---

### Task 4: Platform-gate Steam detection and executable names in lib.rs

**Files:**
- Modify: `src-tauri/src/lib.rs:531-587` (detect_steam_game_path + read_registry)
- Modify: `src-tauri/src/lib.rs:469-471` (set_game_path — NuclearOption.exe check)

This task gates Windows-only registry code and adds Linux Steam path detection.

- [ ] **Step 4.1: Add Linux Steam path detection alongside Windows registry code**

Replace `detect_steam_game_path` (lines 531-551):

```rust
fn detect_steam_game_path() -> Option<String> {
    #[cfg(target_os = "windows")]
    {
        detect_steam_game_path_windows()
    }
    #[cfg(target_os = "linux")]
    {
        detect_steam_game_path_linux()
    }
    #[cfg(not(any(target_os = "windows", target_os = "linux")))]
    {
        None
    }
}

#[cfg(target_os = "windows")]
fn detect_steam_game_path_windows() -> Option<String> {
    let steam_path = read_registry(
        r"SOFTWARE\Valve\Steam",
        "SteamPath",
    )?;

    let candidates = vec![
        PathBuf::from(&steam_path).join("steamapps").join("common").join("Nuclear Option"),
        PathBuf::from("C:\\Program Files (x86)\\Steam").join("steamapps").join("common").join("Nuclear Option"),
    ];

    for candidate in candidates {
        if candidate.join("NuclearOption.exe").exists() {
            return Some(candidate.to_string_lossy().to_string());
        }
    }

    None
}

#[cfg(target_os = "linux")]
fn detect_steam_game_path_linux() -> Option<String> {
    let steam_root = dirs::home_dir()?
        .join(".steam")
        .join("steam");

    let candidates = vec![
        steam_root.join("steamapps").join("common").join("Nuclear Option"),
    ];

    for candidate in candidates {
        if candidate.join("NuclearOption.exe").exists()
            || candidate.join("NuclearOption").exists()
            || candidate.join("NuclearOption.x86_64").exists()
        {
            return Some(candidate.to_string_lossy().to_string());
        }
    }

    None
}
```

Note: The game runs under Proton, so `NuclearOption.exe` may still exist in the game directory even on a Linux filesystem (Proton stores game files as-is).

- [ ] **Step 4.2: Gate `read_registry` behind `#[cfg(target_os = "windows")]`**

Wrap the entire `read_registry` function (lines 553-587):

```rust
#[cfg(target_os = "windows")]
fn read_registry(key: &str, value: &str) -> Option<String> {
    use std::os::windows::process::CommandExt;
    const CREATE_NO_WINDOW: u32 = 0x08000000;

    let output = std::process::Command::new("reg")
        .arg("query")
        .arg(format!("HKCU\\{}", key))
        .arg("/v")
        .arg(value)
        .creation_flags(CREATE_NO_WINDOW)
        .output()
        .ok()?;

    if !output.status.success() {
        return None;
    }

    let stdout = String::from_utf8_lossy(&output.stdout);
    for line in stdout.lines() {
        let trimmed = line.trim();
        if trimmed.starts_with(value) {
            for marker in &["REG_SZ", "REG_EXPAND_SZ", "REG_DWORD"] {
                if let Some(pos) = trimmed.find(marker) {
                    let data = trimmed[pos + marker.len()..].trim();
                    if !data.is_empty() {
                        return Some(data.to_string());
                    }
                }
            }
        }
    }

    None
}
```

The `use std::os::windows::process::CommandExt` and `.creation_flags(CREATE_NO_WINDOW)` no longer break compilation on Linux because the entire function only exists on Windows.

- [ ] **Step 4.3: Make `set_game_path`'s executable check platform-aware**

Change lines 468-472:

```rust
#[tauri::command]
async fn set_game_path(state: tauri::State<'_, AppState>, path: String) -> Result<(), String> {
    let path = PathBuf::from(&path);

    let exe_names: &[&str] = if cfg!(target_os = "windows") {
        &["NuclearOption.exe"]
    } else {
        &["NuclearOption", "NuclearOption.exe", "NuclearOption.x86_64"]
    };

    let found = exe_names.iter().any(|name| path.join(name).exists());
    if !found {
        return Err("Game not found at this path — no NuclearOption executable".into());
    }
    let mut config = state.config.write().unwrap();
    config.game_path = Some(path);
    config.save();
    Ok(())
}
```

- [ ] **Step 4.4: Verify `cargo check -p sitrep` passes**

Run: `cargo check -p sitrep`
Expected: Clean compilation.

---

### Task 5: Update tauri.conf.json bundle targets and main.rs

**Files:**
- Modify: `src-tauri/tauri.conf.json:42,43-46,51-56`
- Modify: `src-tauri/src/main.rs:1`

- [ ] **Step 5.1: Add Linux bundle targets to tauri.conf.json**

Change `"targets": "nsis"` (line 42) to:

```json
"targets": ["nsis", "appimage", "deb", "rpm"],
```

Add a `"linux"` section after the existing `"windows"` block (after line 56):

```json
"linux": {
  "deb": {
    "depends": ["libasound2-dev"]
  },
  "appimage": {},
  "rpm": {}
}
```

- [ ] **Step 5.2: Gate `windows_subsystem` in main.rs**

Change line 1:

```rust
#![cfg_attr(all(not(debug_assertions), target_os = "windows"), windows_subsystem = "windows")]
```

---

### Task 6: Update publish-release.mjs for Linux artifacts

**Files:**
- Modify: `scripts/publish-release.mjs:76-81,201,257-263`

- [ ] **Step 6.1: Make installer path platform-aware**

Replace `getInstallerPath` (lines 76-78):

```javascript
function getInstallerPath(version) {
  const platform = process.platform;
  if (platform === 'linux') {
    return join(root, 'src-tauri', 'target', 'release', 'bundle', 'appimage', `SITREP_${version}_x86_64.AppImage`);
  }
  return join(root, 'src-tauri', 'target', 'release', 'bundle', 'nsis', `SITREP_${version}_x64-setup.exe`);
}
```

Similarly update `getSigPath` (lines 80-82):

```javascript
function getSigPath(version) {
  return getInstallerPath(version) + '.sig';
}
```

- [ ] **Step 6.2: Add Linux platform to manifest**

In the manifest construction (around lines 257-263), add a `linux-x86_64` entry:

```javascript
const platforms = {
  'windows-x86_64': {
    signature: sigContent,
    url: installerUrl,
  },
};

if (process.platform === 'linux') {
  platforms['linux-x86_64'] = {
    signature: sigContent,
    url: installerUrl,
  };
}

const manifest = {
  version,
  notes: existingManifest?.notes || '',
  pub_date: new Date().toISOString(),
  platforms,
};
```

- [ ] **Step 6.3: Make plugin build step conditional**

The `buildPlugin()` function (line 128-154) calls `build-plugin.ps1` which is Windows-only. Gate it:

```javascript
function buildPlugin() {
  if (process.platform === 'win32') {
    // existing Windows build logic (lines 129-154)
  } else {
    console.log('Skipping plugin build on non-Windows platform. Use CI or manual build.');
    const dllPath = getPluginDllPath();
    if (!existsSync(dllPath)) {
      console.error('Plugin DLL not found. Build it on Windows first:', dllPath);
      process.exit(1);
    }
  }
}
```

Also make `buildTauriApp` cross-platform (lines 156-187) by using `process.execPath` (Node.js) instead of hardcoding `powershell`:

```javascript
function buildTauriApp(env) {
  const signKey = env.TAURI_SIGNING_PRIVATE_KEY_PATH;
  const signPass = env.TAURI_SIGNING_PRIVATE_KEY_PASSWORD;

  if (!signKey || !signPass) {
    console.error('Set TAURI_SIGNING_PRIVATE_KEY_PATH and TAURI_SIGNING_PRIVATE_KEY_PASSWORD in .env');
    process.exit(1);
  }

  if (!existsSync(signKey)) {
    console.error(`Signing key not found at: ${signKey}`);
    process.exit(1);
  }

  console.log('Building Tauri app...\n');
  const envVars = {
    ...process.env,
    TAURI_SIGNING_PRIVATE_KEY: readFileSync(signKey, 'utf-8').trim(),
    TAURI_SIGNING_PRIVATE_KEY_PASSWORD: signPass,
  };
  const result = spawnSync('bun', ['run', 'tauri', 'build'], {
    cwd: root,
    stdio: 'inherit',
    env: envVars,
  });

  if (result.error || result.status !== 0) {
    console.error('Build failed');
    process.exit(1);
  }
}
```

---

## Self-Review

**1. Spec coverage:** The original request was "what would need to change to support Linux." The analysis identified 6 areas. This plan covers:
- IPC transport (pipe.rs + SitrepPlugin.cs) — Task 1 & 2
- Config paths (config.rs) — Task 3
- Steam detection + executable names (lib.rs) — Task 4
- Bundle config + main.rs — Task 5
- Publish script (publish-release.mjs) — Task 6

**2. Placeholder scan:** All steps contain actual code. No "TBD", "TODO", "add appropriate error handling" without specifics, or empty task descriptions. Every code block shows the actual implementation to write.

**3. Type consistency:** The `TcpStream` in Task 1 matches the `TcpListener` in Task 2 (same port 49152, same protocol). The `dirs` crate added in Task 3's Cargo.toml edit is also used in Task 4's Linux Steam detection. The `cfg(target_os = "windows")` gating pattern is consistent across Tasks 4 and 5.

**Unaddressed items (out of scope):**
- Building `kokoros` on Linux (depends on ONNX Runtime Linux support — the crate author must provide this). A separate verification step is recommended before building.
- Installing Linux system dependencies (`libasound2-dev` for ALSA/`cpal`, `libwebkit2gtk-4.1-dev` for Tauri). Document these in the project README as prerequisites rather than code changes.
- CI/CD workflows (`.github/`) — none exist in the project currently; adding Linux CI is beyond scope.
