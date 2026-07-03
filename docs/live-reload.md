# Live Reload for Plugin Development

Restarting the game on every plugin change is slow. Here are the options for hot reloading the BepInEx plugin without restarting Nuclear Option.

## Background

The plugin currently has **no cleanup logic** — `OnDestroy`/`OnApplicationQuit` are intentionally empty (the TCP listener and thread were designed to be cleaned up by OS process exit). For any live reload approach, this must change.

## Resource Cleanup Needed

The plugin must properly dispose these on unload:

| Resource | How | Current State |
|----------|-----|---------------|
| **Harmony patches** | `harmonyInstance.UnpatchSelf()` | ❌ Not tracked (harmony is local var in `Awake`) |
| **TCP listener** | `listener.Stop()`, dispose | ❌ Local var scoped to `WriterLoop` |
| **WriterLoop thread** | `_running = false`, `_queue.CompleteAdding()` | ⚠️ `_running` exists but never set to false |
| **BlockingCollection** | `_queue.Dispose()` | ❌ Not disposed |

## Option 1: ScriptEngine (Recommended)

**What it is**: Official BepInEx.Debug tool. Watches `BepInEx/scripts/` folder. Press F6 to reload all scripts.

**Pros**: Official, simple, handles assembly loading/type forwarding
**Cons**: Reloads ALL scripts, requires BepInEx.Debug installed

**Setup**:
1. Download `BepInEx_Debug_x64.zip` from BepInEx releases, extract to game folder
2. Build plugin to `BepInEx/scripts/` instead of `BepInEx/plugins/`
3. Edit → build → F6 in-game

**Plugin changes needed**:
```csharp
private Harmony _harmony;

void Awake()
{
    _harmony = Harmony.CreateAndPatchAll(typeof(Patches));
    PatchUserCodes(_harmony);
    // ... rest
}

void OnDestroy()
{
    _harmony?.UnpatchSelf();
    _running = false;
    _queue?.CompleteAdding();
    // TCP listener disposed via 'using' in WriterLoop
    // thread exits when _running = false and _queue.Take() throws
}
```

## Option 2: UnityHotReload

**What it is**: Library by xiaoxiao921. Call `UnityHotReload.LoadNewAssemblyVersion()` manually (e.g. on keybind).

**Pros**: Fine-grained control, reloads single assembly
**Cons**: Field constraints (no add/remove/change fields), more setup

**Constraint**: Method bodies can change freely. Fields cannot be added, removed, or changed (same as .NET Edit & Continue).

## Option 3: Custom File Watcher

**What it is**: Plugin watches its own DLL via `FileSystemWatcher` (in `DEBUG` config only). On file change → unpatch → reload → re-patch.

**Pros**: Fully automatic, no keypress needed
**Cons**: Complex assembly loading (need to load into separate context or use byte array)

**Flow**:
```
Edit code → build script writes DLL → FileSystemWatcher fires
  → Harmony.UnpatchAll("dev.kilo.sitrep")
  → Dispose old resources
  → Assembly.Load(File.ReadAllBytes(newPath))  // prevents file lock
  → Find and re-apply patches via reflection
```

## Recommended Workflow

1. Add `OnDestroy()` cleanup to the plugin
2. Install BepInEx.Debug (ScriptEngine)
3. Update `build-plugin.ps1` to copy to both `plugins/` and `scripts/` in debug builds
4. Cycle: edit → `scripts/build-plugin.ps1` → F6 in-game (~2 seconds)

The TCP-based architecture (not named pipe) actually makes this easier — the Rust side auto-reconnects when the plugin restarts its listener.
