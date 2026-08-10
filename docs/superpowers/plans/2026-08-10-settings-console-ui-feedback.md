# Settings Console UI Feedback Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rework the SITREP settings console so control scope, preview behavior, radio state, hierarchy, and visual language are clear and feel native to Nuclear Option.

**Architecture:** Keep the existing programmatic Unity uGUI console and config model, but extract deterministic presentation rules into a Unity-free policy class that can be contract-tested on .NET 8. Recompose `SettingsPanel` around a compact shell, a single shared preview action rail, clearly separated global and selected-voice groups, and radio presets whose visual state is derived from actual configuration values.

**Tech Stack:** C# / .NET Framework 4.7.2, Unity 2022.3 uGUI + TextMeshPro, BepInEx 5 Mono, .NET 8 console contract tests

---

## Design direction and scope

**Subject:** An in-cockpit communications configuration surface for Nuclear Option pilots. Its single job is to let a player quickly choose how chat speech sounds without making the sim feel covered by a desktop application.

**Visual tokens:** Replace the saturated navy/spring-green scheme with a translucent instrument-panel palette: `PanelBlack #07100D` at 94% alpha, `InsetBlack #0B1511` at 90%, `RaisedBlack #101C17` at 92%, `Hairline #294234`, `ActiveOlive #2B8F61`, `HudText #D6E3D8`, `SecondaryText #9AAA9E`, `MutedText #647169`, and `WarningAmber #C99B57`. Use the game's available TMP default font, tight spacing, and a restrained scale: 14 pt title, 10 pt tabs/actions, 9 pt section labels, 15 pt selected value, 9–10 pt body.

**Layout:** Reduce the base panel from `600 × 660` to `600 × 520`; keep stable dimensions while tabs change, but eliminate fixed empty regions inside each page.

```text
┌ SITREP COMMS                         ● TTS READY   × ┐
├ VOICE ───── RADIO ───── PLAYERS ───── OVERLAY ─────┤
│ ┌ VOICES ───────────┐ ┌ PLAYBACK DEFAULTS ──────┐ │
│ │ search / filters  │ │ auto-assign             │ │
│ │ ☆ Heart        🔊 │ │ speed             1.00× │ │
│ │ ★ George       🔊 │ │ volume             3.00 │ │
│ │ ...               │ ├ SELECTED VOICE ─────────┤ │
│ │                   │ │ George                  │ │
│ │                   │ │ bm_george · Male        │ │
│ └───────────────────┘ │ ★ Favorite              │ │
│                       └──────────────────────────┘ │
├ SIT / Ctrl+F1 closes   CLEAN | RADIO  PREVIEW SAVE ┤
└────────────────────────────────────────────────────┘
```

**Signature:** The console should read as another instrument in the game's `<< VOR CFG SIT` strip: translucent near-black layers, one-pixel olive hairlines, and a single desaturated active green. Do not add a custom font, rounded cards, gradients, or broad glow effects.

**Explicit non-goal:** Game-audio ducking is not part of this UI pass. SITREP currently controls only its own NAudio output; ducking Nuclear Option's mixer requires a separate discovery and audio-integration plan. Do not add a non-functional ducking control. Real-time background blur is also excluded: use translucency and the existing subtle texture treatment without adding a custom full-screen shader.

## File map

- Create `plugin/src/Ui/UiPresentationPolicy.cs`: Unity-free preview, radio-preset, and status presentation rules.
- Create `plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj`: .NET 8 executable test harness linking only the policy class.
- Create `plugin/test/Sitrep.UiContractTests/Program.cs`: assertion-based contract tests with no Unity/game dependency.
- Modify `plugin/src/Ui/UiHelpers.cs`: Nuclear Option-aligned color tokens and procedural favorite icon textures.
- Modify `plugin/src/Ui/UiFactory.cs`: compact slider row, reset action, and segmented-control builders.
- Modify `plugin/src/Ui/SettingsPanel.cs`: shell, footer, Voice and Radio information architecture, shared preview state, and engine-status popover.
- Modify `plugin/SitrepPlugin.cs`: expose real TTS readiness/download/error state to the panel.
- Modify `docs/architecture.md`: document the UI policy, shared preview flow, and status data flow.
- Modify `README.md`: correct the stale IMGUI wording and document the `SIT` / `Ctrl+F1` console controls.

### Task 1: Lock presentation behavior down with Unity-free contract tests

**Files:**
- Create: `plugin/src/Ui/UiPresentationPolicy.cs`
- Create: `plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj`
- Create: `plugin/test/Sitrep.UiContractTests/Program.cs`

- [ ] **Step 1: Create the contract-test project**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>disable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="..\..\src\Ui\UiPresentationPolicy.cs" Link="UiPresentationPolicy.cs" />
  </ItemGroup>
</Project>
```

- [ ] **Step 2: Write failing contracts for preset identity and shared preview semantics**

```csharp
using Sitrep.Ui;

static void Equal<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{name}: expected {expected}, got {actual}");
}

Equal(RadioPreset.Clean, UiPresentationPolicy.GetRadioPreset(false, 0.4f, 0.8f), "disabled is clean");
Equal(RadioPreset.FieldRadio, UiPresentationPolicy.GetRadioPreset(true, 0.70f, 1.00f), "field preset");
Equal(RadioPreset.Custom, UiPresentationPolicy.GetRadioPreset(true, 0.62f, 1.00f), "edited preset");
Equal(false, UiPresentationPolicy.RadioOverride(PreviewMode.Clean), "clean preview");
Equal(true, UiPresentationPolicy.RadioOverride(PreviewMode.Radio), "radio preview");
Equal("TTS READY", UiPresentationPolicy.StatusLabel(TtsUiState.Ready), "ready label");
Equal("TTS ERROR", UiPresentationPolicy.StatusLabel(TtsUiState.Error), "error label");
Console.WriteLine("All SITREP UI presentation contracts passed.");
```

- [ ] **Step 3: Run the contracts and verify they fail before the policy exists**

Run: `dotnet run --project plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj -c Release`

Expected: FAIL with compiler errors for missing `UiPresentationPolicy`, `RadioPreset`, `PreviewMode`, and `TtsUiState`.

- [ ] **Step 4: Implement the minimal presentation policy**

```csharp
namespace Sitrep.Ui
{
    internal enum PreviewMode { Clean, Radio }
    internal enum RadioPreset { Clean, FieldRadio, Damaged, DeepStatic, Custom }
    internal enum TtsUiState { Loading, Ready, Error }

    internal readonly struct TtsStatusSnapshot
    {
        public TtsStatusSnapshot(TtsUiState state, string detail)
        {
            State = state;
            Detail = detail ?? string.Empty;
        }

        public TtsUiState State { get; }
        public string Detail { get; }
    }

    internal static class UiPresentationPolicy
    {
        private const float Epsilon = 0.005f;

        public static bool RadioOverride(PreviewMode mode) => mode == PreviewMode.Radio;

        public static RadioPreset GetRadioPreset(bool enabled, float quality, float depth)
        {
            if (!enabled || depth <= Epsilon) return RadioPreset.Clean;
            if (Near(quality, 0.70f) && Near(depth, 1.00f)) return RadioPreset.FieldRadio;
            if (Near(quality, 0.35f) && Near(depth, 1.00f)) return RadioPreset.Damaged;
            if (Near(quality, 0.15f) && Near(depth, 1.00f)) return RadioPreset.DeepStatic;
            return RadioPreset.Custom;
        }

        public static string StatusLabel(TtsUiState state)
        {
            switch (state)
            {
                case TtsUiState.Ready: return "TTS READY";
                case TtsUiState.Error: return "TTS ERROR";
                default: return "TTS LOADING";
            }
        }

        private static bool Near(float left, float right) =>
            System.Math.Abs(left - right) < Epsilon;
    }
}
```

- [ ] **Step 5: Run the contracts and plugin build**

Run: `dotnet run --project plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj -c Release`

Expected: `All SITREP UI presentation contracts passed.`

Run: `dotnet build plugin/Sitrep.csproj -c Release`

Expected: build succeeds with 0 errors.

- [ ] **Step 6: Commit the policy seam**

```powershell
git add plugin/src/Ui/UiPresentationPolicy.cs plugin/test/Sitrep.UiContractTests
git commit -m "test: define settings presentation contracts"
```

### Task 2: Align shared chrome with Nuclear Option and simplify slider scanning

**Files:**
- Modify: `plugin/src/Ui/UiHelpers.cs`
- Modify: `plugin/src/Ui/UiFactory.cs`

- [ ] **Step 1: Replace the desktop-app palette with translucent instrument-panel tokens**

Update `UiColors` so existing call sites inherit the new direction before layout work begins:

```csharp
public static readonly Color BgCockpit = Hex(0x050A08, 0.78f);
public static readonly Color BgPanel = Hex(0x07100D, 0.94f);
public static readonly Color BgPanelRaised = Hex(0x101C17, 0.92f);
public static readonly Color BgHeader = Hex(0x07100D, 0.96f);
public static readonly Color BgInset = Hex(0x0B1511, 0.90f);
public static readonly Color BorderSubtle = Hex(0x20342A, 0.92f);
public static readonly Color BorderPanel = Hex(0x294234, 0.96f);
public static readonly Color HudGreen = Hex(0x70B58B);
public static readonly Color HudGreenDim = Hex(0x2B8F61);
public static readonly Color HudAmber = Hex(0xC99B57);
public static readonly Color HudRed = Hex(0xC76565);
public static readonly Color TextPrimary = Hex(0xD6E3D8);
public static readonly Color TextSecondary = Hex(0x9AAA9E);
public static readonly Color TextMuted = Hex(0x647169);
public static readonly Color SelectionBg = Hex(0x183326, 0.94f);
public static readonly Color HoverBg = Hex(0x15251D, 0.92f);

private static Color Hex(int rgb, float alpha = 1f)
{
    float r = ((rgb >> 16) & 0xFF) / 255f;
    float g = ((rgb >> 8) & 0xFF) / 255f;
    float b = (rgb & 0xFF) / 255f;
    return new Color(r, g, b, alpha);
}
```

- [ ] **Step 2: Add procedural outline/filled favorite icons**

Add `TextureFactory.CreateFavoriteTexture(bool filled)` and cache both 16×16 textures. Draw a five-point star into the pixel buffer; fill pixels whose point-in-polygon test succeeds for the filled form, and retain only pixels adjacent to an outside pixel for the outline form. This avoids relying on `★` / `☆` font coverage. The method must return the cached outline texture when `filled == false` and cached filled texture when `filled == true`.

- [ ] **Step 3: Change `CreateSliderRow` to one-number chrome with an optional reset action**

Use this signature and remove the entire `Range` min/max child:

```csharp
public static SliderRow CreateSliderRow(
    Transform parent,
    string name,
    string caption,
    float min,
    float max,
    float initial,
    UnityEngine.Events.UnityAction<float> onChanged,
    System.Func<float, string> format = null,
    float? resetValue = null)
```

When `resetValue` is present, reserve 42 units at the right of the caption row for a `RESET` button. Its click listener must call `row.SetValue(resetValue.Value)` so the normal change callback marks the config dirty. Keep the formatted value immediately left of Reset; otherwise keep it right-aligned. Increase the handle slide area's horizontal insets to 7 units so an endpoint thumb never crosses the track bounds.

- [ ] **Step 4: Add a reusable two-option segmented control**

```csharp
public sealed class SegmentedControl
{
    public Button FirstButton;
    public Button SecondButton;
    public TextMeshProUGUI FirstLabel;
    public TextMeshProUGUI SecondLabel;
    public Image FirstBackground;
    public Image SecondBackground;

    public void SetFirstSelected(bool firstSelected)
    {
        Apply(FirstBackground, FirstLabel, firstSelected);
        Apply(SecondBackground, SecondLabel, !firstSelected);
    }

    private static void Apply(Image background, TextMeshProUGUI label, bool selected)
    {
        background.sprite = TextureFactory.CreateFramedSprite(
            selected ? UiColors.SelectionBg : UiColors.BgInset,
            selected ? UiColors.HudGreenDim : UiColors.BorderSubtle,
            1);
        background.type = Image.Type.Sliced;
        background.pixelsPerUnitMultiplier = TextureFactory.FramedPpuMultiplier;
        background.color = Color.white;
        label.color = selected ? UiColors.HudGreen : UiColors.TextSecondary;
    }
}

public static SegmentedControl CreateSegmentedControl(
    Transform parent,
    string name,
    string firstText,
    string secondText,
    System.Action<bool> onSelectionChanged)
```

The callback argument is `true` for the first segment and `false` for the second. Use a one-pixel framed sprite, no rounded corners, and no accent color outside the selected state.

- [ ] **Step 5: Build after shared primitive changes**

Run: `dotnet build plugin/Sitrep.csproj -c Release`

Expected: build succeeds with 0 errors after all existing slider call sites are updated for the compatible optional parameter.

- [ ] **Step 6: Commit the shared visual primitives**

```powershell
git add plugin/src/Ui/UiHelpers.cs plugin/src/Ui/UiFactory.cs
git commit -m "refactor: align console chrome with game HUD"
```

### Task 3: Make engine status truthful and inspectable

**Files:**
- Modify: `plugin/SitrepPlugin.cs`
- Modify: `plugin/src/Ui/SettingsPanel.cs`

- [ ] **Step 1: Track TTS load errors and expose a snapshot provider**

Add `_ttsError`, clear it before `TtsEngine.Load()`, and set it in the catch block. Add:

```csharp
private TtsStatusSnapshot GetTtsStatus()
{
    if (!string.IsNullOrEmpty(_ttsError))
        return new TtsStatusSnapshot(TtsUiState.Error, _ttsError);
    if (_isDownloading)
        return new TtsStatusSnapshot(TtsUiState.Loading, _downloadStatus);
    if (_tts != null)
        return new TtsStatusSnapshot(TtsUiState.Ready, "Kokoro model and voice embeddings loaded.");
    return new TtsStatusSnapshot(TtsUiState.Loading, _downloadStatus ?? "Initializing TTS engine.");
}
```

Pass `GetTtsStatus` to the settings constructor:

```csharp
_settings = new SettingsPanel(
    _config,
    TestVoice,
    visible => _chat?.SetVisible(visible),
    GetTtsStatus);
```

- [ ] **Step 2: Replace the decorative READY label with a clickable status target**

Extend the constructor with `System.Func<TtsStatusSnapshot> statusProvider`. In `BuildHeader`, retain the dot and label but place a transparent `Button` over both. Clicking it toggles a compact popover anchored below the header containing the snapshot detail. Add `RefreshEngineStatus()` to update label, dot color, and detail; call it from `Create()` and whenever the popover opens.

State colors:

```csharp
private static Color StatusColor(TtsUiState state)
{
    switch (state)
    {
        case TtsUiState.Ready: return UiColors.HudGreen;
        case TtsUiState.Error: return UiColors.HudRed;
        default: return UiColors.HudAmber;
    }
}
```

- [ ] **Step 3: Verify all three header states in game**

Run: `dotnet build plugin/Sitrep.csproj -c Debug`

Expected: build succeeds and hot-deploys. Verify `TTS LOADING` during a missing-model download, `TTS READY` after a successful load, and `TTS ERROR` plus actionable detail after temporarily supplying an invalid model path in `%APPDATA%/sitrep/config.json`.

- [ ] **Step 4: Commit truthful status plumbing**

```powershell
git add plugin/SitrepPlugin.cs plugin/src/Ui/SettingsPanel.cs
git commit -m "feat: show live TTS engine status"
```

### Task 4: Consolidate every manual sample action into the shared footer rail

**Files:**
- Modify: `plugin/src/Ui/SettingsPanel.cs`
- Modify: `plugin/src/Ui/UiPresentationPolicy.cs`
- Modify: `plugin/test/Sitrep.UiContractTests/Program.cs`

- [ ] **Step 1: Add contracts for labels and row-preview consistency**

Append tests proving the mode is independent of the active tab and always yields the same override for footer and row actions:

```csharp
foreach (var mode in new[] { PreviewMode.Clean, PreviewMode.Radio })
{
    bool footerOverride = UiPresentationPolicy.RadioOverride(mode);
    bool rowOverride = UiPresentationPolicy.RadioOverride(mode);
    Equal(footerOverride, rowOverride, $"row/footer preview parity for {mode}");
}
Equal("PREVIEW", UiPresentationPolicy.PreviewLabel, "single action name");
```

Add `public const string PreviewLabel = "PREVIEW";` to the policy and run the contracts.

- [ ] **Step 2: Replace footer Test with mode + Preview**

Delete `_testLabel` and the tab-dependent `TEST VOICE` / `TEST RADIO` logic. Add `_previewMode`, initialized from `_config.RadioEffect`, a `CLEAN | RADIO` segmented control, and one `PREVIEW` button. The button and every row speaker must call:

```csharp
private void Preview(string voiceId)
{
    _previewCallback?.Invoke(
        voiceId,
        UiPresentationPolicy.RadioOverride(_previewMode));
}
```

The preview mode is session-only presentation state; changing it must not mark config dirty. Remove both Voice-pane preview buttons and the Radio-tab preview button.

- [ ] **Step 3: Simplify footer semantics**

Show `SIT / Ctrl+F1 closes` in muted text at the left. Show no clean-state status text. When dirty, show `UNSAVED CHANGES` in amber beside `SAVE`; label the enabled action `SAVE CHANGES`, and keep it disabled with muted text when clean. This removes the green null-state message and avoids double-encoding success.

- [ ] **Step 4: Run contracts and build**

Run: `dotnet run --project plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj -c Release`

Expected: all presentation contracts pass.

Run: `dotnet build plugin/Sitrep.csproj -c Release`

Expected: build succeeds with no references to `TEST VOICE`, `TEST RADIO`, `PREVIEW CLEAN`, or `PREVIEW RADIO` in `SettingsPanel.cs`.

- [ ] **Step 5: Commit the single-preview model**

```powershell
git add plugin/src/Ui/UiPresentationPolicy.cs plugin/src/Ui/SettingsPanel.cs plugin/test/Sitrep.UiContractTests/Program.cs
git commit -m "refactor: unify settings audio preview"
```

### Task 5: Rebuild the Voice tab around honest scope and quieter rows

**Files:**
- Modify: `plugin/src/Ui/SettingsPanel.cs`
- Modify: `plugin/src/Ui/UiHelpers.cs`

- [ ] **Step 1: Make the right pane two explicitly labeled groups**

Within `BuildVoiceTab`, build `PLAYBACK DEFAULTS` first with Auto-assign, Speed, and Volume. Add `resetValue: 1.0f` to Speed and `resetValue: 3.0f` to Volume. Then add a one-pixel divider and a `SELECTED VOICE` group containing name, ID/gender metadata, and Favorite. No global control may be a child of the selected-voice group.

Use these labels and help text:

```text
PLAYBACK DEFAULTS
AUTO-ASSIGN PLAYER VOICES
Assigns a stable voice to players without an override.
SPEED (0.50–2.00×)
MASTER VOLUME (0.00–10.00)

SELECTED VOICE
George
bm_george · Male
```

- [ ] **Step 2: Simplify voice rows**

Change the row label from `Name  id · gender` to the display name only. Keep ID and expanded gender in the selected detail group. Replace the asterisk button with a 16×16 `RawImage` using `CreateFavoriteTexture(isFav)` and update the texture in `ToggleFavorite`. Preserve Favorites filtering, selection highlight, and the speaker button, but route the speaker through the shared preview mode from Task 4.

- [ ] **Step 3: Compact the pane and align baselines**

Set `PanelHeight = 520f`; keep both Voice panes anchored from the same top and bottom offsets. Remove the bottom-anchored preview row, use 10–12 unit group padding, 5–6 unit control spacing, and let only the left voice list scroll. The selected-voice name should use 15 pt rather than 18 pt so the hierarchy rises gradually from 9 pt caption to 15 pt value.

- [ ] **Step 4: Verify Voice behavior in game**

Run: `dotnet build plugin/Sitrep.csproj -c Debug`

Expected: build succeeds and deploys. At 1920×1080 and UI scales 0.75, 1.0, and 1.25, verify both panes share a bottom baseline; Search, filters, selection, Favorites, Reset, Auto-assign, row Preview, and Save Changes remain clickable; no row text clips behind the speaker column.

- [ ] **Step 5: Commit the Voice information architecture**

```powershell
git add plugin/src/Ui/SettingsPanel.cs plugin/src/Ui/UiHelpers.cs
git commit -m "refactor: clarify voice setting scope"
```

### Task 6: Make Radio presets the sole effect switch and expose Custom state

**Files:**
- Modify: `plugin/src/Ui/SettingsPanel.cs`
- Modify: `plugin/src/Ui/UiPresentationPolicy.cs`
- Modify: `plugin/test/Sitrep.UiContractTests/Program.cs`

- [ ] **Step 1: Extend contracts around Clean and manual edits**

```csharp
Equal(RadioPreset.Clean, UiPresentationPolicy.GetRadioPreset(true, 1.00f, 0.00f), "zero depth is clean");
Equal(RadioPreset.Custom, UiPresentationPolicy.GetRadioPreset(true, 0.70f, 0.65f), "depth edit is custom");
Equal(true, UiPresentationPolicy.RadioEnabledForDepth(0.01f), "positive depth enables radio");
Equal(false, UiPresentationPolicy.RadioEnabledForDepth(0.00f), "zero depth disables radio");
```

Implement:

```csharp
public static bool RadioEnabledForDepth(float depth) => depth > Epsilon;
```

- [ ] **Step 2: Remove the overlapping Radio Effect toggle**

Delete the `RADIO EFFECT` toggle and help text. Change `ApplyRadioPreset` to accept `RadioPreset`, set all three config fields, update both sliders without notification, and mark dirty once:

```csharp
private void ApplyRadioPreset(RadioPreset preset)
{
    switch (preset)
    {
        case RadioPreset.Clean:
            _config.RadioEffect = false;
            _config.SignalQuality = 1.00f;
            _config.DspDepth = 0.00f;
            break;
        case RadioPreset.FieldRadio:
            SetRadioValues(0.70f, 1.00f);
            break;
        case RadioPreset.Damaged:
            SetRadioValues(0.35f, 1.00f);
            break;
        case RadioPreset.DeepStatic:
            SetRadioValues(0.15f, 1.00f);
            break;
    }
    _qualitySlider.SetValue(_config.SignalQuality, false);
    _depthSlider.SetValue(_config.DspDepth, false);
    MarkDirty();
    RefreshPresetHighlight();
}

private void SetRadioValues(float quality, float depth)
{
    _config.RadioEffect = true;
    _config.SignalQuality = quality;
    _config.DspDepth = depth;
}
```

On either slider change, set `_config.RadioEffect = UiPresentationPolicy.RadioEnabledForDepth(_config.DspDepth)` before refreshing preset state.

- [ ] **Step 3: Add an explicit Custom state and compact preset cards**

Store a `CUSTOM` label beside the `PRESETS` caption. `RefreshPresetHighlight` must derive the state through `GetRadioPreset`; show the Custom label only for `RadioPreset.Custom`. Reduce preset row height to 46 units, center each name/descriptor pair with a small 2-unit gap, and use the same active olive treatment as tabs and filters.

- [ ] **Step 4: Fix slider density and collision**

Remove the flexible spacer that creates the large Signal Quality / DSP Depth gap. Give each slider a 38-unit row and use captions `SIGNAL QUALITY (0–1)` and `DSP DEPTH (0–1)`. With range labels already removed in Task 2, verify the 1.00 handle does not intersect the value label.

- [ ] **Step 5: Run contracts, build, and audition state transitions**

Run: `dotnet run --project plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj -c Release`

Expected: all contracts pass.

Run: `dotnet build plugin/Sitrep.csproj -c Debug`

Expected: build succeeds and deploys. In game, select each preset and preview it; move each slider and verify `CUSTOM` appears; return exactly to preset values and verify that preset re-highlights; select Clean and verify normal chat plus shared Radio preview behavior remain consistent with the saved `RadioEffect` state.

- [ ] **Step 6: Commit deterministic radio semantics**

```powershell
git add plugin/src/Ui/UiPresentationPolicy.cs plugin/src/Ui/SettingsPanel.cs plugin/test/Sitrep.UiContractTests/Program.cs
git commit -m "refactor: unify radio preset state"
```

### Task 7: Final visual QA, cleanup, and documentation

**Files:**
- Modify: `docs/architecture.md`
- Modify: `README.md`

- [ ] **Step 1: Update architecture documentation**

Add `UiPresentationPolicy.cs` to the component table. In the UI data flow, document that `SettingsPanel` owns session-only preview mode, every preview passes an explicit clean/radio override to `MessageQueue`, radio preset identity is derived from saved config, and engine status comes from `SitrepPlugin`.

- [ ] **Step 2: Correct README UI and controls copy**

Replace references to an “IMGUI settings panel” with “uGUI settings console.” Document that the ModBar `SIT` item or `Ctrl+F1` / `Ctrl+Insert` toggles the console, and that `F6` remains ScriptEngine hot reload rather than the console shortcut.

- [ ] **Step 3: Run automated verification**

Run: `dotnet run --project plugin/test/Sitrep.UiContractTests/Sitrep.UiContractTests.csproj -c Release`

Expected: `All SITREP UI presentation contracts passed.`

Run: `dotnet build plugin/Sitrep.csproj -c Release`

Expected: build succeeds with 0 errors and creates `plugin/bin/Release/sitrep-1.0.0.zip`.

- [ ] **Step 4: Run the in-game visual matrix**

At 1920×1080, verify Voice and Radio at UI scales 0.75, 1.0, and 1.25 against the following checklist:

- Panel resembles the `VOR / CFG / SIT` toolbar in hue, translucency, hairline weight, and tight type.
- Only selected/active controls use green; Ready uses green, Loading amber, Error red, and clean footer state is neutral.
- There is exactly one labeled Preview action and one shared Clean/Radio mode control.
- Global playback settings are not visually scoped under the selected voice.
- Voice row favorite state is distinguishable without color alone.
- Radio Clean is the only off/bypass control, and edited slider values show Custom.
- No slider thumb intersects a value or caption at either endpoint.
- Voice panes share a bottom baseline, and Radio has no unexplained vertical gap.
- Header status detail opens and closes; Escape/close and console toggle restore cursor state.

- [ ] **Step 5: Capture before/after screenshots**

Capture full-window Voice and Radio screenshots at 1920×1080 and cropped 1.0-scale console screenshots. Store them under `docs/screenshots/settings-console/` only if the repository already tracks product screenshots; otherwise attach them to the pull request without adding binaries.

- [ ] **Step 6: Commit documentation and QA notes**

```powershell
git add README.md docs/architecture.md
git commit -m "docs: describe revised settings console"
```

## Self-review and feedback coverage

- Voice scope: Task 5 splits global playback defaults from selected voice.
- Competing sound buttons: Task 4 creates one shared Preview action and consistent row behavior.
- Empty/inconsistent space: Tasks 5–6 compact the panel, remove anchored/flexible gaps, and align panes.
- Color semantics and Nuclear Option fit: Task 2 changes the token system; Tasks 3–4 reserve state colors and remove green clean-state copy.
- Toggle/preset overlap and modified presets: Task 6 makes Clean the sole bypass and derives Custom state.
- Slider collisions/default reset: Tasks 2, 5, and 6 remove range captions, inset thumbs, label ranges, and add reset actions.
- Voice-row redundancy/favorites: Task 5 removes ID/gender from rows and uses filled/outline procedural icons.
- Hierarchy/baselines/status/toggle hint: Tasks 3–5 address type scale, pane baselines, truthful status detail, and footer shortcut copy.
- Ducking: explicitly excluded because it requires new game-mixer integration, not a cosmetic control.

Implementation note: the worktree already contains uncommitted edits in `SitrepPlugin.cs`, `ChatOverlay.cs`, `SettingsPanel.cs`, `UiFactory.cs`, and `UiHelpers.cs`. Before executing each task, inspect and preserve those changes; stage only the task's intended hunks.
