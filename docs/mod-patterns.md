# Nuclear Option Modding Patterns

Consolidated findings from analyzing 15+ open source mod repos.

## Project Structure

### Standard BepInEx Plugin Template

Every mod follows this skeleton:

```csharp
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace MyMod
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal static new ManualLogSource Logger;
        internal static Plugin Instance { get; private set; }
        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Logger = base.Logger;
            _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);

            // Config bindings
            var enabled = Config.Bind("General", "Enabled", true, "Enable this mod");

            // Register all Harmony patches
            _harmony.PatchAll();
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
        }
    }
}
```

### .csproj Patterns

**SDK-style** (preferred, used by most mods):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net472</TargetFramework> <!-- or netstandard2.1 -->
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
  <ItemGroup>
    <!-- Game assemblies - referenced locally, not copied -->
    <Reference Include="Assembly-CSharp">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\Assembly-CSharp.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="Mirage">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\Mirage.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <!-- BepInEx core -->
    <Reference Include="BepInEx">
      <HintPath>$(NuclearOptionRoot)\BepInEx\core\BepInEx.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="0Harmony">
      <HintPath>$(NuclearOptionRoot)\BepInEx\core\0Harmony.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>
  <!-- NuGet -->
  <ItemGroup>
    <PackageReference Include="BepInEx.Core" Version="5.4.21" />
    <PackageReference Include="BepInEx.PluginInfoProps" Version="2.1.0" />
    <PackageReference Include="UnityEngine.Modules" Version="2022.3.6" />
  </ItemGroup>
</Project>
```

**Directory.Build.props** is used to share `$(NuclearOptionRoot)` and common references across mods (no-autopilot-mod, HoldToLaunch, NuclearOptionSDK). A user-local `Directory.Build.user.props` overrides the game path.

### `MyPluginInfo` Source Generator

NuGet package `BepInEx.PluginInfoProps` auto-generates `MyPluginInfo.PLUGIN_GUID/NAME/VERSION` from `.csproj` properties, eliminating hardcoded strings in `[BepInPlugin]`.

## Harmony Patch Patterns

### PatchAll() with attributes (recommended)

All mods use `harmony.PatchAll()` in `Awake()` to auto-discover patches. Patches are in separate files under a `Patches/` namespace (HoldToLaunch) or inline in `Plugin.cs`.

**Per-file patches** (best practice):

```csharp
// Patches/PilotFirePatch.cs
[HarmonyPatch(typeof(Pilot), nameof(Pilot.Fire))]
internal static class PilotFirePatch
{
    private static bool Prefix(Pilot __instance)
    {
        // return false to skip original
    }
}
```

**Nested in Plugin class** (common):

```csharp
[HarmonyPatch(typeof(Player), nameof(Player.SetFaction))]
private static class Player_SetFaction_Postfix
{
    private static void Postfix(Player __instance, FactionHQ newHQ)
    {
        if (__instance == null || !__instance.IsLocalPlayer) return;
    }
}
```

### Patch Types Observed

| Type | Usage | Example Mods |
|------|-------|-------------|
| **Prefix** | Modify args, skip original (return false) | HoldToLaunch, Better3rdCam |
| **Postfix** | Read/modify return values, side effects | pinkenemies, truefactioncolours |
| **Transpiler** | Replace IL instructions in method body | CountermeasureIndex, PowerfulEW |
| **Prefix returning false** | Completely replace original method | CountermeasureIndex, PowerfulEW |

### Dynamic vs Attribute Patching

- **Attribute-based** (`[HarmonyPatch]` + `PatchAll()`) — used by ALL Harmony-using mods for simplicity
- **Dynamic** (`AccessTools.Method` + `harmony.Patch()`) — used only when conditional/toggleable patches are needed (DetailedClimbRate, NuclearOptionSDK.Bridge)
- **Dynamic method scanning** (like SITREP's `PatchUserCodes`) — **unique to SITREP**; no other mod uses this pattern

### OnDestroy / Cleanup

**Most mods skip cleanup** — Harmony patches are left to die on process exit. The ones that do implement OnDestroy follow this pattern:

```csharp
void OnDestroy()
{
    _harmony?.UnpatchSelf();
    SceneManager.sceneUnloaded -= OnSceneUnloaded;
    // Reset static state
    foreach (var obj in _createdObjects) Destroy(obj);
}
```

The no-autopilot-mod has the most thorough cleanup (resets static state in every patch class via `Reset()` methods).

## Game Assembly References

### Direct Compile-Time References (most common)

```csharp
using NuclearOption.Networking;
// Types used across mods:
PilotPlayerState, Pilot, Aircraft, WeaponManager, FlightHud, CombatHUD
ChatManager, GameManager, MissionManager, Unit, Missile
Player, FactionHQ, SceneSingleton<T>, UnitRegistry
Encyclopedia, CountermeasureManager, RadarParams, JammingPod
```

No mod uses `NuclearOption.Chat` namespace — `ChatManager` itself exists but the chat-related internals used by SITREP are unique.

### Private Field Access

**AccessTools.FieldRefAccess** (preferred, zero-allocation):

```csharp
private static readonly AccessTools.FieldRef<CameraOrbitState, float> panRef =
    AccessTools.FieldRefAccess<CameraOrbitState, float>("panView");
```

**Reflection** (for complex or one-off access):

```csharp
var field = typeof(JammingPod).GetField("currentTarget",
    BindingFlags.Instance | BindingFlags.NonPublic);
```

### Assembly Publicizer (advanced)

The no-autopilot-mod uses `BepInEx.AssemblyPublicizer.MSBuild` to publicize `Assembly-CSharp.dll` at build time, making all `private`/`internal` members accessible without reflection:

```xml
<Reference Include="Assembly-CSharp" Publicize="true" />
```

## UI Rendering Patterns

All mods render UI **inside the Unity game window** — no mod creates a transparent external overlay. Two approaches dominate.

### IMGUI (Immediate Mode)

Used for settings/config panels. Simple, no object lifetime management, drawn every frame via `OnGUI()`.

```csharp
// WeatherController — F6 settings window
void OnGUI()
{
    if (!showUI) return;
    var style = new GUIStyle(GUI.skin.window);
    style.normal.background = MakeTex(2, 2, new Color(0f, 0f, 0f, 0.97f));
    GUI.Window(1, windowRect, DrawWindow, "Weather Controller", style);
}

void DrawWindow(int id)
{
    GUILayout.BeginVertical();
    GUILayout.Label("Wind Speed");
    windSpeed = GUILayout.HorizontalSlider(windSpeed, 0f, 100f);
    if (GUILayout.Button("Close")) showUI = false;
    GUILayout.EndVertical();
    GUI.DragWindow();
}
```

**Used by**: WeatherController (F6), no-autopilot-mod (F8 autopilot config)

### uGUI (Unity GUI / Canvas)

Used for HUD overlays. Creates persistent `GameObject` children with `Text`/`Image` components on the game's existing HUD canvas. Supports rich styling, alpha transparency, and efficient rendering.

```csharp
// MissileETA pattern — creating HUD labels
var canvas = SceneSingleton<FlightHud>.i.GetHUDCenter();
var obj = new GameObject("ETA_Label");
obj.transform.SetParent(canvas, false);
var text = obj.AddComponent<Text>();
text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
text.fontSize = 16;
text.alignment = TextAnchor.MiddleCenter;
text.color = new Color(1f, 1f, 1f, 0.85f);
var rt = obj.GetComponent<RectTransform>();
rt.anchoredPosition = new Vector2(0, 100);
```

**uGUI with transparency** (MissileETA backdrop):
```csharp
var backdrop = new GameObject("Backdrop");
backdrop.transform.SetParent(canvas, false);
var img = backdrop.AddComponent<Image>();
img.color = new Color(0f, 0f, 0f, alpha);  // configurable alpha
```

**Used by**: MissileETA (missile ETA + off-screen arrows + backdrops), no-autopilot-mod (fuel/AP status, GCAS chevrons), HUDCountermeasureComp

### Canvas Targets

| Target | Access | Use Case |
|--------|--------|----------|
| **FlightHud HUD center** | `SceneSingleton<FlightHud>.i.GetHUDCenter()` | Primary HUD overlay transform |
| **Aircraft HUDExtras** | `AircraftDefinition.aircraftParameters.HUDExtras.transform` | Per-aircraft HUD elements |
| **New ScreenSpaceOverlay** | `new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler))` | Standalone overlay not tied to game HUD |

### UI Patterns by Mod

| Mod | Technique | Elements | Notes |
|-----|-----------|----------|-------|
| **MissileETA** | uGUI | `Text`, `Image` (backdrop), custom `PrismPointerGraphic` | `FlightHud.GetHUDCenter()` canvas, configurable alpha |
| **no-autopilot-mod** | Both | IMGUI config window + uGUI HUD overlays | F8 IMGUI window, cloned `FuelGauge.fuelLabel` for HUD |
| **WeatherController** | IMGUI | `GUI.Window` with custom dark style | F6 toggle, alpha 0.97 background |
| **HUDCountermeasureComp** | uGUI | `Text` on `HUDExtras.transform` | Per-aircraft prefab modification |
| **ttsplus** | None | — | Audio-only, no UI |
| **SmoothCamera** | None | — | Camera patches only |

## Config Patterns

### BepInEx ConfigEntry

```
Config.Bind("Section", "Key", defaultValue, "Description")
```

With validation:

```csharp
mouseSensitivity = Config.Bind("General", "Mouse Sensitivity", 100f,
    new ConfigDescription("Mouse sensitivity",
        new AcceptableValueRange<float>(10f, 500f)));
```

With custom UI:

```csharp
Config.Bind("Section", "Key", defaultValue,
    new ConfigDescription("desc", null,
        new ConfigurationManagerAttributes { CustomDrawer = MyDrawer }));
```

### Keybinding

```csharp
StartStopKey = Config.Bind("Hotkeys", "Record Key",
    new KeyboardShortcut(KeyCode.F5));
```

## Unique Approaches

| Approach | Mod | Relevance |
|----------|-----|-----------|
| **No Harmony at all** | NOBlackBox, WeatherController, MissileETA | Use Unity lifecycle + game events instead |
| **Reflection-only** (no assembly ref) | WeatherController | Discovers `LevelInfo` via `Assembly.GetTypes()` — avoids compile-time game dependency |
| **Cecil offline patching** | NOLoader | Replaces Harmony entirely, patches `Assembly-CSharp.dll` at load time |
| **WebSocket bridge** | NuclearOptionSDK | `ws://127.0.0.1:9005` for external IDE communication with REPL, scene explorer |
| **Event subscription** | MissileETA | Hooks `Aircraft.onRegisterMissile` / `onDeregisterMissile` events instead of Harmony |
| **Transpiler IL rewrite** | CountermeasureIndex, PowerfulEW | Replaces IL in method bodies for surgical modifications |
| **Dual BepInEx 5/6 support** | NOBlackBox | `#if BEP5` / `#if BEP6` conditional compilation |

## Key Takeaways for SITREP

1. **SITREP's approach is unique** — no other public mod hooks `ChatManager` or uses IPC (pipe/TCP) to communicate with an external process
2. **Project structure is standard** — switching to an SDK-style `.csproj` with `MyPluginInfo` would align with conventions
3. **No Harmony cleanup is the norm** — skipping `OnDestroy` is acceptable, but enabling proper cleanup opens up live reload
4. **Assembly publicization** is available for accessing private game members without reflection
5. **No mod has a build CI** — everything is built locally and committed as DLLs
6. **The game is unity Mono** — IL2CPP is not relevant here, full reflection and Harmony are available
