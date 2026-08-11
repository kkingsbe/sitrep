# GitHub Actions Release Build Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a GitHub Actions workflow that builds the SITREP plugin in Release and produces a NOMM-compatible distribution ZIP, uploaded as an artifact and attached to a GitHub Release on version tags.

**Architecture:** The plugin compiles against game assemblies referenced via `$(NuclearOptionRoot)` (a local game install). GitHub-hosted runners don't have the game, so the workflow downloads the free **Nuclear Option Dedicated Server** (Steam app `3930080`) via SteamCMD and reconstructs a fake game directory (`NuclearOption_Data/Managed/` + `BepInEx/core/`) that satisfies the existing `HintPath`s — **no game DLLs are committed** (no NO mod repo in the community does this). BepInEx/0Harmony come from the official BepInEx 5 GitHub release. A small csproj change (`.NET Framework reference assemblies` package) enables the `net472` compile on Linux. The Release `CreateDistZip` target is reworked to produce a **flat** archive (mod files at the zip root) which is what NOMM installs into `BepInEx/plugins/Sitrep/`, replacing the current game-mirrored layout.

**Tech Stack:** GitHub Actions (ubuntu-24.04), SteamCMD, .NET 8 SDK, MSBuild (`net472`), Python3 (zip verification), softprops/action-gh-release.

---

## Background / Decisions (from research)

- **Game assemblies in CI:** No Nuclear Option mod repo commits `Assembly-CSharp.dll` or a `refs/` dir. The only self-contained community CI is `qwerty1423/no-autopilot-mod`: Linux runner + SteamCMD anonymous download of the dedicated server (app `3930080`), `Managed/` dir cached via `actions/cache`. We copy that proven recipe. The dedicated server cannot run SITREP itself but only needs to supply compile-time references.
- **Client-only type risk:** SITREP's game-type surface is small and all networked/core types — `ChatManager`, `Player` (`NuclearOption.Networking`), `INetworkPlayer` (Mirage), `Rewired.Player`. Its UI is standalone `Canvas` (pure Unity API), never parented to `FlightHud`/`CombatHUD`. no-autopilot-mod (UI-heavy, HUD code) compiles fine against the server `Managed` dir. Risk is low but a spike (Task 5) validates it and documents a fallback.
- **NOMM format (from `Combat787/NOMM` source):** NOMM installs from **GitHub Releases** registered in the NOMNOM manifest registry. Archives are extracted with files **flat at the archive root** into `BepInEx/plugins/<id>/`. No manifest.json/icon required. Version identity comes from NOMNOM, not the DLL. Native `onnxruntime.dll` in the plugin folder will **not** auto-load (DllImport only searches game root/system/PATH), so the plugin must deploy it to the game root on startup (Task 3).
- **Espeak:** `TtsEngine.FindEspeakBinary` already probes `assemblyDir/espeak/espeak-ng.exe`, which matches the flat layout (`plugins/Sitrep/espeak/`). No change needed.
- **Version/NOMM:** Keep `<Version>` in `Sitrep.csproj` and `MyPluginInfo.PLUGIN_VERSION` in sync; bump both as part of each release so NOMNOM sees new versions and zip asset names stay unique.

## File Structure

| File | Action | Responsibility |
|------|--------|----------------|
| `plugin/Sitrep.csproj` | Modify | Add Linux reference-assemblies package; replace `CreateDistZip` with NOMM flat layout |
| `plugin/SitrepPlugin.cs` | Modify | `EnsureOnnxRuntimeNative()` so `onnxruntime.dll` loads from the NOMM layout |
| `.github/workflows/release-build.yml` | Create | SteamCMD download → fake game dir → Release build → zip → artifact → GitHub Release |
| `AGENTS.md` | Modify | Release process + packaging layout + NOMM notes |
| `docs/architecture.md` | Modify | Packaging/release subsection |

---

### Task 1: Build-enable Sitrep.csproj for Linux CI

The project targets `net472`, which needs the .NET Framework reference assemblies — present on Windows runners, but not on Linux. Add the standard `Microsoft.NETFramework.ReferenceAssemblies` package, scoped to non-Windows hosts so local Windows builds are untouched.

**Files:**
- Modify: `plugin/Sitrep.csproj` (add to the existing `ItemGroup` at lines 15-22)

- [ ] **Step 1: Add the package reference**

```xml
  <ItemGroup>
    <PackageReference Include="Microsoft.ML.OnnxRuntime" Version="1.20.*" />
    <PackageReference Include="NAudio" Version="2.2.*" />
    <PackageReference Include="System.Text.Json" Version="8.0.*" />
    <PackageReference Include="System.Net.Http" Version="4.3.*" />
    <PackageReference Include="System.IO.Compression" Version="4.3.*" />
    <PackageReference Include="System.IO.Compression.ZipFile" Version="4.3.*" />
    <!-- Enables net472 compilation on Linux CI (no .NET Framework targeting pack there) -->
    <PackageReference Include="Microsoft.NETFramework.ReferenceAssemblies"
                      Version="1.0.3"
                      PrivateAssets="all"
                      Condition="'$(OS)' == 'Unix'" />
  </ItemGroup>
```

- [ ] **Step 2: Verify restore graph is valid**

Run: `dotnet restore plugin/Sitrep.csproj`
Expected: restore succeeds on macOS/Linux and on Windows (package is inert on Windows via the `$(OS)` condition).

- [ ] **Step 3: Commit**

```bash
git add plugin/Sitrep.csproj
git commit -m "build: enable net472 compilation on Linux CI"
```

---

### Task 2: Make CreateDistZip produce a NOMM-compatible flat ZIP

Current target (lines 112-150) builds a **game-mirrored** layout (`Nuclear Option/BepInEx/plugins/...`). NOMM instead extracts the archive flat into `BepInEx/plugins/Sitrep/`, so the zip root must contain `Sitrep.dll` + dependency DLLs + `onnxruntime.dll` + `espeak/`. The native `onnxruntime.dll` is sourced directly from the NuGet package cache (`runtimes/win-x64/native/`) so the Linux CI ships the Windows native regardless of host OS.

**Files:**
- Modify: `plugin/Sitrep.csproj` (replace target at lines 112-150)

- [ ] **Step 1: Replace the `CreateDistZip` target**

```xml
  <!-- Create NOMM-compatible distribution ZIP: plugin files flat at the archive root -->
  <Target Name="CreateDistZip" AfterTargets="Build" Condition="'$(Configuration)' == 'Release'">
    <PropertyGroup>
      <DistBase>$(OutputPath)dist</DistBase>
      <DistZip>$(OutputPath)sitrep-$(Version).zip</DistZip>
    </PropertyGroup>

    <!-- Clean and create staging directory -->
    <RemoveDir Directories="$(DistBase)" />
    <MakeDir Directories="$(DistBase)\espeak" />

    <!-- Managed plugin + dependency DLLs at zip root (exclude native onnxruntime here) -->
    <ItemGroup>
      <_DistManaged Include="$(OutputPath)\*.dll" Exclude="$(OutputPath)\onnxruntime*.dll" />
    </ItemGroup>
    <Copy SourceFiles="@(_DistManaged)" DestinationFolder="$(DistBase)" />

    <!-- Windows native onnxruntime, sourced from the NuGet package so Linux CI ships win-x64 -->
    <ItemGroup>
      <_DistOnnxNative Include="$(NuGetPackageRoot)/microsoft.ml.onnxruntime/*/runtimes/win-x64/native/onnxruntime.dll" />
    </ItemGroup>
    <Copy SourceFiles="@(_DistOnnxNative)" DestinationFolder="$(DistBase)" />

    <!-- espeak-ng binaries + data -->
    <ItemGroup>
      <_DistEspeak Include="espeak\**\*" />
    </ItemGroup>
    <Copy SourceFiles="@(_DistEspeak)" DestinationFolder="$(DistBase)\espeak\%(RecursiveDir)" />

    <!-- Zip the staging directory -->
    <ZipDirectory SourceDirectory="$(DistBase)" DestinationFile="$(DistZip)" Overwrite="true" />

    <!-- Clean up staging -->
    <RemoveDir Directories="$(DistBase)" />

    <Message Text="Created distribution ZIP: $(DistZip)" Importance="high" />
  </Target>
```

- [ ] **Step 2: Sanity-check the MSBuild syntax**

Run: `dotnet build plugin/Sitrep.csproj -c Release -t:CreateDistZip -p:SkipAfterBuild=true 2>/dev/null; true`
Expected: no XML/MSBuild task-name errors in the target definition (a real build still requires game assemblies — verified in Task 5).

- [ ] **Step 3: Commit**

```bash
git add plugin/Sitrep.csproj
git commit -m "build: produce NOMM-compatible flat distribution zip"
```

---

### Task 3: Deploy onnxruntime.dll to the game root under the NOMM layout

Under the flat/NOMM layout `onnxruntime.dll` lives in `BepInEx/plugins/Sitrep/`, but .NET's native `DllImport` only searches the game root, system dirs, and PATH — so ONNX Runtime would fail to load. On startup, copy the native from the plugin folder to the game root (a no-op when the manual layout already placed it there).

**Files:**
- Modify: `plugin/SitrepPlugin.cs` (add method; call from `Start()`)

- [ ] **Step 1: Add the helper and call it first thing in `Start()`**

In `Start()`, immediately after `_started = true;` (line 58):

```csharp
            EnsureOnnxRuntimeNative();
```

Add the method (place after `LoadTts()`):

```csharp
        private static void EnsureOnnxRuntimeNative()
        {
            try
            {
                var assemblyDir = Path.GetDirectoryName(typeof(SitrepPlugin).Assembly.Location);
                var native = assemblyDir != null ? Path.Combine(assemblyDir, "onnxruntime.dll") : null;
                if (native == null || !File.Exists(native)) return;

                var appBase = System.AppDomain.CurrentDomain.BaseDirectory;
                if (string.IsNullOrEmpty(appBase)) return;

                var target = Path.Combine(appBase, "onnxruntime.dll");
                var copy = !File.Exists(target)
                    || new FileInfo(native).LastWriteTimeUtc > new FileInfo(target).LastWriteTimeUtc;
                if (copy)
                {
                    File.Copy(native, target, true);
                    Logger.LogInfo("Deployed onnxruntime.dll to game root for native resolution");
                }
            }
            catch (System.Exception ex)
            {
                Logger?.LogWarning($"EnsureOnnxRuntimeNative failed: {ex.Message}");
            }
        }
```

Notes:
- `Path`, `File`, `FileInfo` come from the existing `using System.IO;`.
- `System.AppDomain` is fully qualified (file has no `using System;`).
- Under ScriptEngine hot-reload `Assembly.Location` is empty → early return, same guard pattern as `TtsEngine.FindEspeakBinary`.

- [ ] **Step 2: Compile-check locally**

Run: `dotnet build plugin/test/TtsTest -c Release`
Expected: PASS — TtsTest does not include `SitrepPlugin.cs`, so this only verifies no syntax regressions were introduced in shared files. (The full plugin build is verified in Task 5.)

- [ ] **Step 3: Commit**

```bash
git add plugin/SitrepPlugin.cs
git commit -m "fix: deploy onnxruntime.dll to game root for NOMM installs"
```

---

### Task 4: Create the GitHub Actions workflow

**Files:**
- Create: `.github/workflows/release-build.yml`

- [ ] **Step 1: Write the workflow**

```yaml
name: release-build

on:
  push:
    tags: ["v*"]
  workflow_dispatch:

permissions:
  contents: write

concurrency:
  group: release-build-${{ github.ref }}
  cancel-in-progress: true

jobs:
  build:
    runs-on: ubuntu-24.04
    steps:
      - name: Checkout
        uses: actions/checkout@v4

      - name: Setup .NET
        uses: actions/setup-dotnet@v4
        with:
          dotnet-version: "8.0.x"

      # ---- Game reference assemblies (community standard: free dedicated server) ----
      - name: Cache Nuclear Option Managed assemblies
        id: cache-managed
        uses: actions/cache@v4
        with:
          path: ~/nomod-managed
          key: nomod-managed-v1

      - name: Install SteamCMD
        if: steps.cache-managed.outputs.cache-hit != 'true'
        run: |
          sudo add-apt-repository -y multiverse
          sudo dpkg --add-architecture i386
          sudo apt-get update
          echo steam steam/question select "I AGREE" | sudo debconf-set-selections
          echo steam steam/license note '' | sudo debconf-set-selections
          sudo apt-get install -y steamcmd
          steamcmd +login anonymous +quit

      - name: Download Nuclear Option dedicated server
        if: steps.cache-managed.outputs.cache-hit != 'true'
        run: |
          set -euo pipefail
          install_dir="$RUNNER_TEMP/NuclearOptionServer"
          managed="$install_dir/NuclearOptionServer_Data/Managed"
          for attempt in 1 2 3; do
            echo "SteamCMD attempt $attempt"
            steamcmd \
              +force_install_dir "$install_dir" \
              +login anonymous \
              +app_info_update 1 \
              +app_update 3930080 validate \
              +quit || true
            if [[ -f "$managed/Assembly-CSharp.dll" ]]; then
              break
            fi
            rm -rf "$HOME/Steam/appcache" \
                   "$HOME/.steam/appcache" \
                   "$HOME/.local/share/Steam/appcache" \
                   "$install_dir/steamapps/appmanifest_3930080.acf"
          done
          if [[ ! -f "$managed/Assembly-CSharp.dll" ]]; then
            echo "::error::SteamCMD failed to install app 3930080 after 3 attempts"
            exit 1
          fi
          mkdir -p "$HOME/nomod-managed"
          cp -r "$managed/." "$HOME/nomod-managed/"

      # ---- BepInEx core refs (BepInEx.dll, 0Harmony.dll) ----
      - name: Download BepInEx 5 core assemblies
        run: |
          curl -fsSL -o "$RUNNER_TEMP/bepinex.zip" \
            https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.4/BepInEx_win_x64_5.4.23.4.zip
          mkdir -p "$RUNNER_TEMP/bepinex"
          unzip -q "$RUNNER_TEMP/bepinex.zip" -d "$RUNNER_TEMP/bepinex"

      - name: Reconstruct game layout for NuclearOptionRoot
        run: |
          game="$RUNNER_TEMP/game"
          mkdir -p "$game/NuclearOption_Data/Managed" "$game/BepInEx/core"
          cp -r "$HOME/nomod-managed/." "$game/NuclearOption_Data/Managed/"
          cp "$RUNNER_TEMP/bepinex/BepInEx/core/BepInEx.dll" "$game/BepInEx/core/"
          cp "$RUNNER_TEMP/bepinex/BepInEx/core/0Harmony.dll" "$game/BepInEx/core/"
          echo "NuclearOptionRoot=$game" >> "$GITHUB_ENV"

      # ---- Build ----
      - name: Build test harness (compile smoke check of shared sources)
        run: dotnet build plugin/test/TtsTest/TtsTest.csproj -c Release

      - name: Build plugin Release + distribution zip
        run: dotnet build plugin/Sitrep.csproj -c Release

      - name: Verify distribution zip contents
        run: |
          zip=$(ls "$GITHUB_WORKSPACE"/plugin/bin/Release/sitrep-*.zip)
          python3 -c "
          import sys, zipfile
          names = zipfile.ZipFile(sys.argv[1]).namelist()
          for n in names: print(n)
          required = [
            'Sitrep.dll', 'Microsoft.ML.OnnxRuntime.dll',
            'onnxruntime.dll', 'espeak/espeak-ng.exe',
          ]
          missing = [r for r in required if not any(n.startswith(r) for n in names)]
          if missing:
              raise SystemExit('MISSING: ' + ', '.join(missing))
          " "$zip"

      - name: Upload build artifact
        uses: actions/upload-artifact@v4
        with:
          name: sitrep-release
          path: plugin/bin/Release/sitrep-*.zip

      # ---- Publish ----
      - name: Create GitHub Release
        if: startsWith(github.ref, 'refs/tags/')
        uses: softprops/action-gh-release@v2
        with:
          files: plugin/bin/Release/sitrep-*.zip
          generate_release_notes: true
```

- [ ] **Step 2: YAML lint**

Run: `npx --yes yaml-lint .github/workflows/release-build.yml` (or paste into any YAML validator)
Expected: valid YAML, `on:` mapping parses without errors.

- [ ] **Step 3: Commit**

```bash
git add .github/workflows/release-build.yml
git commit -m "ci: add release build workflow (SteamCMD refs, NOMM zip, GitHub Release)"
```

---

### Task 5: Spike — run the workflow on a branch and validate the build

The dedicated server's `Assembly-CSharp.dll` is expected to contain `ChatManager`, `Player`, `INetworkPlayer`, and `Rewired.Player` (chat/networking are server-side; no-autopilot-mod compiles UI code against the same dir). This task proves it.

**Files:** none (verification only)

- [ ] **Step 1: Push the branch and trigger a manual run**

```bash
git push -u origin <branch>
gh workflow run release-build.yml --ref <branch>
gh run watch
```

Expected: all steps green; "Verify distribution zip contents" prints `Sitrep.dll`, `onnxruntime.dll`, `espeak/espeak-ng.exe`, etc.; a `sitrep-1.0.0.zip` artifact exists.

- [ ] **Step 2: If the build fails with missing types**

A compile error like `The type or namespace name 'ChatManager' could not be found` (or `Player`/`Rewired`) means the dedicated server's `Assembly-CSharp.dll` is trimmed vs. the client. **Fallback:** commit the three game-owned client DLLs (`Assembly-CSharp.dll`, `Mirage.dll`, `Rewired_Core.dll`) from a local install into `plugin/refs/`, and in the workflow copy `plugin/refs/*` into `$game/NuclearOption_Data/Managed/` (after the SteamCMD copy, so committed refs win). This keeps `Sitrep.csproj` untouched. Record the outcome of this spike in the plan notes.

- [ ] **Step 3: Commit any spike fixes**

```bash
git add -A
git commit -m "ci: fix release build after spike"
```

---

### Task 6: Document the release process

**Files:**
- Modify: `AGENTS.md`
- Modify: `docs/architecture.md`

- [ ] **Step 1: Append a Release section to AGENTS.md**

Add after the "Config Persistence" section:

```markdown
---

## Releases & CI

- **Build**: `.github/workflows/release-build.yml` (ubuntu-24.04). Compile-time game refs come from the free Nuclear Option **dedicated server** (Steam app `3930080`) downloaded via SteamCMD (cached); BepInEx/0Harmony from the BepInEx 5 release. `dotnet build plugin\Sitrep.csproj -c Release` produces `sitrep-<Version>.zip` via the `CreateDistZip` target.
- **Trigger**: push a `v*` tag (e.g. `v1.1.0`) → workflow builds, uploads an artifact, and creates a GitHub Release with the zip. `workflow_dispatch` runs the build without a release.
- **Version bumps**: keep `plugin/Sitrep.csproj` `<Version>` and `plugin/src/MyPluginInfo.cs` `PLUGIN_VERSION` in sync and bump both per release (NOMNOM uses the DLL metadata version).
- **Distribution layout (NOMM)**: the zip is **flat** — `Sitrep.dll`, dependency DLLs, `onnxruntime.dll`, and `espeak/` at the archive root. NOMM extracts it into `BepInEx/plugins/Sitrep/`. On first run the plugin copies `onnxruntime.dll` to the game root (`EnsureOnnxRuntimeNative`) for native resolution; espeak is found via the `espeak/` folder next to the plugin.
- **NOMM registry**: after publishing a release, register SITREP in the NOMNOM manifest registry (https://github.com/KopterBuzz/NOMNOM) so NOMM can install it.
```

- [ ] **Step 2: Append a packaging subsection to docs/architecture.md**

```markdown
## Release Packaging & CI

Release builds are produced by the GitHub Actions workflow `.github/workflows/release-build.yml`. CI obtains game reference assemblies from the free Nuclear Option dedicated server via SteamCMD and reconstructs `NuclearOption_Data/Managed/` + `BepInEx/core/` for the existing `$(NuclearOptionRoot)` HintPaths — no game DLLs are committed.

`CreateDistZip` (Release) stages a flat, NOMM-compatible archive:
`Sitrep.dll` + managed deps + `onnxruntime.dll` (sourced from the OnnxRuntime NuGet `runtimes/win-x64/native/`) + `espeak/` at the zip root. NOMM extracts this into `BepInEx/plugins/Sitrep/`. At startup `SitrepPlugin.EnsureOnnxRuntimeNative()` copies `onnxruntime.dll` from the plugin folder to the game root so the native library is findable; `TtsEngine.FindEspeakBinary` resolves espeak from the `espeak/` folder next to the assembly.

Tag `v*` pushes trigger the workflow and create a GitHub Release with the zip.
```

- [ ] **Step 3: Update the project tree in AGENTS.md**

Add to the `plugin/` tree listing (after the `docs/` entries):

```
.github/workflows/release-build.yml  # Release build: SteamCMD refs, NOMM zip, GitHub Release
```

- [ ] **Step 4: Commit**

```bash
git add AGENTS.md docs/architecture.md
git commit -m "docs: document release CI and NOMM packaging"
```

---

### Task 7: Manual NOMM verification (on the user's machine)

Cannot be automated (needs the real game + NOMM). Do once after a successful tag release.

**Files:** none

- [ ] **Step 1: Install via NOMM**

Open NOMM → the mod should appear once registered in NOMNOM. Install SITREP. Confirm it lands in `BepInEx/plugins/Sitrep/` containing `Sitrep.dll`, `onnxruntime.dll`, `espeak/`.

- [ ] **Step 2: Verify runtime**

Launch Nuclear Option. Confirm:
1. TTS works (native `onnxruntime.dll` was deployed to the game root — check for the "Deployed onnxruntime.dll to game root" log line).
2. Chat overlay/settings UI renders.
3. `%APPDATA%/sitrep/espeak/` fallback isn't required because the plugin-folder `espeak/` was found.

If TTS fails with an ONNX native-load error, the `EnsureOnnxRuntimeNative` copy is failing — verify the plugin can write to the game root and that `onnxruntime.dll` version matches `Microsoft.ML.OnnxRuntime.dll` (both must be 1.20.x).

---

## Self-Review

- **Spec coverage:** Release-build workflow (Tasks 1-4), validated by a real run (Task 5), documented (Task 6), and end-goal NOMM compatibility verified manually (Task 7). The workflow produces artifacts + GitHub Releases on tags, satisfying "release build" + "releases that can go into NOMM".
- **Placeholder scan:** Every task has concrete code/YAML/commands. No TODOs.
- **Type consistency:** `EnsureOnnxRuntimeNative` defined in Task 3 is referenced only there; `CreateDistZip` produced in Task 2 is invoked by `dotnet build -c Release` (Task 4); `sitrep-$(Version).zip` name is consistent between csproj and workflow glob `plugin/bin/Release/sitrep-*.zip`. `Microsoft.NETFramework.ReferenceAssemblies` (Task 1) is required for the Linux build in Task 4.
