using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;
using Sitrep.Audio;
using Sitrep.Config;
using Sitrep.Core;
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

Console.WriteLine("All SITREP TTS workflow contracts passed.");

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
    public void PlayWithRadio(float[] samples, int sampleRate, float volume, long squelchMs, float signalQuality, string playerName, PlayerDspConfig playerDsp, float dspDepth, CancellationToken cancellationToken) { }
    public void Dispose() { }
}
