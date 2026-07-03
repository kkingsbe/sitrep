# Implementation Plan — Game Path Config & Plugin Install

## Step 1: Config — Add `game_path` field

**File**: `src-tauri/src/config.rs`

- Add `pub game_path: Option<PathBuf>` to `AppConfig` struct with `#[serde(default)]`
- Set default to `None` in `Default` impl

## Step 2: Backend — Steam auto-detection + Tauri commands

**File**: `src-tauri/src/lib.rs`

Add 5 new commands following existing `get_*`/`set_*` pattern:

- `get_game_path` — reads config.game_path, returns `Option<String>`
- `set_game_path(path)` — validates path contains `NuclearOption.exe` or `NuclearOption_Data`, saves
- `check_plugin_installed` — checks `<game_path>/BepInEx/plugins/Sitrep.dll` exists
- `install_plugin` — copies resource DLL to game dir, returns `()`
- `detect_game_path` — queries Steam registry, returns `Option<String>`

Steam detection logic:
```
1. Open HKCU\SOFTWARE\Valve\Steam -> read SteamPath
2. Check {SteamPath}\steamapps\common\Nuclear Option
3. Verify NuclearOption.exe exists
4. Return path if valid
```

Resource access: use `app.path().resource_dir()` for bundled DLL path.

Register all commands in `generate_handler![]` macro.

## Step 3: Build config — Bundle plugin DLL

**File**: `src-tauri/tauri.conf.json`

- Add `"resources": ["../plugin/Sitrep.dll"]` to `bundle`
- Add `"beforeBuildCommand": "powershell -ExecutionPolicy Bypass -File ../scripts/build-plugin.ps1"` to `build`

## Step 4: Frontend — Init screen game path section

**File**: `src/index.html`

Add before the model/voices status rows inside `.init-status`:
- Game path status row (`.init-row`) with label "GAME PATH" and value showing path or "NOT CONFIGURED"
- Hidden path input field (`.hud-input`) for manual entry
- Install plugin button (`.hud-btn`) / installed indicator

## Step 5: Frontend — Styling

**File**: `src/styles.css`

Add styles for:
- Path input field (matching `.hud-input` pattern with HUD glow)
- Plugin status indicator
- Button variants if needed

## Step 6: Frontend — Init flow logic

**File**: `src/app.js`

Modify the init flow:
1. `init()` calls `checkGamePath()` before `checkFiles()`
2. `checkGamePath()` → `detect_game_path` → if found, auto-set → `checkPluginInstalled()`
3. If not found → show path input → user sets → `set_game_path` → `checkPluginInstalled()`
4. `checkPluginInstalled()` → if not installed → show install button
5. All plugin/game-path steps must resolve before `checkFiles()` runs

## Step 7: Test the build

```powershell
bun run tauri build
```

Verify:
- Build script compiles SitrepPlugin.cs
- DLL is bundled in the installer
- App detects game path from Steam on launch
- Install flow works end-to-end
