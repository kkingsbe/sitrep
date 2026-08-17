# TTS Reliability Hardening Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make SITREP's chat-to-speech pipeline correct, lossless under normal load, recoverable after failures, and safe during BepInEx ScriptEngine reloads.

**Architecture:** Keep one ordered speech worker, but enqueue immutable speech jobs captured on the Unity thread. Give synthesis and playback explicit cancellation contracts, isolate native/process work behind small interfaces, stream PCM into NAudio with backpressure, and treat model assets as versioned resources installed atomically after integrity validation. Keep Unity UI updates on the main thread while model initialization and downloads run in background tasks.

**Tech Stack:** C# latest on .NET Framework 4.7.2, .NET 8 console contract tests, BepInEx 5, Harmony, Microsoft.ML.OnnxRuntime 1.20.x, NAudio 2.2.x, espeak-ng, System.Text.Json.

---

## File map

**Create**

- `plugin/src/Core/ITtsEngine.cs` — cancellable synthesis seam used by the worker and tests.
- `plugin/src/Audio/IAudioPlayer.cs` — cancellable playback seam used by the worker and tests.
- `plugin/src/Core/SpeechJob.cs` — immutable message plus voice, blacklist, radio, and numeric settings snapshot.
- `plugin/src/Tts/VoiceEmbedding.cs` — preserves NPY shape and selects Kokoro's token-count row.
- `plugin/src/Tts/TokenBatcher.cs` — splits long token streams into model-safe batches.
- `plugin/src/Tts/EspeakPhonemizer.cs` — bounded, cancellable child-process execution.
- `plugin/src/Audio/BufferedAudioWriter.cs` — writes complete PCM payloads into NAudio using backpressure.
- `plugin/src/Download/ModelResource.cs` — URL, size, and SHA-256 metadata plus validation.
- `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj` — Unity-free workflow test executable.
- `plugin/test/Sitrep.TtsWorkflowTests/Program.cs` — queue, embedding, buffering, download, and DSP contracts.

**Modify**

- `plugin/src/Core/MessageQueue.cs` — honor `RunTts`, process immutable jobs, catch per-job failures, and stop cooperatively.
- `plugin/src/Config/AppConfig.cs` — capture immutable speech settings and clone mutable override data.
- `plugin/src/Config/PlayerDspConfig.cs` — add a copy method for worker-safe snapshots.
- `plugin/src/Tts/TtsEngine.cs` — implement the synthesis interface, correct style selection, batch long input, and cancel ONNX runs.
- `plugin/src/Audio/AudioPlayer.cs` — implement lossless buffering and cancellation.
- `plugin/src/Audio/RadioChannel.cs` — apply every player DSP override instead of ignoring three fields.
- `plugin/src/Download/ModelDownloader.cs` — download to a temporary file, validate, atomically install, and support cancellation.
- `plugin/SitrepPlugin.cs` — resolve espeak paths, initialize TTS off the Unity thread, marshal status, and enforce shutdown ordering.
- `plugin/Sitrep.csproj` — compile any explicitly linked test-support files if required; retain net472 compatibility.
- `plugin/test/TtsTest/Program.cs` — pass cancellation and share the corrected engine path.
- `.github/workflows/release-build.yml` — run the new contracts before packaging.
- `docs/architecture.md` — document job snapshots, cancellation, backpressure, and verified resource installation.
- `AGENTS.md` — update development and verification commands.

## Task 1: Add workflow test seams and a contract-test executable

**Files:**

- Create: `plugin/src/Core/ITtsEngine.cs`
- Create: `plugin/src/Audio/IAudioPlayer.cs`
- Create: `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj`
- Create: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`
- Modify: `plugin/src/Tts/TtsEngine.cs`
- Modify: `plugin/src/Audio/AudioPlayer.cs`

- [ ] **Step 1: Define cancellable production interfaces**

```csharp
// plugin/src/Core/ITtsEngine.cs
using System;
using System.Threading;

namespace Sitrep.Core
{
    public interface ITtsEngine : IDisposable
    {
        bool IsLoaded { get; }
        float[] Synthesize(string text, string voice, float speed, CancellationToken cancellationToken);
        void CancelActiveRun();
    }
}
```

```csharp
// plugin/src/Audio/IAudioPlayer.cs
using System;
using System.Threading;
using Sitrep.Config;

namespace Sitrep.Audio
{
    public interface IAudioPlayer : IDisposable
    {
        void PlaySamples(float[] samples, int sampleRate, float volume, CancellationToken cancellationToken);
        void PlayWithRadio(float[] samples, int sampleRate, float volume, long squelchMs,
            float signalQuality, string playerName, PlayerDspConfig playerDsp, float dspDepth,
            CancellationToken cancellationToken);
    }
}
```

- [ ] **Step 2: Make the concrete classes compile against the interfaces without changing behavior yet**

Change declarations to `TtsEngine : ITtsEngine` and `AudioPlayer : IAudioPlayer`. Add the cancellation parameter to current methods, call `cancellationToken.ThrowIfCancellationRequested()` at entry, and temporarily implement `CancelActiveRun()` as an empty method. Update call sites so the repository compiles before behavioral changes.

- [ ] **Step 3: Create the test project using the repository's console-contract pattern**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net8.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>disable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.ML.OnnxRuntime" Version="1.20.1" />
    <PackageReference Include="NAudio" Version="2.2.1" />
  </ItemGroup>
  <ItemGroup>
    <Compile Include="..\..\src\Core\ITtsEngine.cs" Link="Core\ITtsEngine.cs" />
    <Compile Include="..\..\src\Audio\IAudioPlayer.cs" Link="Audio\IAudioPlayer.cs" />
  </ItemGroup>
</Project>
```

Start `Program.cs` with reusable `Equal`, `True`, and `WaitUntil` helpers. Each later task appends its contracts and adds the linked production files it exercises.

- [ ] **Step 4: Run the empty contract executable and both existing builds**

Run:

```powershell
dotnet run --project plugin\test\Sitrep.TtsWorkflowTests -c Release
dotnet build plugin\test\TtsTest\TtsTest.csproj -c Release
dotnet build plugin\Sitrep.csproj -c Release
```

Expected: all three commands exit 0; the contract executable prints `All SITREP TTS workflow contracts passed.`

- [ ] **Step 5: Commit the test seams**

```powershell
git add plugin/src/Core/ITtsEngine.cs plugin/src/Audio/IAudioPlayer.cs plugin/src/Tts/TtsEngine.cs plugin/src/Audio/AudioPlayer.cs plugin/test/Sitrep.TtsWorkflowTests
git commit -m "test: add TTS workflow contract seams"
```

## Task 2: Honor `RunTts`, snapshot settings, and survive per-message failures

**Files:**

- Create: `plugin/src/Core/SpeechJob.cs`
- Modify: `plugin/src/Core/MessageQueue.cs`
- Modify: `plugin/src/Config/AppConfig.cs`
- Modify: `plugin/src/Config/PlayerDspConfig.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj`

- [ ] **Step 1: Write failing queue contracts**

Add fakes that count synthesis/playback calls and can throw once. Add contracts proving:

```csharp
queue.Enqueue(new ChatMessage { Message = "overlay only", RunTts = false });
WaitUntil(() => received == 1, "non-TTS message reaches overlay event");
Equal(0, tts.CallCount, "RunTts false skips synthesis");

tts.ExceptionToThrow = new InvalidOperationException("synthetic failure");
queue.Enqueue(new ChatMessage { Message = "fails", RunTts = true });
queue.Enqueue(new ChatMessage { Message = "continues", RunTts = true });
WaitUntil(() => tts.SuccessfulTexts.Contains("continues"), "worker survives one failed job");
Equal(1, errors.Count, "failed job reports one error");
```

Run `dotnet run --project plugin\test\Sitrep.TtsWorkflowTests -c Release`.

Expected: FAIL because `RunTts` is ignored and an exception terminates the worker.

- [ ] **Step 2: Add an immutable speech job**

```csharp
// plugin/src/Core/SpeechJob.cs
namespace Sitrep.Core
{
    internal sealed class SpeechJob
    {
        public ChatMessage Message { get; }
        public string Player { get; }
        public string Voice { get; }
        public bool IsBlacklisted { get; }
        public float Speed { get; }
        public float Volume { get; }
        public bool RadioEffect { get; }
        public float SignalQuality { get; }
        public float DspDepth { get; }
        public Sitrep.Config.PlayerDspConfig PlayerDsp { get; }

        public SpeechJob(ChatMessage message, string player, string voice, bool isBlacklisted,
            float speed, float volume, bool radioEffect, float signalQuality, float dspDepth,
            Sitrep.Config.PlayerDspConfig playerDsp)
        {
            Message = message;
            Player = player;
            Voice = voice;
            IsBlacklisted = isBlacklisted;
            Speed = speed;
            Volume = volume;
            RadioEffect = radioEffect;
            SignalQuality = signalQuality;
            DspDepth = dspDepth;
            PlayerDsp = playerDsp;
        }
    }
}
```

- [ ] **Step 3: Capture configuration on enqueue rather than reading mutable collections on the worker**

Add `PlayerDspConfig Copy()` returning a new instance with all four nullable offsets. Add `AppConfig.CreateSpeechJob(ChatMessage)` that derives `player`, blacklist state, resolved voice, copied DSP override, and scalar settings synchronously. `MessageQueue.Enqueue` must invoke this before placing the job on its internal `ConcurrentQueue<SpeechJob>`.

Use `msg.RadioEffectOverride ?? RadioEffect` and `msg.VoiceId ?? VoiceResolver.Resolve(...)` while capturing. This removes worker access to live `List` and `Dictionary` instances.

- [ ] **Step 4: Add the gate and exception boundary**

```csharp
if (!job.Message.RunTts || job.IsBlacklisted)
    continue;

try
{
    var samples = tts.Synthesize(job.Message.Message, job.Voice, job.Speed, _cts.Token);
    if (job.RadioEffect)
        _audio?.PlayWithRadio(samples, 24000, job.Volume, 200, job.SignalQuality,
            job.Player, job.PlayerDsp, job.DspDepth, _cts.Token);
    else
        _audio?.PlaySamples(samples, 24000, job.Volume, _cts.Token);
    OnSpeaking?.Invoke(job.Message.Message);
}
catch (OperationCanceledException) when (_cts.IsCancellationRequested)
{
    return;
}
catch (Exception ex)
{
    OnError?.Invoke($"TTS failed for {job.Player}: {ex.Message}");
}
```

Invoke every event through a small `RaiseSafely(Action)` helper so subscriber exceptions cannot kill the worker.

- [ ] **Step 5: Run contracts and builds**

Run the three commands from Task 1.

Expected: all exit 0; `RunTts=false` produces no synthesis, and the second job runs after the first throws.

- [ ] **Step 6: Commit queue correctness**

```powershell
git add plugin/src/Core plugin/src/Config plugin/test/Sitrep.TtsWorkflowTests
git commit -m "fix: honor TTS flags and isolate queue failures"
```

## Task 3: Correct Kokoro voice embeddings and long-message batching

**Files:**

- Create: `plugin/src/Tts/VoiceEmbedding.cs`
- Create: `plugin/src/Tts/TokenBatcher.cs`
- Modify: `plugin/src/Tts/TtsEngine.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj`

- [ ] **Step 1: Write failing embedding and batching contracts**

```csharp
var values = Enumerable.Range(0, 4 * 256).Select(i => (float)i).ToArray();
var embedding = new VoiceEmbedding(values, new[] { 4, 1, 256 });
Equal(0f, embedding.GetStyle(0)[0], "row zero");
Equal(256f, embedding.GetStyle(1)[0], "row follows token count");
Equal(768f, embedding.GetStyle(99)[0], "row clamps to final embedding");

var batches = TokenBatcher.Split(Enumerable.Range(0, 700).ToArray(), 510);
Equal(2, batches.Count, "long input is batched");
Equal(510, batches[0].Length, "first batch model limit");
Equal(190, batches[1].Length, "remaining tokens preserved");
```

Run the workflow contracts.

Expected: FAIL because both new types are absent.

- [ ] **Step 2: Preserve NPY shape and select the token-count row**

Implement `VoiceEmbedding` so the last dimension must equal 256, the row count is `values.Length / 256`, and `GetStyle(tokenCount)` copies exactly one row at `Clamp(tokenCount, 0, RowCount - 1) * 256`. Throw `InvalidDataException` for malformed shapes or short reads.

Replace `Dictionary<string, float[]>` with `Dictionary<string, VoiceEmbedding>`. Change the NPY reader to return both `Values` and every parsed shape dimension, and reject non-`<f4`/little-endian float32 headers.

- [ ] **Step 3: Split rather than truncate tokens**

Implement `TokenBatcher.Split(int[] tokens, int maxLength)` as stable, lossless slices. In `Synthesize`, infer every batch with `embedding.GetStyle(batch.Length)` and concatenate output arrays. Keep the two pad tokens per batch and never resize the caller's token array.

- [ ] **Step 4: Pass a cancellable `RunOptions` to ONNX**

```csharp
using var runOptions = new RunOptions();
using var registration = cancellationToken.Register(() => runOptions.Terminate = true);
using var results = _session.Run(inputs, _session.OutputMetadata.Keys, runOptions);
```

Track the active `RunOptions` under `_lock`; `CancelActiveRun()` sets its `Terminate` property. Clear the active reference in `finally` before disposing the options.

- [ ] **Step 5: Run workflow contracts, the real harness compile, and the plugin build**

Run the three commands from Task 1.

Expected: all exit 0. If local model assets are installed, additionally run:

```powershell
dotnet run --project plugin\test\TtsTest -c Release -- --text "Alpha one checking corrected voice style selection." --voice af_heart
```

Expected: non-empty WAV output and no ONNX shape error.

- [ ] **Step 6: Commit Kokoro correctness**

```powershell
git add plugin/src/Tts plugin/test/Sitrep.TtsWorkflowTests plugin/test/TtsTest
git commit -m "fix: select Kokoro styles by token count"
```

## Task 4: Make NAudio playback lossless with bounded backpressure

**Files:**

- Create: `plugin/src/Audio/BufferedAudioWriter.cs`
- Modify: `plugin/src/Audio/AudioPlayer.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj`

- [ ] **Step 1: Write a failing small-buffer contract**

Create a `BufferedWaveProvider` with `BufferLength = 8`, start `BufferedAudioWriter.WriteAll` on 20 known bytes, repeatedly drain two bytes with `Read`, and assert the reconstructed output equals all 20 input bytes in order. Add a second contract that cancels while the buffer is full and expects `OperationCanceledException` within 250 ms.

Run the workflow contracts.

Expected: FAIL because the writer does not exist.

- [ ] **Step 2: Implement complete writes with cancellation**

```csharp
internal static void WriteAll(BufferedWaveProvider provider, byte[] bytes,
    CancellationToken cancellationToken, Func<bool> isDisposed)
{
    int offset = 0;
    int blockAlign = provider.WaveFormat.BlockAlign;
    while (offset < bytes.Length)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (isDisposed()) throw new ObjectDisposedException(nameof(AudioPlayer));

        int available = provider.BufferLength - provider.BufferedBytes;
        int count = Math.Min(bytes.Length - offset, available - (available % blockAlign));
        if (count <= 0)
        {
            cancellationToken.WaitHandle.WaitOne(10);
            continue;
        }

        provider.AddSamples(bytes, offset, count);
        offset += count;
    }
}
```

- [ ] **Step 3: Disable silent overflow and route all playback through the writer**

Set `DiscardOnBufferOverflow = false`. Keep the ten-second buffer as a latency bound, not a message-length limit. After float conversion, call `BufferedAudioWriter.WriteAll`. Validate `sampleRate == _waveFormat.SampleRate` and throw a descriptive `ArgumentOutOfRangeException` otherwise.

- [ ] **Step 4: Make disposal idempotent**

Use `Interlocked.Exchange(ref _disposed, 1)`, stop and dispose WaveOut once, and make the writer's `isDisposed` callback observe the flag. This lets cancellation unblock a writer waiting for buffer space.

- [ ] **Step 5: Run contracts and builds**

Run the three commands from Task 1.

Expected: all 20 bytes are preserved, cancellation returns promptly, and both builds exit 0.

- [ ] **Step 6: Commit audio backpressure**

```powershell
git add plugin/src/Audio plugin/test/Sitrep.TtsWorkflowTests
git commit -m "fix: preserve queued audio with backpressure"
```

## Task 5: Make espeak discovery and process execution reload-safe

**Files:**

- Create: `plugin/src/Tts/EspeakPhonemizer.cs`
- Modify: `plugin/src/Tts/TtsEngine.cs`
- Modify: `plugin/SitrepPlugin.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj`

- [ ] **Step 1: Write path-resolution contracts**

Test candidates for both layouts:

- Release: `<assembly-dir>/espeak/espeak-ng.exe`.
- ScriptEngine Debug: `<BepInEx.Paths.PluginPath>/espeak/espeak-ng.exe` when assembly location is empty.
- Explicit `%APPDATA%/sitrep/espeak` fallback.
- `PATH` fallback last.

Use temporary directories with zero-byte marker executables; assert the first existing absolute candidate wins.

- [ ] **Step 2: Move process ownership into `EspeakPhonemizer`**

Give it `Phonemize(string text, CancellationToken cancellationToken)` and a five-second timeout. Start asynchronous stdout reading immediately, write UTF-8 directly to `StandardInput.BaseStream`, then poll `WaitForExit(50)` until exit, cancellation, or deadline. On cancellation/timeout, call `Kill()` inside `try/catch`, wait once for process cleanup, and throw `OperationCanceledException` or `TimeoutException`. Read `ExitCode` only after successful exit.

Do not redirect stderr unless it is drained concurrently. Include non-zero exit code and stderr text in the thrown exception when stderr is redirected.

- [ ] **Step 3: Pass a stable espeak root from BepInEx**

In `SitrepPlugin`, compute the explicit root before creating `TtsEngine`:

```csharp
var assemblyLocation = typeof(SitrepPlugin).Assembly.Location;
var assemblyDirectory = string.IsNullOrEmpty(assemblyLocation)
    ? null
    : Path.GetDirectoryName(assemblyLocation);
var espeakRoot = assemblyDirectory != null
    ? Path.Combine(assemblyDirectory, "espeak")
    : Path.Combine(Paths.PluginPath, "espeak");
```

Pass `espeakRoot` into `TtsEngine`; retain the app-data and `PATH` candidates as fallbacks.

- [ ] **Step 4: Remove blocking `ReadToEnd`/late timeout logic from `TtsEngine`**

Delegate phonemization entirely to `EspeakPhonemizer`. Preserve the one-time warning, but report the actual searched paths and exception through the queue/UI error path rather than only `Console.Error`.

- [ ] **Step 5: Run contracts and verify both package layouts**

Run the three standard commands. Inspect the Release ZIP:

```powershell
tar -tf plugin\bin\Release\sitrep-1.0.0.zip | Select-String 'espeak/espeak-ng.exe'
```

Expected: one matching entry. After a Debug build, verify `$env:NuclearOptionRoot\BepInEx\plugins\espeak\espeak-ng.exe` exists when `NuclearOptionRoot` is configured.

- [ ] **Step 6: Commit reload-safe phonemization**

```powershell
git add plugin/src/Tts plugin/SitrepPlugin.cs plugin/test/Sitrep.TtsWorkflowTests
git commit -m "fix: bound espeak execution during hot reload"
```

## Task 6: Enforce cooperative shutdown and native-resource ordering

**Files:**

- Modify: `plugin/src/Core/MessageQueue.cs`
- Modify: `plugin/src/Tts/TtsEngine.cs`
- Modify: `plugin/src/Audio/AudioPlayer.cs`
- Modify: `plugin/SitrepPlugin.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`

- [ ] **Step 1: Write a failing shutdown contract**

Use a fake engine whose `Synthesize` blocks until its token is cancelled. Start one job, wait until synthesis enters, call `queue.Dispose()`, and assert:

```csharp
True(queue.WorkerStopped, "worker exited before Dispose returned");
Equal(1, tts.CancelActiveRunCalls, "active native run was cancelled");
True(elapsed < TimeSpan.FromSeconds(2), "shutdown is bounded");
```

Expected: FAIL with the current one-second join and no active-run cancellation.

- [ ] **Step 2: Implement strict queue shutdown ordering**

In `MessageQueue.Dispose`: atomically guard duplicate disposal, cancel `_cts`, call `_tts?.CancelActiveRun()`, set `_signal`, and join the worker. Use a five-second diagnostic timeout; if it expires, raise/log a shutdown error and do **not** dispose synchronization objects still reachable by the worker. Expose internal `WorkerStopped` for the linked contract project via a public read-only property if `InternalsVisibleTo` is not configured.

- [ ] **Step 3: Dispose dependencies only after the worker stops**

Order `SitrepPlugin.OnDestroy` as:

1. Stop accepting Harmony callbacks by unpatching.
2. Cancel model download/load lifetime token.
3. Dispose the message queue and confirm its worker exited.
4. Dispose audio.
5. Dispose TTS/ONNX.
6. Destroy UI and dispose lifetime synchronization objects.

Set `Instance = null` after unpatching so stale callbacks cannot enqueue into a shutting-down instance.

- [ ] **Step 4: Run the shutdown contracts repeatedly**

```powershell
1..25 | ForEach-Object { dotnet run --project plugin\test\Sitrep.TtsWorkflowTests -c Release --no-build }
```

Expected: 25 successful runs, no hangs, no `ObjectDisposedException`, and each run finishes within two seconds when only fakes are active.

- [ ] **Step 5: Build and commit**

Run both builds from Task 1, then:

```powershell
git add plugin/src/Core plugin/src/Tts plugin/src/Audio plugin/SitrepPlugin.cs plugin/test/Sitrep.TtsWorkflowTests
git commit -m "fix: stop TTS worker before native disposal"
```

## Task 7: Install model assets atomically with integrity checks and cancellation

**Files:**

- Create: `plugin/src/Download/ModelResource.cs`
- Modify: `plugin/src/Download/ModelDownloader.cs`
- Modify: `plugin/SitrepPlugin.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj`

- [ ] **Step 1: Define exact versioned resource metadata**

```csharp
public static readonly ModelResource KokoroModel = new ModelResource(
    "kokoro-v1.0.onnx",
    ModelUrl,
    325532387L,
    "7d5df8ecf7d4b1878015a32686053fd0eebe2bc377234608764cc0ef3636a6c5");

public static readonly ModelResource KokoroVoices = new ModelResource(
    "voices-v1.0.bin",
    VoicesUrl,
    26124436L,
    "d19762d46cf0e6648cb28a7711df1637aad15818185d13f4ff840d57f2f6dfed");
```

Before committing these constants, download each official GitHub release asset once and verify `Get-FileHash -Algorithm SHA256` and `Length` match. Abort implementation if the official asset differs; update metadata only from the official asset, never from a mirror.

- [ ] **Step 2: Write failing validation and interrupted-download contracts**

Create small fixture resources with known SHA-256 values. Assert valid bytes pass, same-length corrupt bytes fail, and cancellation leaves the previous valid destination unchanged with no `.download` file remaining.

- [ ] **Step 3: Download to a unique same-directory temporary path**

Use `<destination>.<guid>.download`, `FileMode.CreateNew`, and a shared `HttpClient`. Pass `CancellationToken` to `GetAsync`, `ReadAsync`, and `WriteAsync`. Flush and close the temporary file, then validate exact size and SHA-256 before installation.

- [ ] **Step 4: Atomically replace only after validation**

If a destination exists, use `File.Replace(temp, destination, null)` on Windows; if it does not, use `File.Move(temp, destination)`. Delete the temporary file in `finally`. Never truncate the active destination during download.

- [ ] **Step 5: Validate existing files before deciding TTS is installed**

Replace the startup `File.Exists` check with `ModelResource.ValidateFile` for both assets. Invalid assets should be logged, quarantined as `.invalid-<timestamp>` or deleted, then redownloaded. A failed download must leave `_ttsError` actionable and permit a retry on the next launch.

- [ ] **Step 6: Run contracts and builds**

Run the three standard commands.

Expected: corrupt fixtures are rejected, cancellation preserves the previous file, and builds exit 0.

- [ ] **Step 7: Commit verified installation**

```powershell
git add plugin/src/Download plugin/SitrepPlugin.cs plugin/test/Sitrep.TtsWorkflowTests
git commit -m "fix: verify and atomically install TTS assets"
```

## Task 8: Move TTS initialization off Unity's main thread

**Files:**

- Modify: `plugin/SitrepPlugin.cs`
- Modify: `plugin/src/Tts/TtsEngine.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`

- [ ] **Step 1: Add a load-state contract around a pure coordinator**

Extract a small `TtsLoadResult` or pure completion method that represents `Ready(engine)`, `Cancelled`, or `Error(message)`. Test that only `Ready` replaces the queue engine, cancellation produces no UI error during destruction, and a failed partially constructed engine is disposed.

- [ ] **Step 2: Start model loading on a background task**

Replace synchronous `LoadTts()` with a coroutine that starts `Task.Run(() => CreateAndLoadTts(_lifetimeCts.Token))`, yields while incomplete, and applies the result on Unity's main thread. All `_settings.RefreshEngineStatus()`, BepInEx UI state, and queue engine replacement must occur after the coroutine resumes on Unity.

- [ ] **Step 3: Dispose partially loaded sessions on every failure path**

```csharp
TtsEngine engine = null;
try
{
    cancellationToken.ThrowIfCancellationRequested();
    engine = new TtsEngine(modelPath, voicesPath, espeakRoot);
    engine.Load();
    cancellationToken.ThrowIfCancellationRequested();
    return TtsLoadResult.Ready(engine);
}
catch
{
    engine?.Dispose();
    throw;
}
```

- [ ] **Step 4: Make download and load share `_lifetimeCts`**

Pass the token through downloads, hashing, background model initialization, and the queue. `OnDestroy` cancels it before waiting for any worker. Ignore cancellation as an expected reload outcome; report other exceptions in `_ttsError`.

- [ ] **Step 5: Verify startup responsiveness and failure cleanup**

Run contracts and builds. In-game, launch with valid assets and confirm frames/UI continue rendering while the status reads `TTS LOADING`. Temporarily rename the voices archive, launch, and confirm download/load failure produces `TTS ERROR` without leaving Nuclear Option hung; restore the file afterward.

- [ ] **Step 6: Commit background initialization**

```powershell
git add plugin/SitrepPlugin.cs plugin/src/Tts plugin/test/Sitrep.TtsWorkflowTests
git commit -m "perf: initialize Kokoro off the Unity thread"
```

## Task 9: Apply all per-player radio overrides deterministically

**Files:**

- Modify: `plugin/src/Audio/RadioChannel.cs`
- Modify: `plugin/src/Config/PlayerDspConfig.cs`
- Modify: `plugin/test/Sitrep.TtsWorkflowTests/Program.cs`

- [ ] **Step 1: Write failing DSP contracts**

Feed a fixed sine buffer into two channels with the same player and identical overrides; outputs must match exactly. Then change only `NoiseFloorOffset`, only `HumOffset`, and only `DriveOffset`; each change must produce a different output. Also assert two different player names produce different output when overrides are null.

Expected: FAIL because the current noise/hum locals are unused, `DriveOffset` is unused, and several calculations hash an empty string.

- [ ] **Step 2: Store and apply every resolved offset**

Add readonly `_filterOffset`, `_noiseOffset`, `_humOffset`, and `_driveOffset` fields. Resolve them once from explicit overrides or the player hash. Use `_noiseOffset` in `NoiseLevel`, `_humOffset` in `HumLevel`, `_driveOffset` in saturation/compressor drive, and the player-derived seed for flutter. Remove `Djb2Hash("")` calls and the unused `_playerDsp` field.

Clamp explicit offsets to `0..1` while capturing them so malformed config cannot destabilize filters or gain.

- [ ] **Step 3: Run DSP and workflow verification**

Run workflow contracts and:

```powershell
dotnet run --project plugin\test\TtsTest -c Release -- --radio --voice bm_george --quality 0.2 --depth 1.0 --player "Alpha1"
```

Expected: non-empty radio WAV, deterministic output for repeated identical arguments, and all contracts pass.

- [ ] **Step 4: Commit DSP override correctness**

```powershell
git add plugin/src/Audio/RadioChannel.cs plugin/src/Config/PlayerDspConfig.cs plugin/test/Sitrep.TtsWorkflowTests
git commit -m "fix: apply per-player radio DSP overrides"
```

## Task 10: Wire CI, documentation, and end-to-end reload verification

**Files:**

- Modify: `.github/workflows/release-build.yml`
- Modify: `docs/architecture.md`
- Modify: `AGENTS.md`

- [ ] **Step 1: Run workflow contracts in CI before the harness and plugin builds**

Add:

```yaml
- name: Run TTS workflow contracts
  run: dotnet run --project plugin/test/Sitrep.TtsWorkflowTests/Sitrep.TtsWorkflowTests.csproj -c Release
```

Keep the existing harness compile smoke check and Release ZIP verification.

- [ ] **Step 2: Update architecture documentation**

Document these exact invariants:

- `RunTts=false` messages still reach the overlay but never reach synthesis.
- Queue jobs contain immutable configuration snapshots.
- A failed job reports an error and does not terminate the worker.
- Kokoro style row equals the unpadded token count for each batch.
- NAudio uses a bounded buffer with producer backpressure; PCM is not discarded.
- espeak and ONNX runs observe the plugin lifetime token.
- Shutdown stops the worker before audio/session disposal.
- Model files are accepted only after exact size and SHA-256 validation.

- [ ] **Step 3: Update developer commands**

Add the workflow-contract command to `AGENTS.md` and state that F6 verification must include one message actively synthesizing and one message queued. Keep the existing DSP harness commands.

- [ ] **Step 4: Run the full automated verification set**

```powershell
dotnet run --project plugin\test\Sitrep.TtsWorkflowTests -c Release
dotnet run --project plugin\test\Sitrep.UiContractTests -c Release
dotnet build plugin\test\TtsTest\TtsTest.csproj -c Release
dotnet build plugin\Sitrep.csproj -c Release
```

Expected: all commands exit 0 with no warnings. The Release build creates `plugin/bin/Release/sitrep-1.0.0.zip` containing `Sitrep.dll`, managed dependencies, `onnxruntime.dll`, and `espeak/espeak-ng.exe`.

- [ ] **Step 5: Perform the in-game acceptance matrix**

1. Send a message with `RunTts=false`; it appears once in the overlay and is silent.
2. Send one TTS message longer than ten seconds; its ending is audible.
3. Queue three long messages; all play completely and in order.
4. Trigger a bad voice ID or synthetic phonemizer failure; the next valid message still speaks.
5. Press F6 while espeak is running; reload completes without a lingering process or disposed-object exception.
6. Press F6 while ONNX is running; cancellation completes and the reloaded plugin can speak.
7. Interrupt a model download; the prior valid asset remains usable or the next launch resumes a clean redownload.
8. Confirm the settings panel remains responsive during model initialization.
9. Confirm two players with different DSP overrides sound different and repeated messages from one player remain deterministic.

- [ ] **Step 6: Commit CI and documentation**

```powershell
git add .github/workflows/release-build.yml docs/architecture.md AGENTS.md
git commit -m "docs: define TTS reliability verification"
```

## Final completion criteria

- Every review finding has a regression contract or explicit in-game acceptance step.
- No Unity object is touched from a background task.
- No worker accesses mutable configuration collections.
- No message with `RunTts=false` is synthesized.
- One failed message cannot stop later speech.
- Audio is never silently discarded because the NAudio buffer is full.
- Style embeddings match Kokoro's token-count semantics.
- espeak and ONNX work can be cancelled during F6 reload.
- Native resources are disposed only after their users stop.
- Partial or corrupt model assets are never treated as installed.
- The full automated verification set and in-game acceptance matrix pass.

