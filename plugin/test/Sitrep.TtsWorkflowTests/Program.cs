using System.Diagnostics;
using System.Collections.Generic;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using NAudio.Wave;
using Sitrep.Audio;
using Sitrep.Config;
using Sitrep.Core;
using Sitrep.Download;
using Sitrep.Tts;

static void Equal<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{name}: expected {expected}, got {actual}");
}

static void True(bool condition, string name)
{
    if (!condition) throw new Exception($"{name}: condition was false");
}

static void WaitUntil(Func<bool> condition, string name, int timeoutMs = 2000)
{
    var sw = Stopwatch.StartNew();
    while (!condition())
    {
        if (sw.ElapsedMilliseconds > timeoutMs)
            throw new Exception($"{name}: timed out after {timeoutMs}ms");
        Thread.Sleep(5);
    }
}

var received = 0;
var errors = new List<string>();
var tts = new FakeTts();
var audio = new FakeAudio();
using var queue = new MessageQueue(tts, audio, new AppConfig());
queue.OnMessageReceived += _ => received++;
queue.OnError += e => errors.Add(e);
queue.Start();

queue.Enqueue(new ChatMessage { Message = "overlay only", RunTts = false });
WaitUntil(() => received == 1, "non-TTS message reaches overlay event");
Equal(0, tts.CallCount, "RunTts false skips synthesis");

tts.ExceptionToThrow = new InvalidOperationException("synthetic failure");
queue.Enqueue(new ChatMessage { Message = "fails", RunTts = true });
queue.Enqueue(new ChatMessage { Message = "continues", RunTts = true });
WaitUntil(() => tts.SuccessfulTexts.Contains("continues"), "worker survives one failed job");
Equal(1, errors.Count, "failed job reports one error");

var values = Enumerable.Range(0, 4 * 256).Select(i => (float)i).ToArray();
var embedding = new VoiceEmbedding(values, new[] { 4, 1, 256 });
Equal(0f, embedding.GetStyle(0)[0], "row zero");
Equal(256f, embedding.GetStyle(1)[0], "row follows token count");
Equal(768f, embedding.GetStyle(99)[0], "row clamps to final embedding");

var batches = TokenBatcher.Split(Enumerable.Range(0, 700).ToArray(), 510);
Equal(2, batches.Count, "long input is batched");
Equal(510, batches[0].Length, "first batch model limit");
Equal(190, batches[1].Length, "remaining tokens preserved");

var fmt = new WaveFormat(24000, 16, 1);
var provider = new BufferedWaveProvider(fmt) { BufferLength = 8 };
var input = Enumerable.Range(0, 20).Select(i => (byte)i).ToArray();
var output = new byte[20];
var produced = 0;
var writerDone = false;
var writerThread = new Thread(() =>
{
    try { BufferedAudioWriter.WriteAll(provider, input, CancellationToken.None, () => false); writerDone = true; }
    catch { }
});
writerThread.Start();
var drainSw = Stopwatch.StartNew();
while (produced < input.Length && drainSw.ElapsedMilliseconds < 2000)
{
    if (provider.BufferedBytes > 0)
        produced += provider.Read(output, produced, Math.Min(2, input.Length - produced));
    else
        Thread.Sleep(1);
}
True(writerThread.Join(2000), "writer thread finished");
True(writerDone, "writer completed without exception");
Equal(input.Length, produced, "all bytes drained");
Equal(true, input.SequenceEqual(output), "lossless byte order");

var provider2 = new BufferedWaveProvider(new WaveFormat(24000, 16, 1)) { BufferLength = 8 };
var cts = new CancellationTokenSource();
Exception writerError = null;
var cancelThread = new Thread(() =>
{
    try { BufferedAudioWriter.WriteAll(provider2, new byte[64], cts.Token, () => false); }
    catch (Exception ex) { writerError = ex; }
});
cancelThread.Start();
Thread.Sleep(100);
var cancelSw = Stopwatch.StartNew();
cts.Cancel();
while (writerError == null && cancelSw.ElapsedMilliseconds < 250) Thread.Sleep(1);
True(writerError is OperationCanceledException, "cancel unblocks full-buffer writer");
True(cancelSw.ElapsedMilliseconds < 250, "cancellation is prompt");
cancelThread.Join(2000);

var espeakTemp = Path.Combine(Path.GetTempPath(), "sitrep-espeak-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(espeakTemp, "release", "espeak"));
var releaseEspeak = Path.Combine(espeakTemp, "release", "espeak");
File.WriteAllBytes(Path.Combine(releaseEspeak, "espeak-ng.exe"), Array.Empty<byte>());
Equal(Path.Combine(releaseEspeak, "espeak-ng.exe"), EspeakPhonemizer.FindEspeakBinary(releaseEspeak), "release layout root wins");

var appDataEspeak = Path.Combine(espeakTemp, "appdata", "sitrep", "espeak");
Directory.CreateDirectory(appDataEspeak);
File.WriteAllBytes(Path.Combine(appDataEspeak, "espeak-ng.exe"), Array.Empty<byte>());
var savedAppData = Environment.GetEnvironmentVariable("APPDATA");
Environment.SetEnvironmentVariable("APPDATA", Path.Combine(espeakTemp, "appdata"));
try
{
    Equal(Path.Combine(releaseEspeak, "espeak-ng.exe"), EspeakPhonemizer.FindEspeakBinary(releaseEspeak), "explicit root precedes appdata fallback");
    Equal(Path.Combine(appDataEspeak, "espeak-ng.exe"), EspeakPhonemizer.FindEspeakBinary(Path.Combine(espeakTemp, "missing", "espeak")), "appdata fallback when root missing");

    var emptyAppData = Path.Combine(espeakTemp, "emptyappdata");
    Directory.CreateDirectory(Path.Combine(emptyAppData, "sitrep", "espeak"));
    Environment.SetEnvironmentVariable("APPDATA", emptyAppData);
    var pathDir = Path.Combine(espeakTemp, "pathbin");
    Directory.CreateDirectory(pathDir);
    File.WriteAllBytes(Path.Combine(pathDir, "espeak-ng.exe"), Array.Empty<byte>());
    var savedPath = Environment.GetEnvironmentVariable("PATH");
    Environment.SetEnvironmentVariable("PATH", pathDir + Path.PathSeparator + savedPath);
    try
    {
        Equal(Path.Combine(pathDir, "espeak-ng.exe"), EspeakPhonemizer.FindEspeakBinary(Path.Combine(espeakTemp, "missing2", "espeak")), "PATH fallback last");
    }
    finally { Environment.SetEnvironmentVariable("PATH", savedPath); }
}
finally
{
    Environment.SetEnvironmentVariable("APPDATA", savedAppData);
    try { Directory.Delete(espeakTemp, true); } catch { }
}

var blockingTts = new BlockingTts();
using var shutdownQueue = new MessageQueue(blockingTts, new FakeAudio(), new AppConfig());
shutdownQueue.Start();
shutdownQueue.Enqueue(new ChatMessage { Message = "blocked", RunTts = true });
True(blockingTts.SynthesisEntered.Wait(1000), "synthesis entered");
var shutdownSw = Stopwatch.StartNew();
shutdownQueue.Dispose();
shutdownSw.Stop();
True(shutdownQueue.WorkerStopped, "worker exited before Dispose returned");
Equal(1, blockingTts.CancelActiveRunCalls, "active native run was cancelled");
True(shutdownSw.Elapsed < TimeSpan.FromSeconds(2), "shutdown is bounded");

var fixtureBytes = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
string fixtureHash;
using (var sha = SHA256.Create())
    fixtureHash = BitConverter.ToString(sha.ComputeHash(fixtureBytes)).Replace("-", "").ToLowerInvariant();
var fixtureResource = new ModelResource("fixture.bin", "http://fixture.invalid", fixtureBytes.Length, fixtureHash);

var resourceTemp = Path.Combine(Path.GetTempPath(), "sitrep-res-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(resourceTemp);
var fixtureDest = Path.Combine(resourceTemp, "fixture.bin");
try
{
    File.WriteAllBytes(fixtureDest, fixtureBytes);
    True(ModelResource.ValidateFile(fixtureDest, fixtureResource), "valid bytes pass validation");

    var corrupt = (byte[])fixtureBytes.Clone();
    corrupt[0] = (byte)(corrupt[0] ^ 0xFF);
    File.WriteAllBytes(fixtureDest, corrupt);
    True(!ModelResource.ValidateFile(fixtureDest, fixtureResource), "same-length corrupt bytes fail validation");

    File.WriteAllBytes(fixtureDest, fixtureBytes);
    var downloadCts = new CancellationTokenSource();
    var handler = new FakeHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StreamContent(new CancellationStream(downloadCts.Token))
    });
    var httpClient = new HttpClient(handler);
    var downloadTask = ModelDownloader.DownloadResourceAsync(fixtureResource, fixtureDest, httpClient, downloadCts.Token);
    Thread.Sleep(200);
    downloadCts.Cancel();
    var cancelled = false;
    try { downloadTask.GetAwaiter().GetResult(); }
    catch (OperationCanceledException) { cancelled = true; }
    True(cancelled, "download observes cancellation");
    Equal(true, fixtureBytes.SequenceEqual(File.ReadAllBytes(fixtureDest)), "previous valid destination preserved");
    True(!Directory.GetFiles(resourceTemp, "*.download").Any(), "no .download file remains");
}
finally
{
    try { Directory.Delete(resourceTemp, true); } catch { }
}

var loadErrors = new List<string>();
var readyEngine = new TrackingTts();
using (var readyQueue = new MessageQueue(null, new FakeAudio(), new AppConfig()))
{
    readyQueue.Start();
    TtsLoadCoordinator.ApplyToQueue(readyQueue, TtsLoadResult.Ready(readyEngine), e => loadErrors.Add(e));
    Equal(readyEngine, readyQueue.Engine, "Ready replaces queue engine");
}

using (var cancelQueue = new MessageQueue(readyEngine, new FakeAudio(), new AppConfig()))
{
    cancelQueue.Start();
    TtsLoadCoordinator.ApplyToQueue(cancelQueue, TtsLoadResult.Cancelled(), e => loadErrors.Add(e));
    Equal(readyEngine, cancelQueue.Engine, "Cancelled leaves queue engine unchanged");
}
Equal(0, loadErrors.Count, "cancellation produces no UI error");

var okEngine = new TrackingTts();
var okResult = TtsLoadCoordinator.CreateAndLoad(() => okEngine, _ => { }, CancellationToken.None);
True(okResult.IsReady, "successful load returns Ready");
True(!okEngine.Disposed, "ready engine not disposed");

var failEngine = new TrackingTts();
var failResult = TtsLoadCoordinator.CreateAndLoad(
    () => failEngine,
    _ => throw new InvalidOperationException("synthetic load failure"),
    CancellationToken.None);
True(!failResult.IsReady && !failResult.IsCancelled && !string.IsNullOrEmpty(failResult.Error), "failed load returns Error");
True(failEngine.Disposed, "failed partially constructed engine is disposed");

var sine = Enumerable.Range(0, 24000 / 4).Select(i => (float)Math.Sin(2.0 * Math.PI * 200 * i / 24000.0)).ToArray();

var sharedCfg = new PlayerDspConfig { FilterOffset = 0.3f, NoiseFloorOffset = 0.2f, HumOffset = 0.4f, DriveOffset = 0.6f };
var detA = new RadioChannel(24000, 0.7f, "Alpha1", sharedCfg).ProcessBuffer(sine);
var detB = new RadioChannel(24000, 0.7f, "Alpha1", sharedCfg).ProcessBuffer(sine);
Equal(true, detA.SequenceEqual(detB), "identical player and overrides are deterministic");

var noiseCfg = new PlayerDspConfig { FilterOffset = 0.3f, NoiseFloorOffset = 0.9f, HumOffset = 0.4f, DriveOffset = 0.6f };
var noiseOut = new RadioChannel(24000, 0.7f, "Alpha1", noiseCfg).ProcessBuffer(sine);
True(!detA.SequenceEqual(noiseOut), "NoiseFloorOffset change alters output");

var humCfg = new PlayerDspConfig { FilterOffset = 0.3f, NoiseFloorOffset = 0.2f, HumOffset = 0.9f, DriveOffset = 0.6f };
var humOut = new RadioChannel(24000, 0.7f, "Alpha1", humCfg).ProcessBuffer(sine);
True(!detA.SequenceEqual(humOut), "HumOffset change alters output");

var driveCfg = new PlayerDspConfig { FilterOffset = 0.3f, NoiseFloorOffset = 0.2f, HumOffset = 0.4f, DriveOffset = 0.9f };
var driveOut = new RadioChannel(24000, 0.7f, "Alpha1", driveCfg).ProcessBuffer(sine);
True(!detA.SequenceEqual(driveOut), "DriveOffset change alters output");

var nullOutA = new RadioChannel(24000, 0.7f, "PlayerOne", null).ProcessBuffer(sine);
var nullOutB = new RadioChannel(24000, 0.7f, "PlayerTwo", null).ProcessBuffer(sine);
True(!nullOutA.SequenceEqual(nullOutB), "different players differ with null overrides");

Console.WriteLine("All SITREP TTS workflow contracts passed.");

sealed class TrackingTts : ITtsEngine
{
    public bool Disposed;
    public bool IsLoaded => true;
    public float[] Synthesize(string text, string voice, float speed, CancellationToken cancellationToken) => Array.Empty<float>();
    public void CancelActiveRun() { }
    public void Dispose() { Disposed = true; }
}

sealed class BlockingTts : ITtsEngine
{
    public readonly ManualResetEventSlim SynthesisEntered = new(false);
    public int CancelActiveRunCalls;
    public bool IsLoaded => true;
    public float[] Synthesize(string text, string voice, float speed, CancellationToken cancellationToken)
    {
        SynthesisEntered.Set();
        cancellationToken.WaitHandle.WaitOne();
        cancellationToken.ThrowIfCancellationRequested();
        return Array.Empty<float>();
    }
    public void CancelActiveRun() { Interlocked.Increment(ref CancelActiveRunCalls); }
    public void Dispose() { }
}

sealed class FakeTts : ITtsEngine
{
    public int CallCount;
    public readonly List<string> SuccessfulTexts = new();
    public Exception ExceptionToThrow;
    public bool IsLoaded => true;
    public float[] Synthesize(string text, string voice, float speed, CancellationToken cancellationToken)
    {
        CallCount++;
        if (ExceptionToThrow != null) { var ex = ExceptionToThrow; ExceptionToThrow = null; throw ex; }
        SuccessfulTexts.Add(text);
        return new[] { 0.1f, 0.2f };
    }
    public void CancelActiveRun() { }
    public void Dispose() { }
}

sealed class FakeAudio : IAudioPlayer
{
    public void PlaySamples(float[] samples, int sampleRate, float volume, CancellationToken cancellationToken) { }
    public void PlayWithRadio(float[] samples, int sampleRate, float volume, long squelchMs, float squelchVolume, float signalQuality, string playerName, PlayerDspConfig playerDsp, float dspDepth, CancellationToken cancellationToken) { }
    public void Dispose() { }
}

sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
    public FakeHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) { _responder = responder; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => Task.FromResult(_responder(request));
}

sealed class CancellationStream : Stream
{
    private readonly CancellationToken _ct;
    public CancellationStream(CancellationToken ct) { _ct = ct; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => 0; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => 0;
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, _ct);
        return 0;
    }
}
