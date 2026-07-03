# DLL-Only Conversion Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Eliminate the Rust/Tauri backend and render all UI inside the Unity game window, producing a single `Sitrep.dll` BepInEx plugin.

**Architecture:** The existing two-process architecture (plugin → TCP → Rust TTS + DSP + audio + Tauri UI) becomes a single BepInEx plugin running entirely in the Unity Mono runtime. Kokoro TTS runs via ONNX Runtime, audio playback via NAudio, DSP via a ported C# signal chain, and the chat overlay as a Unity uGUI canvas. All settings persist to `%APPDATA%/sitrep/config.json` via `System.Text.Json`.

**Tech Stack:** C# (.NET Framework 4.8/net472), BepInEx 5 Mono, Harmony, ONNX Runtime (Microsoft.ML.OnnxRuntime), NAudio, Kokoro ONNX model, Unity uGUI (Text, Image, Canvas, ScrollRect)

**Caveat:** KokoroSharp targets .NET 8.0, which is NOT compatible with Unity Mono. The plan uses `Microsoft.ML.OnnxRuntime` (netstandard2.0) directly as the safe, compatible choice. If KokoroSharp adds netstandard2.0 support in the future, Task 6 can be swapped out.

**Hot Reload:** Every plugin `OnDestroy()` must clean up all resources (Harmony patches, audio, UI canvas, threads). This enables ScriptEngine (F6) hot reload — see `docs/live-reload.md`. The ScriptEngine setup is Task 1 — do it first so every subsequent edit can be tested with F6.

---

## File Structure

### New/Modified Files (in `plugin/`)

```
plugin/
  SitrepPlugin.cs           — Plugin entry point (rewritten)
  Sitrep.csproj             — NEW: SDK-style project
  Directory.Build.props     — NEW: Shared MSBuild properties
  Directory.Build.user.props.example — NEW: Local game path override
  src/
    Config/
      AppConfig.cs          — Config model + JSON persistence
      PlayerDspConfig.cs    — Per-player DSP override config
    Tts/
      TtsEngine.cs          — Kokoro ONNX inference wrapper
      VoiceMetadata.cs      — 28 voice definitions
    Audio/
      AudioPlayer.cs        — NAudio playback wrapper
      RadioChannel.cs       — Full DSP chain (Biquad, Compressor, CVSD, noise)
      BiquadFilter.cs       — Biquad filter (LP/HP/BP/Peaking)
      CvsdCodec.cs          — 16kbps CVSD bitcrush
    Download/
      ModelDownloader.cs    — HttpClient streaming download
    Ui/
      ChatOverlay.cs        — uGUI chat log canvas
      SettingsPanel.cs      — IMGUI settings window
    Core/
      MessageQueue.cs       — TTS job queue + processing loop
      VoiceResolver.cs      — Per-player voice + DSP resolution
```

### Removed/Deprecated

```
src-tauri/                  — Entire Rust backend (kept for reference, not built)
plugin/SitrepPlugin.cs      — Replaced by new structure
scripts/build-plugin.ps1    — Replaced by dotnet build
```

---

### Task 1: Hot Reload Setup (ScriptEngine)

**Files:**
- None (works off existing project)

Install **BepInEx.Debug** (ScriptEngine) so the entire dev cycle becomes: edit → build → F6 in-game.

- [ ] **Download and install BepInEx.Debug**

   Download `BepInEx_Debug_x64.zip` from the [BepInEx releases page](https://github.com/BepInEx/BepInEx/releases) matching the installed BepInEx version. Extract into the game root directory. This adds:
   - `BepInEx/scripts/` — hot-reloadable plugin directory
   - `BepInEx/debug/` — debug tools
   - F6 binds to reload all scripts

- [ ] **Verify it works with the current plugin**

   Copy the existing `Sitrep.dll` to `BepInEx/scripts/`. Launch the game, press F6, confirm the console logs a reload.

### Task 2: Project Infrastructure

**Files:**
- Create: `plugin/Sitrep.csproj`
- Create: `plugin/Directory.Build.props`
- Create: `plugin/Directory.Build.user.props.example`
- Modify: `scripts/build-plugin.ps1` → use `dotnet build`

- [ ] **Create SDK-style .csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net472</TargetFramework>
    <LangVersion>latest</LangVersion>
    <AllowUnsafeBlocks>false</AllowUnsafeBlocks>
    <AssemblyName>Sitrep</AssemblyName>
    <RootNamespace>Sitrep</RootNamespace>
    <OutputPath>bin\$(Configuration)</OutputPath>
    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="BepInEx.PluginInfoProps" Version="2.1.0" />
    <PackageReference Include="Microsoft.ML.OnnxRuntime" Version="1.20.*" />
    <PackageReference Include="NAudio" Version="2.2.*" />
    <PackageReference Include="System.Text.Json" Version="8.0.*" />
  </ItemGroup>

  <ItemGroup>
    <Reference Include="Assembly-CSharp">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\Assembly-CSharp.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="Mirage">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\Mirage.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\UnityEngine.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.CoreModule">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\UnityEngine.CoreModule.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.UI">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\UnityEngine.UI.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.IMGUIModule">
      <HintPath>$(NuclearOptionRoot)\NuclearOption_Data\Managed\UnityEngine.IMGUIModule.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="BepInEx">
      <HintPath>$(NuclearOptionRoot)\BepInEx\core\BepInEx.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="0Harmony">
      <HintPath>$(NuclearOptionRoot)\BepInEx\core\0Harmony.dll</HintPath>
      <Private>false</Private>
    </Reference>
  </ItemGroup>

  <!-- Deploy to game plugins dir on build -->
  <Target Name="DeployToGame" AfterTargets="Build" Condition="'$(Configuration)' == 'Debug'">
    <Copy SourceFiles="$(OutputPath)\Sitrep.dll" DestinationFolder="$(NuclearOptionRoot)\BepInEx\plugins" />
    <Copy SourceFiles="$(OutputPath)\Sitrep.pdb" DestinationFolder="$(NuclearOptionRoot)\BepInEx\plugins" Condition="Exists('$(OutputPath)\Sitrep.pdb')" />
  </Target>

  <!-- Copy to scripts/ for ScriptEngine hot reload (F6) -->
  <Target Name="DeployToScripts" AfterTargets="Build" Condition="'$(Configuration)' == 'Debug'">
    <Copy SourceFiles="$(OutputPath)\Sitrep.dll" DestinationFolder="$(NuclearOptionRoot)\BepInEx\scripts" />
  </Target>
</Project>
```

- [ ] **Create Directory.Build.props**

```xml
<Project>
  <PropertyGroup>
    <NuclearOptionRoot Condition="'$(NuclearOptionRoot)' == ''">C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option</NuclearOptionRoot>
  </PropertyGroup>
  <!-- Import user-local overrides (not committed) -->
  <Import Project="Directory.Build.user.props" Condition="Exists('Directory.Build.user.props')" />
</Project>
```

- [ ] **Create Directory.Build.user.props.example**

```xml
<Project>
  <PropertyGroup>
    <NuclearOptionRoot>D:\SteamLibrary\steamapps\common\Nuclear Option</NuclearOptionRoot>
  </PropertyGroup>
</Project>
```

- [ ] **Update build-plugin.ps1** to use `dotnet build`

```powershell
param(
    [string]$Configuration = "Debug",
    [string]$ProjectDir = "$PSScriptRoot\..\plugin"
)

Write-Host "Building Sitrep plugin..."
Write-Host "  Project: $ProjectDir\Sitrep.csproj"
Write-Host "  Configuration: $Configuration"
Write-Host ""

$result = dotnet build "$ProjectDir\Sitrep.csproj" -c $Configuration $args

if ($LASTEXITCODE -eq 0) {
    Write-Host "SUCCESS" -ForegroundColor Green
} else {
    Write-Host "FAILED: Exit code $LASTEXITCODE" -ForegroundColor Red
    exit $LASTEXITCODE
}
```

---

### Task 3: Config Module

**Files:**
- Create: `plugin/src/Config/AppConfig.cs`
- Create: `plugin/src/Config/PlayerDspConfig.cs`

Port `config.rs` directly to C#:

- [ ] **Create PlayerDspConfig.cs**

```csharp
namespace Sitrep.Config
{
    public class PlayerDspConfig
    {
        public float? FilterOffset { get; set; }
        public float? NoiseFloorOffset { get; set; }
        public float? HumOffset { get; set; }
        public float? DriveOffset { get; set; }
    }
}
```

- [ ] **Create PlayerDspConfig.cs**

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Sitrep.Config
{
    public class AppConfig
    {
        public string SelectedVoice { get; set; } = "af_heart";
        public float Speed { get; set; } = 1.0f;
        public float Volume { get; set; } = 3.0f;
        public string ModelPath { get; set; }
        public string VoicesPath { get; set; }
        public List<string> FavoriteVoices { get; set; } = new();
        public bool RadioEffect { get; set; } = true;
        public float UiScale { get; set; } = 1.0f;
        public List<string> BlacklistedPlayers { get; set; } = new();
        public Dictionary<string, string> PlayerVoiceOverrides { get; set; } = new();
        public float SignalQuality { get; set; } = 0.7f;
        public Dictionary<string, PlayerDspConfig> PlayerDspOverrides { get; set; } = new();
        public float DspDepth { get; set; } = 1.0f;
        public bool AutoAssignVoices { get; set; } = false;

        private static string DataDir()
        {
            var appData = Environment.GetEnvironmentVariable("APPDATA")
                ?? ".";
            var dir = Path.Combine(appData, "sitrep");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string ConfigPath() => Path.Combine(DataDir(), "config.json");

        public AppConfig()
        {
            var dir = DataDir();
            ModelPath = Path.Combine(dir, "kokoro-v1.0.onnx");
            VoicesPath = Path.Combine(dir, "voices-v1.0.bin");
        }

        public static AppConfig Load()
        {
            var path = ConfigPath();
            if (!File.Exists(path)) return new AppConfig();
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
            }
            catch
            {
                return new AppConfig();
            }
        }

        public void Save()
        {
            var path = ConfigPath();
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
    }
}
```

---

### Task 4: Voice Metadata

**Files:**
- Create: `plugin/src/Tts/VoiceMetadata.cs`

Port the 28-voice list from `tts.rs`:

```csharp
using System.Collections.Generic;

namespace Sitrep.Tts
{
    public class VoiceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Gender { get; set; }
    }

    public static class VoiceMetadata
    {
        public static List<VoiceInfo> All { get; } = new()
        {
            new() { Id = "af_heart",   Name = "Heart",   Gender = "F" },
            new() { Id = "af_alloy",   Name = "Alloy",   Gender = "F" },
            new() { Id = "af_aoede",   Name = "Aoede",   Gender = "F" },
            new() { Id = "af_bella",   Name = "Bella",   Gender = "F" },
            new() { Id = "af_jessica", Name = "Jessica", Gender = "F" },
            new() { Id = "af_kore",    Name = "Kore",    Gender = "F" },
            new() { Id = "af_nicole",  Name = "Nicole",  Gender = "F" },
            new() { Id = "af_nova",    Name = "Nova",    Gender = "F" },
            new() { Id = "af_river",   Name = "River",   Gender = "F" },
            new() { Id = "af_sarah",   Name = "Sarah",   Gender = "F" },
            new() { Id = "af_sky",     Name = "Sky",     Gender = "F" },
            new() { Id = "am_adam",    Name = "Adam",    Gender = "M" },
            new() { Id = "am_echo",    Name = "Echo",    Gender = "M" },
            new() { Id = "am_eric",    Name = "Eric",    Gender = "M" },
            new() { Id = "am_fenrir",  Name = "Fenrir",  Gender = "M" },
            new() { Id = "am_liam",    Name = "Liam",    Gender = "M" },
            new() { Id = "am_michael", Name = "Michael", Gender = "M" },
            new() { Id = "am_onyx",    Name = "Onyx",    Gender = "M" },
            new() { Id = "am_puck",    Name = "Puck",    Gender = "M" },
            new() { Id = "am_santa",   Name = "Santa",   Gender = "M" },
            new() { Id = "bf_emma",    Name = "Emma",    Gender = "F" },
            new() { Id = "bf_isabella",Name = "Isabella",Gender = "F" },
            new() { Id = "bf_alice",   Name = "Alice",   Gender = "F" },
            new() { Id = "bf_lily",    Name = "Lily",    Gender = "F" },
            new() { Id = "bm_george",  Name = "George",  Gender = "M" },
            new() { Id = "bm_lewis",   Name = "Lewis",   Gender = "M" },
            new() { Id = "bm_daniel",  Name = "Daniel",  Gender = "M" },
            new() { Id = "bm_fable",   Name = "Fable",   Gender = "M" },
        };
    }
}
```

---

### Task 5: Model Download Module

**Files:**
- Create: `plugin/src/Download/ModelDownloader.cs`

Port `download.rs` to C#. Uses `HttpClient` with streaming and a progress callback:

```csharp
using System;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;

namespace Sitrep.Download
{
    public static class ModelDownloader
    {
        public const string ModelUrl =
            "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/kokoro-v1.0.onnx";
        public const string VoicesUrl =
            "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/voices-v1.0.bin";

        public static async Task DownloadFileAsync(string url, string destPath,
            Action<long, long> onProgress = null)
        {
            var dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            var total = response.Content.Headers.ContentLength ?? -1;
            using var stream = await response.Content.ReadAsStreamAsync();
            using var fileStream = File.Create(destPath);

            var buffer = new byte[81920];
            long read = 0;
            int bytesRead;
            while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length)) > 0)
            {
                await fileStream.WriteAsync(buffer, 0, bytesRead);
                read += bytesRead;
                onProgress?.Invoke(read, total);
            }
        }

        public static long FileSize(string path)
        {
            try { return new FileInfo(path).Length; }
            catch { return 0; }
        }
    }
}
```

---

### Task 6: TTS Engine

**Files:**
- Create: `plugin/src/Tts/TtsEngine.cs`

Uses `Microsoft.ML.OnnxRuntime` directly to load the Kokoro ONNX model. This requires implementing the Kokoro inference pipeline (tokenization, model forward pass, audio decoding) in C#. This is the most complex task.

```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Sitrep.Tts
{
    public class TtsEngine
    {
        private readonly string _modelPath;
        private readonly string _voicesPath;
        private InferenceSession _session;
        private bool _loaded;
        private readonly object _lock = new();

        public TtsEngine(string modelPath, string voicesPath)
        {
            _modelPath = modelPath;
            _voicesPath = voicesPath;
        }

        public bool IsLoaded => _loaded;

        public void Load()
        {
            if (!File.Exists(_modelPath))
                throw new FileNotFoundException("Model not found", _modelPath);
            if (!File.Exists(_voicesPath))
                throw new FileNotFoundException("Voices not found", _voicesPath);

            var options = new SessionOptions();
            // CPU provider by default; could add CUDA/DirectML
            _session = new InferenceSession(_modelPath, options);
            // Load voice embeddings from voicesPath into memory
            _loaded = true;
        }

        public float[] Synthesize(string text, string voice, float speed)
        {
            if (!_loaded) throw new InvalidOperationException("TTS not loaded");

            lock (_lock)
            {
                // 1. Tokenize text (phonemize)
                // 2. Build input tensors (phoneme IDs, style embeddings from voice file)
                // 3. Run inference session
                // 4. Decode output audio tensor → float[]
                // 5. Optionally apply speed adjustment via sample rate conversion

                // Placeholder: returns empty audio
                return Array.Empty<float>();
            }
        }

        public void Dispose()
        {
            _session?.Dispose();
            _session = null;
            _loaded = false;
        }
    }
}
```

**IMPORTANT:** This task requires implementing the Kokoro ONNX model's full inference pipeline:

- **Inspect model signature** — Open `kokoro-v1.0.onnx` in [Netron](https://netron.app/) to see input/output tensor names, shapes, and types
- **Phonemization** — The model expects phoneme IDs, not raw text. Use the `misaki` G2P engine (Python, referenced in Kokoro docs) or extract the tokenizer vocabulary from the Rust `kokoros` crate. This is the hardest part — the phoneme-to-ID mapping must exactly match what the model was trained with
- **Voice embeddings** — `voices-v1.0.bin` contains concatenated float arrays (one per voice name). Read the file, parse by known voice names and embedding dimension
- **Build input tensors** — Construct `Tensor<float>` for each expected input (phoneme IDs, style embedding, speed, tone, etc.) using `DenseTensor<float>(dimensions)`
- **Run inference** — `_session.Run(runOptions, inputNames, inputTensors, outputNames)` returns `IDisposableReadOnlyCollection<DisposableNamedOnnxValue>`
- **Decode output** — Extract audio float array from the output tensor

Reference implementations to read:
- Rust: `kokoros` crate's `tts_raw_audio()` method
- Python: `kokoro-onnx` PyPI package source (in `kokoro_onnx/__init__.py`)
- C#: KokoroSharp source on GitHub — targets .NET 8.0 but the inference logic (input tensor construction, output decoding) is framework-agnostic

If the ONNX Runtime approach proves too complex, fall back to spawning a helper process (the existing Rust binary) via stdin/stdout for TTS only.

---

### Task 7: Audio Player (NAudio)

**Files:**
- Create: `plugin/src/Audio/AudioPlayer.cs`

Wraps NAudio `WasapiOut` for audio playback:

```csharp
using NAudio.Wave;
using System;
using System.Linq;

namespace Sitrep.Audio
{
    public class AudioPlayer : IDisposable
    {
        private WasapiOut _output;
        private MixingWaveProvider32 _mixer;

        public AudioPlayer()
        {
            // NOTE: MixingWaveProvider32 is not a standard NAudio class.
            // Use NAudio's WaveMixerStream32 or implement a custom mixing provider:
            //   _mixer = new WaveMixerStream32 { AutoStop = false };
            //   _output.Init(_mixer);
            // See NAudio docs for mixing multiple input streams.
            _mixer = new MixingWaveProvider32();
            _output = new WasapiOut();
            _output.Init(_mixer);
            _output.Play();
        }

        public int QueueDepth => _mixer.InputStreams.Count;

        public void PlaySamples(float[] samples, int sampleRate, float volume)
        {
            var scaled = ApplyVolume(samples, volume);
            var bytes = ConvertTo16BitPcm(scaled);
            var provider = new RawSourceWaveStream(bytes, new WaveFormat(sampleRate, 16, 1));
            _mixer.AddInputStream(new WaveChannel32(provider));
        }

        public void PlayWithRadio(float[] ttsSamples, int sampleRate, float volume,
            long squelchMs, float signalQuality, string playerName,
            PlayerDspConfig playerDsp, float dspDepth)
        {
            var channel = new RadioChannel(sampleRate, signalQuality, playerName, playerDsp);
            var processed = channel.ProcessBuffer(ttsSamples);

            var depth = Math.Clamp(dspDepth, 0f, 1f);
            var mixed = new float[ttsSamples.Length];
            for (int i = 0; i < ttsSamples.Length; i++)
                mixed[i] = ttsSamples[i] * (1f - depth) + processed[i] * depth;

            var squelchPre = channel.GenerateSquelch(squelchMs, true);
            var squelchPost = channel.GenerateSquelch(squelchMs, true);
            var final = new float[squelchPre.Length + mixed.Length + squelchPost.Length];
            squelchPre.CopyTo(final, 0);
            mixed.CopyTo(final, squelchPre.Length);
            squelchPost.CopyTo(final, squelchPre.Length + mixed.Length);

            PlaySamples(final, sampleRate, volume);
        }

        private static float[] ApplyVolume(float[] samples, float volume)
        {
            var result = new float[samples.Length];
            for (int i = 0; i < samples.Length; i++)
                result[i] = samples[i] * volume;
            return result;
        }

        private static byte[] ConvertTo16BitPcm(float[] samples)
        {
            var bytes = new byte[samples.Length * 2];
            for (int i = 0; i < samples.Length; i++)
            {
                var clamped = Math.Clamp(samples[i], -1f, 1f);
                var shortVal = (short)(clamped * 32767f);
                bytes[i * 2] = (byte)(shortVal & 0xFF);
                bytes[i * 2 + 1] = (byte)((shortVal >> 8) & 0xFF);
            }
            return bytes;
        }

        public void Dispose()
        {
            _output?.Stop();
            _output?.Dispose();
            _mixer?.RemoveAllInputStreams();
        }
    }
}
```

---

### Task 8: DSP Chain (RadioChannel, Biquad, CVSD)

**Files:**
- Create: `plugin/src/Audio/BiquadFilter.cs`
- Create: `plugin/src/Audio/CvsdCodec.cs`
- Create: `plugin/src/Audio/RadioChannel.cs`

Port `audio.rs` in full. Each struct maps to a C# class:

**BiquadFilter.cs** — Port `Biquad` struct exactly:
- Static factory methods: `Lowpass(sr, freq, q)`, `Highpass(...)`, `Bandpass(...)`, `Peaking(...)`
- Instance method: `float Process(float input)`

**CvsdCodec.cs** — Port `CvsdCodec` struct exactly:
- Constructor takes `sampleRate`
- `float Process(float input)` — 16kbps delta-sigma encoding/decoding

**RadioChannel.cs** — Port `RadioChannel`:
- Constructor takes `sampleRate, signalQuality, playerName, playerDsp`
- Uses DJB2 hash (`hash_player_name`) for per-player deterministic variation
- `float[] ProcessBuffer(float[] ttsSamples)` — Full chain:
  1. Highpass filter (300Hz)
  2. Compressor/AGC (threshold 0.08, ratio 8:1, makeup 2x)
  3. Soft clip saturation (exponential waveshaper)
  4. Lowpass filter (3kHz) + resonant peak (2.3kHz, +5dB)
  5. Mix noise floor + hum + flutter + dropouts + crackle (modulated by `signalQuality`)
  6. CVSD bitcrush
- `float[] GenerateSquelch(long durationMs, bool includeClick)` — PTT click + noise burst with bandpass + fade envelope
- Helper: `uint HashPlayerName(string name)` — DJB2
- Helper: `float SeedF32(ulong hash, float min, float max)`

The C# port should use `System.Random` with a seeded instance (from player name hash) instead of `rand::thread_rng()`.

---

### Task 9: Message Queue + Orchestration

**Files:**
- Create: `plugin/src/Core/MessageQueue.cs`
- Create: `plugin/src/Core/VoiceResolver.cs`

Port the `process_background()` loop from `lib.rs:759-921` into C# classes:

**MessageQueue.cs:**

```csharp
using System.Collections.Concurrent;
using System.Threading;
using Sitrep.Tts;
using Sitrep.Audio;
using Sitrep.Config;

namespace Sitrep.Core
{
    public class ChatMessage
    {
        public string MsgType { get; set; }
        public string Player { get; set; }
        public string Message { get; set; }
        public bool RunTts { get; set; }
    }

    public class MessageQueue : IDisposable
    {
        private readonly ConcurrentQueue<ChatMessage> _queue = new();
        private readonly TtsEngine _tts;
        private readonly AudioPlayer _audio;
        private readonly AppConfig _config;
        private readonly AutoResetEvent _signal = new(false);
        private readonly CancellationTokenSource _cts = new();
        private Thread _worker;

        public event Action<ChatMessage> OnMessageReceived;
        public event Action<int> OnQueueDepthChanged;
        public event Action<string> OnSpeaking;
        public event Action<string> OnError;

        public int Depth => _queue.Count;
        // Blacklist is checked inline in ProcessLoop — no separate class needed

        public void Enqueue(ChatMessage msg)
        {
            _queue.Enqueue(msg);
            OnMessageReceived?.Invoke(msg);
            OnQueueDepthChanged?.Invoke(_queue.Count);
            _signal.Set();
        }

        public void Start()
        {
            _worker = new Thread(ProcessLoop) { IsBackground = true };
            _worker.Start();
        }

        private void ProcessLoop()
        {
            while (!_cts.IsCancellationRequested)
            {
                while (_queue.TryDequeue(out var msg))
                {
                    OnQueueDepthChanged?.Invoke(_queue.Count);

                    // Skip empty players
                    if (string.IsNullOrEmpty(msg.Player)) continue;

                    // Check blacklist
                    if (_config.BlacklistedPlayers.Contains(msg.Player)) continue;

                    // Check TTS loaded
                    if (!_tts.IsLoaded) continue;

                    // Resolve voice and DSP
                    var voice = VoiceResolver.Resolve(_config, msg.Player);
                    var dsp = VoiceResolver.ResolveDsp(_config, msg.Player);

                    // Synthesize
                    var samples = _tts.Synthesize(msg.Message, voice, _config.Speed);

                    // Play
                    if (_config.RadioEffect)
                    {
                        _audio.PlayWithRadio(samples, 24000, _config.Volume, 200,
                            _config.SignalQuality, msg.Player, dsp, _config.DspDepth);
                    }
                    else
                    {
                        _audio.PlaySamples(samples, 24000, _config.Volume);
                    }

                    OnSpeaking?.Invoke(msg.Message);
                }

                // Wait for signal or poll every 200ms
                _signal.WaitOne(200);
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _worker?.Join(1000);
            _signal.Dispose();
            _cts.Dispose();
        }
    }
}
```

**VoiceResolver.cs:**

```csharp
using System.Collections.Generic;
using Sitrep.Config;
using Sitrep.Tts;

namespace Sitrep.Core
{
    public static class VoiceResolver
    {
        public static string Resolve(AppConfig config, string player)
        {
            if (config.PlayerVoiceOverrides.TryGetValue(player, out var voice))
                return voice;
            if (config.AutoAssignVoices)
                return PickVoiceForPlayer(player, config.SelectedVoice);
            return config.SelectedVoice;
        }

        public static PlayerDspConfig ResolveDsp(AppConfig config, string player)
        {
            config.PlayerDspOverrides.TryGetValue(player, out var dsp);
            return dsp;
        }

        private static string PickVoiceForPlayer(string playerName, string excludeVoice)
        {
            var filtered = VoiceMetadata.All.FindAll(v => v.Id != excludeVoice);
            if (filtered.Count == 0)
                return VoiceMetadata.All[0].Id;
            var hash = Djb2Hash(playerName);
            var idx = hash % (uint)filtered.Count;
            return filtered[(int)idx].Id;
        }

        private static uint Djb2Hash(string s)
        {
            uint hash = 5381;
            foreach (char c in s)
                hash = (hash << 5) + hash + (uint)c;
            return hash;
        }
    }
}
```

---

### Task 10: Chat UI (uGUI Canvas)

**Files:**
- Create: `plugin/src/Ui/ChatOverlay.cs`

Creates a uGUI canvas with a scrollable chat log. Pattern from MissileETA (uGUI Text on canvas).

```csharp
using UnityEngine;
using UnityEngine.UI;
using Sitrep.Core;

namespace Sitrep.Ui
{
    public class ChatOverlay
    {
        private GameObject _canvas;
        private GameObject _logText;
        private Text _textComponent;
        private ScrollRect _scrollRect;
        private string _buffer = "";
        private const int MaxLines = 200;

        public void Create()
        {
            // Create ScreenSpaceOverlay canvas
            _canvas = new GameObject("SitrepChatCanvas", typeof(Canvas), typeof(CanvasScaler));
            _canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            Object.DontDestroyOnLoad(_canvas);

            // Set position/size (bottom-left of screen)
            var rect = _canvas.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(0, 0);
            rect.anchorMax = new Vector2(0.4f, 0.35f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            // ScrollRect for scrollable log
            var scrollGo = new GameObject("ScrollRect", typeof(RectTransform), typeof(ScrollRect), typeof(Image));
            scrollGo.transform.SetParent(_canvas.transform, false);
            var scrollRectRt = scrollGo.GetComponent<RectTransform>();
            scrollRectRt.anchorMin = Vector2.zero;
            scrollRectRt.anchorMax = Vector2.one;
            scrollRectRt.offsetMin = new Vector2(10, 10);
            scrollRectRt.offsetMax = new Vector2(-10, -10);
            scrollGo.GetComponent<Image>().color = new Color(0, 0, 0, 0.4f);

            // Content viewport
            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(scrollGo.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0, 1);
            contentRt.anchorMax = new Vector2(1, 1);
            contentRt.pivot = new Vector2(0, 1);
            contentRt.sizeDelta = new Vector2(0, 0);

            // Text element
            _logText = new GameObject("ChatText", typeof(RectTransform), typeof(Text));
            _logText.transform.SetParent(contentGo.transform, false);
            _textComponent = _logText.GetComponent<Text>();
            _textComponent.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            _textComponent.fontSize = 14;
            _textComponent.color = new Color(0.2f, 1f, 0.6f, 0.9f);
            _textComponent.alignment = TextAnchor.LowerLeft;
            _textComponent.horizontalOverflow = HorizontalWrapMode.Wrap;
            _textComponent.verticalOverflow = VerticalWrapMode.Truncate;

            // Wire up ScrollRect
            _scrollRect = scrollGo.GetComponent<ScrollRect>();
            _scrollRect.content = contentRt;
            _scrollRect.viewport = scrollGo.GetComponent<RectTransform>();
            _scrollRect.vertical = true;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;
        }

        public void AppendMessage(string player, string message, string voice)
        {
            var timestamp = System.DateTime.Now.ToString("HH:mm:ss");
            var line = $"[{timestamp}] <color=#88ffbb>{player}</color> {message}";
            _buffer = _buffer + "\n" + line;

            // Trim to MaxLines
            var lines = _buffer.Split('\n');
            if (lines.Length > MaxLines)
                _buffer = string.Join("\n", lines, lines.Length - MaxLines, MaxLines);

            _textComponent.text = _buffer;

            // Auto-scroll to bottom
            Canvas.ForceUpdateCanvases();
            _scrollRect.verticalNormalizedPosition = 0f;
        }

        public void Destroy()
        {
            if (_canvas != null)
                Object.Destroy(_canvas);
        }
    }
}
```

---

### Task 11: Settings IMGUI Panel

**Files:**
- Create: `plugin/src/Ui/SettingsPanel.cs`

IMGUI settings panel (F6 toggle), pattern from WeatherController and no-autopilot-mod:

```csharp
using UnityEngine;
using Sitrep.Config;
using Sitrep.Tts;
using System.Linq;

namespace Sitrep.Ui
{
    public class SettingsPanel
    {
        private bool _visible;
        private Rect _windowRect = new(20, 20, 350, 500);
        private readonly AppConfig _config;
        private readonly System.Action _testTtsCallback;
        private Vector2 _scrollPos;
        private int _selectedVoiceIndex;

        public SettingsPanel(AppConfig config, System.Action testTtsCallback)
        {
            _config = config;
            _testTtsCallback = testTtsCallback;
            _selectedVoiceIndex = VoiceMetadata.All.FindIndex(v => v.Id == config.SelectedVoice);
            if (_selectedVoiceIndex < 0) _selectedVoiceIndex = 0;
        }

        public void Toggle() => _visible = !_visible;

        public void OnGUI()
        {
            if (!_visible) return;
            GUI.Window(100, _windowRect, DrawWindow, "SITREP Settings");
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            var voiceNames = VoiceMetadata.All.Select(v => $"{v.Name} ({v.Id})").ToArray();
            _selectedVoiceIndex = GUILayout.SelectionGrid(_selectedVoiceIndex, voiceNames, 1);
            _config.SelectedVoice = VoiceMetadata.All[_selectedVoiceIndex].Id;

            GUILayout.Label("Speed: " + _config.Speed.ToString("F1"));
            _config.Speed = GUILayout.HorizontalSlider(_config.Speed, 0.5f, 2.0f);

            GUILayout.Label("Volume: " + _config.Volume.ToString("F1"));
            _config.Volume = GUILayout.HorizontalSlider(_config.Volume, 0f, 10f);

            _config.RadioEffect = GUILayout.Toggle(_config.RadioEffect, "Radio Effect");

            GUILayout.Label("Signal Quality: " + _config.SignalQuality.ToString("F2"));
            _config.SignalQuality = GUILayout.HorizontalSlider(_config.SignalQuality, 0f, 1f);

            GUILayout.Label("DSP Depth: " + _config.DspDepth.ToString("F2"));
            _config.DspDepth = GUILayout.HorizontalSlider(_config.DspDepth, 0f, 1f);

            if (GUILayout.Button("Save"))
                _config.Save();

            if (GUILayout.Button("Test Voice"))
                _testTtsCallback?.Invoke();

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUI.DragWindow();
        }
    }
}
```

---

### Task 12: Plugin Entry Point (Rewrite)

**Files:**
- Modify: `plugin/SitrepPlugin.cs` (complete rewrite)

Wires everything together. The old TCP-based communication is replaced by direct method calls from Harmony patches.

```csharp
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Sitrep.Config;
using Sitrep.Core;
using Sitrep.Tts;
using Sitrep.Audio;
using Sitrep.Ui;
using UnityEngine;

namespace Sitrep
{
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    public class SitrepPlugin : BaseUnityPlugin
    {
        internal static new ManualLogSource Logger;
        internal static SitrepPlugin Instance { get; private set; }

        private Harmony _harmony;
        private AppConfig _config;
        private TtsEngine _tts;
        private AudioPlayer _audio;
        private MessageQueue _queue;
        private ChatOverlay _chat;
        private SettingsPanel _settings;

        private ConfigEntry<KeyboardShortcut> _settingsKey;

        private void Awake()
        {
            Instance = this;
            Logger = base.Logger;
            _config = AppConfig.Load();

            // Config bindings for BepInEx.ConfigManager
            _settingsKey = Config.Bind("General", "Settings Key",
                new KeyboardShortcut(KeyCode.F6),
                "Toggle settings panel");

            // Load TTS engine (synchronous in Awake, could be async coroutine)
            try
            {
                _tts = new TtsEngine(_config.ModelPath, _config.VoicesPath);
                _tts.Load();
                Logger.LogInfo("TTS loaded");
            }
            catch (System.Exception ex)
            {
                Logger.LogError($"TTS load failed: {ex.Message}");
            }

            // Initialize audio
            try
            {
                _audio = new AudioPlayer();
            }
            catch (System.Exception ex)
            {
                Logger.LogError($"Audio init failed: {ex.Message}");
            }

            // Create UI
            _chat = new ChatOverlay();
            _chat.Create();
            _settings = new SettingsPanel();

            // Start message queue
            _queue = new MessageQueue();
            _queue.OnMessageReceived += OnChatMessage;
            _queue.OnSpeaking += (text) => Logger.LogInfo($"Speaking: {text}");
            _queue.Start();

            // Apply Harmony patches
            _harmony = new Harmony(MyPluginInfo.PLUGIN_GUID);
            _harmony.PatchAll();
            PatchUserCodes(_harmony);

            Logger.LogInfo("SITREP initialized");
        }

        private void Update()
        {
            // Toggle settings panel
            if (_settingsKey.Value.IsDown())
                _settings.Toggle();
        }

        private void OnGUI()
        {
            _settings?.OnGUI();
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            _queue?.Dispose();
            _chat?.Destroy();
            _audio?.Dispose();
            _tts?.Dispose();
            _config?.Save();
            Logger?.LogInfo("SITREP shut down");
        }

        private void OnChatMessage(ChatMessage msg)
        {
            _chat.AppendMessage(msg.Player, msg.Message, "");
        }

        // Existing Harmony patch targets — unchanged
        public static void SendToAll(string type, string player, string message, bool runTts)
        {
            Instance?._queue?.Enqueue(new ChatMessage
            {
                MsgType = type,
                Player = player,
                Message = message,
                RunTts = runTts
            });
        }

        private void PatchUserCodes(Harmony harmony)
        {
            var type = typeof(ChatManager);
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (m.Name.StartsWith("UserCode_RpcServerMessage"))
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnRpcServer"));
                else if (m.Name.StartsWith("UserCode_TargetReceiveMessage"))
                    harmony.Patch(m, postfix: new HarmonyMethod(typeof(Patches), "OnTargetReceive"));
            }
        }
    }
}
```

---

### Task 13: Update Build Script + Dev Workflow

**Files:**
- Modify: `scripts/build-plugin.ps1` (use dotnet build as shown in Task 1)
- Modify: `.gitignore` to exclude user props

**Dev workflow becomes:**
1. Edit plugin C# code
2. `scripts/build-plugin.ps1` (auto-copies to both `BepInEx/plugins/` and `BepInEx/scripts/`)
3. Alt-tab to game → press **F6** (ScriptEngine hot reload)
4. The plugin unloads via `OnDestroy()` → loads new version via `Awake()`
5. Full cycle: ~3 seconds

No game restarts needed during development.

---

### Task 14: Remove Old Infrastructure

- Archive `src-tauri/` (keep for reference but exclude from build)
- Update `.gitignore` to ignore `src-tauri/target/`
- Update README to reflect new single-DLL architecture
- Remove old `scripts/build-plugin.ps1` csc path (replaced by dotnet build)

---

## Execution Order

Tasks are designed to be implemented in order, each producing testable output. **Task 1 must be first** — it enables the F6 hot reload loop for all subsequent tasks.

1. **Task 1** — Hot reload setup (ScriptEngine). Test: copy plugin to `scripts/`, press F6 in-game, see reload.
2. **Task 2** — Project infrastructure. Test: `dotnet build` succeeds, DLL auto-deploys to `scripts/`.
3. **Task 3** — Config. Test: config loads/saves JSON file.
4. **Task 4** — Voice metadata. Test: `VoiceMetadata.All.Count == 28`.
5. **Task 5** — Download. Test: `DownloadFileAsync` downloads a file.
6. **Task 6** — TTS engine. Test: model loads, `Synthesize` returns audio.
7. **Task 7** — Audio player. Test: `PlaySamples` plays a sine wave.
8. **Task 8** — DSP chain. Test: `RadioChannel.ProcessBuffer` modifies audio.
9. **Task 9** — Message queue. Test: queue processes messages in order.
10. **Task 10** — Chat UI. Test: overlay appears in-game.
11. **Task 11** — Settings panel. Test: F6 toggles settings window.
12. **Task 12** — Plugin entry point. Test: full integration, chat → TTS → audio → UI.
13. **Task 13** — Build workflow. Test: one-command build + deploy.
14. **Task 14** — Cleanup.
