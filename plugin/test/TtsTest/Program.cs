using System;
using System.IO;
using System.Linq;
using NAudio.Wave;
using Sitrep.Audio;
using Sitrep.Config;
using Sitrep.Tts;

string appData = Environment.GetEnvironmentVariable("APPDATA");
string dataDir = Path.Combine(appData, "sitrep");
string modelPath = Path.Combine(dataDir, "kokoro-v1.0.onnx");
string voicesPath = Path.Combine(dataDir, "voices-v1.0.bin");

var cmdArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
bool radio = cmdArgs.Any(a => a == "--radio" || a == "-r");
bool doPlay = cmdArgs.Any(a => a == "--play" || a == "-p");
string voice = "af_heart";
string text = "Hello commander. This is a test of the SITREP voice system.";
float signalQuality = 0.7f;
float dspDepth = 1.0f;
string playerName = "TestPilot";
long squelchMs = 200;
float squelchVolume = 1.0f;

for (int i = 0; i < cmdArgs.Length; i++)
{
    if ((cmdArgs[i] == "--voice" || cmdArgs[i] == "-v") && i + 1 < cmdArgs.Length) voice = cmdArgs[++i];
    if ((cmdArgs[i] == "--text" || cmdArgs[i] == "-t") && i + 1 < cmdArgs.Length) text = cmdArgs[++i];
    if ((cmdArgs[i] == "--quality" || cmdArgs[i] == "-q") && i + 1 < cmdArgs.Length) float.TryParse(cmdArgs[++i], out signalQuality);
    if ((cmdArgs[i] == "--depth" || cmdArgs[i] == "-d") && i + 1 < cmdArgs.Length) float.TryParse(cmdArgs[++i], out dspDepth);
    if ((cmdArgs[i] == "--player") && i + 1 < cmdArgs.Length) playerName = cmdArgs[++i];
    if ((cmdArgs[i] == "--squelch" || cmdArgs[i] == "-s") && i + 1 < cmdArgs.Length) long.TryParse(cmdArgs[++i], out squelchMs);
    if ((cmdArgs[i] == "--squelch-vol") && i + 1 < cmdArgs.Length) float.TryParse(cmdArgs[++i], out squelchVolume);
}

Console.WriteLine($"Model: {modelPath} ({(File.Exists(modelPath) ? new FileInfo(modelPath).Length / 1024 / 1024 + " MB" : "NOT FOUND")})");
Console.WriteLine($"Voices: {voicesPath} ({(File.Exists(voicesPath) ? new FileInfo(voicesPath).Length / 1024 / 1024 + " MB" : "NOT FOUND")})");
Console.WriteLine($"Voice: {voice} | Radio DSP: {(radio ? "ON" : "OFF")}");
if (radio)
{
    Console.WriteLine($"  Signal Quality: {signalQuality:F2}");
    Console.WriteLine($"  DSP Depth: {dspDepth:F2}");
    Console.WriteLine($"  Player: {playerName}");
    Console.WriteLine($"  Squelch: {squelchMs}ms (vol {squelchVolume:F2})");
}

if (!File.Exists(modelPath) || !File.Exists(voicesPath))
{
    Console.Error.WriteLine("Model files not found.");
    return 1;
}

Console.Write("Loading TTS engine... ");
var tts = new TtsEngine(modelPath, voicesPath, Path.Combine(dataDir, "espeak"));
try { tts.Load(); Console.WriteLine("OK"); }
catch (Exception ex) { Console.Error.WriteLine($"FAILED: {ex.Message}"); return 1; }

Console.Write($"Synthesizing: \"{text}\"... ");
float[] samples;
try { samples = tts.Synthesize(text, voice, 1.0f, System.Threading.CancellationToken.None); }
catch (Exception ex) { Console.Error.WriteLine($"FAILED: {ex.Message}"); return 1; }
Console.WriteLine($"OK ({samples.Length} samples, ~{samples.Length / 24000.0:F1}s)");

if (samples.Length == 0) { Console.Error.WriteLine("No audio output."); return 1; }

float[] output;

if (radio)
{
    Console.Write("Applying radio DSP... ");
    var channel = new RadioChannel(24000, Math.Clamp(signalQuality, 0f, 1f), playerName, new PlayerDspConfig());
    var processed = channel.ProcessBuffer(samples);

    var depth = Math.Clamp(dspDepth, 0f, 1f);
    output = new float[samples.Length];
    for (int i = 0; i < samples.Length; i++)
        output[i] = samples[i] * (1f - depth) + processed[i] * depth;

    var pre = channel.GenerateSquelch(squelchMs, true, squelchVolume);
    var post = channel.GenerateSquelch(squelchMs, false, squelchVolume);
    var combined = new float[pre.Length + output.Length + post.Length];
    pre.CopyTo(combined, 0);
    output.CopyTo(combined, pre.Length);
    post.CopyTo(combined, pre.Length + output.Length);
    output = combined;
    Console.WriteLine("OK");
}
else
{
    output = samples;
}

string outPath = Path.Combine(dataDir, $"test-output{(radio ? "-radio" : "")}.wav");
Console.Write("Writing WAV... ");
WriteWavFile(outPath, output, 24000);
Console.WriteLine($"OK -> {outPath}");

if (doPlay)
{
    Console.Write("Playing audio... ");
    var wo = new WaveOutEvent();
    var ms = new MemoryStream();
    WriteWavStream(ms, output, 24000);
    ms.Position = 0;
    wo.Init(new WaveFileReader(ms));
    wo.Play();
    while (wo.PlaybackState == PlaybackState.Playing) { System.Threading.Thread.Sleep(100); }
    wo.Dispose();
    ms.Dispose();
    Console.WriteLine("Done.");
}

tts.Dispose();
Console.WriteLine("All done.");
return 0;

static void WriteWavStream(Stream s, float[] samples, int sampleRate)
{
    int channels = 1, bits = 16;
    int dataSize = samples.Length * channels * bits / 8;
    using var bw = new BinaryWriter(s, System.Text.Encoding.UTF8, true);
    bw.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
    bw.Write(36 + dataSize);
    bw.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
    bw.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
    bw.Write(16);
    bw.Write((short)1);
    bw.Write((short)channels);
    bw.Write(sampleRate);
    bw.Write(sampleRate * channels * bits / 8);
    bw.Write((short)(channels * bits / 8));
    bw.Write((short)bits);
    bw.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
    bw.Write(dataSize);
    foreach (var s2 in samples)
    {
        var c = Math.Max(-1f, Math.Min(1f, s2));
        bw.Write((short)(c * 32767f));
    }
}

static void WriteWavFile(string path, float[] samples, int sampleRate)
{
    using var fs = new FileStream(path, FileMode.Create);
    WriteWavStream(fs, samples, sampleRate);
}
