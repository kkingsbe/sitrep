# Nuclear Option — Modding Guide

## Game Engine

| Property | Value |
|----------|-------|
| Engine | Unity 2022.3.6f1 |
| Script backend | **Mono** (not IL2CPP) |
| Graphics | DirectX 11 (min) / DirectX 12 (recommended) |
| Platform | Windows 10/11 only |
| Main assembly | `NuclearOption_Data/Managed/Assembly-CSharp.dll` |
| .NET target | .NET Framework 4.8 |

## Setting Up BepInEx

1. Download BepInEx 5 Mono from Thunderstore: https://thunderstore.io/c/nuclear-option/p/BepInEx/BepInExPack/
2. Extract to game root directory
3. Edit `BepInEx/config/BepInEx.cfg` — set `Chainloader.HideGameManagerObject = true`
4. Place plugin `.dll` in `BepInEx/plugins/`
5. (Optional) Install BepInEx.ConfigurationManager for in-game F1 settings UI

## Development Workflow

1. Decompile `Assembly-CSharp.dll` with **dnSpy** or **ILSpy** to find patch targets
2. Create a .NET Framework 4.8 class library referencing:
   - `BepInEx.dll` (from game's `BepInEx/core/`)
   - `0Harmony.dll` (from game's `BepInEx/core/`)
   - `Assembly-CSharp.dll` (from `NuclearOption_Data/Managed/`)
3. Patch via Harmony annotations or dynamic method scanning (as SITREP does with `UserCode_*` methods)

## Alternative Loader: NOLoader

[Mursisru/NOLoader](https://github.com/Mursisru/NOLoader) — emerging alternative to BepInEx:
- Uses `winhttp.dll` proxy (no Doorstop dependency)
- Mono.Cecil IL patching at load time (no Harmony runtime patching)
- Two distribution channels: RDYTU (players) and DEV.SDK (mod authors)
- 4 validation gates (L1-L4)
- NOModRegistry for injecting encyclopedia entries
- Requires removing BepInEx's `winhttp.dll` first

## Official Modding Tools (Liveries Only)

- [Official Unity Project](https://github.com/Shockfront-Studios/Nuclear-Option-Mods) — Unity 2022.3.6f1
- Creates "Livery Builder" assets → addressable bundles
- Published via Steam Workshop
- [Livery Guide](https://steamcommunity.com/sharedfiles/filedetails/?id=3183672773)

No official support exists for code-level mods. The developer (Shockfront Studios) has not published a modding API. All code mods rely on Harmony runtime patching or Cecil IL weaving.

## In-Game UI Rendering

Mods render UI inside the Unity game window using two techniques:

### IMGUI (Immediate Mode GUI)

Simple Unity API using `OnGUI()` in a MonoBehaviour. Good for settings panels and debug windows. No persistent GameObjects — drawn every frame.

```csharp
void OnGUI()
{
    GUI.Window(1, new Rect(10, 10, 300, 400), DrawWindow, "Title");
}

void DrawWindow(int id)
{
    GUILayout.Label("Content");
    if (GUILayout.Button("Close")) enabled = false;
    GUI.DragWindow();
}
```

**Used by**: WeatherController (F6), no-autopilot-mod (F8 config)

### uGUI (Unity GUI System)

Creates persistent `GameObject` children with `Text`, `Image`, etc., parented to the game's existing canvases. Better for HUD overlays — styled, performant, supports transparency.

```csharp
private void CreateHudLabel()
{
    var canvas = SceneSingleton<FlightHud>.i.GetHUDCenter();
    var obj = new GameObject("MyLabel");
    obj.transform.SetParent(canvas, false);
    var text = obj.AddComponent<Text>();
    text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
    text.text = "Hello HUD";
    text.color = new Color(0.2f, 1f, 0.6f, 0.9f);
}
```

**Used by**: MissileETA, no-autopilot-mod HUD overlays, HUDCountermeasureComp

### Canvas Targeting

- **HUD center**: `SceneSingleton<FlightHud>.i.GetHUDCenter()` — primary HUD transform
- **Aircraft extras**: `AircraftDefinition.aircraftParameters.HUDExtras.transform` — per-aircraft HUD
- **New ScreenSpaceOverlay**: `new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler))` — standalone overlay

### Key Difference

| Approach | Persistence | Styling | Performance | Use Case |
|----------|-------------|---------|-------------|----------|
| **IMGUI** | Per-frame draw | Limited (GUISkin) | Higher CPU | Settings windows, debug overlays |
| **uGUI** | Persistent objects | Full (sprites, fonts, alpha) | Better | HUD elements, chat log, always-on overlays |

No mod creates a transparent external window (WS_EX_LAYERED/TRANSPARENT). All UI is rendered inside the game window.

## Key Tools

| Tool | Purpose |
|------|---------|
| **dnSpy** / **ILSpy** | Decompile `Assembly-CSharp.dll` to find patchable methods |
| **BepInEx.ConfigurationManager** | In-game settings UI (F1), built into BepInEx |
| **NuclearOptionSDK** | WebSocket bridge to external IDE with scene explorer + API explorer |
| **r2modman** | Mod manager (via Thunderstore) |

## Steam Workshop

Supported for:
- Aircraft liveries (official tooling)
- Mission files (in-game level editor)
- Community aircraft mods are distributed outside Workshop (GitHub releases + mod managers)

Workshop page: https://steamcommunity.com/app/2168680/workshop/
