# Game Path Config & Plugin Install

## Problem

The app requires the Nuclear Option game to be installed on the user's machine, and the `Sitrep.dll` plugin must be deployed to the game's `BepInEx/plugins/` directory. Currently the plugin is compiled and copied manually via a PowerShell script — the app has no awareness of the game location and no install mechanism.

## Solution

Add a required game path configuration to the app's setup flow, auto-detect the game directory from Steam, and provide a one-click plugin install mechanism. Bundle the pre-compiled `Sitrep.dll` with the Tauri app.

## Architecture

### Config Changes (`src-tauri/src/config.rs`)

Add `game_path: Option<PathBuf>` to `AppConfig`:
- `#[serde(default)]` — defaults to `None`
- On first launch, auto-detected from Steam may populate it
- User can change it via the init screen
- Persisted in `config.json`

### New Tauri Commands (`src-tauri/src/lib.rs`)

| Command | Input | Returns | Description |
|---------|-------|---------|-------------|
| `get_game_path` | — | `String` or `null` | Current configured game path |
| `set_game_path` | `path: String` | `()` | Validate + save game path |
| `check_plugin_installed` | — | `bool` | Checks `<game_path>/BepInEx/plugins/Sitrep.dll` exists |
| `install_plugin` | — | `()` | Copies bundled DLL to game plugin dir |
| `detect_game_path` | — | `String` or `null` | Attempts Steam registry detection |

### Steam Auto-Detection (`src-tauri/src/lib.rs` or new `steam.rs`)

1. Read `HKCU\SOFTWARE\Valve\Steam\SteamPath` for Steam install dir
2. Check `{SteamPath}\steamapps\common\Nuclear Option` 
3. Also check common alternate library paths from `libraryfolders.vdf`
4. Verify by checking for `NuclearOption.exe`

### Plugin DLL Bundling (`tauri.conf.json`)

- Add `beforeBuildCommand` to run `scripts/build-plugin.ps1` during production build
- Add `bundle.resources` to include `plugin/Sitrep.dll` in the Tauri bundle
- At runtime, access via `app.path().resource_dir()` and copy to game dir

### Init Screen Flow (`src/index.html`, `src/app.js`)

New first step in the init sequence:

```
GAME PATH STATUS — {Detected/Configured/MISSING}
[path input field] [BROWSE? - future]
[INSTALL PLUGIN button] / [PLUGIN INSTALLED ✓]
                 ↓
MODEL FILE — ... (existing)
VOICES FILE — ... (existing)
DOWNLOAD MODELS — ... (existing)
                 ↓
LOAD TTS → SHOW COCKPIT
```

- If game path is not set AND auto-detect fails → show path input, block TTS loading
- If game path is set but plugin not installed → show install button, block TTS loading
- If plugin is installed → show green check, proceed to model check

### CSS Patterns (`src/styles.css`)

Reuse existing init screen patterns:
- `.init-row` for status display (label + value, left/right layout)
- `.hud-btn` for buttons
- `.hud-input` for path text input
- `.init-value.ok` / `.init-value.missing` for status colors

New styles needed:
- Plugin status row with inline button
- Path input field styled to match HUD theme
