using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Sitrep.Core;

namespace Sitrep.Tts
{
    public class TtsEngine : ITtsEngine
    {
        private readonly string _modelPath;
        private readonly string _voicesPath;
        private readonly string _espeakDir;
        private InferenceSession _session;
        private Dictionary<string, VoiceEmbedding> _voiceEmbeddings;
        private bool _loaded;
        private readonly object _lock = new();
        private RunOptions _activeRunOptions;
        private static readonly int EmbeddingDim = 256;
        private static bool _espeakWarningLogged;

        public TtsEngine(string modelPath, string voicesPath)
        {
            _modelPath = modelPath;
            _voicesPath = voicesPath;
            _espeakDir = Path.Combine(Path.GetDirectoryName(voicesPath) ?? ".", "espeak");
        }

        public bool IsLoaded => _loaded;

        public void Load()
        {
            if (!File.Exists(_modelPath))
                throw new FileNotFoundException("Model not found", _modelPath);
            if (!File.Exists(_voicesPath))
                throw new FileNotFoundException("Voices not found", _voicesPath);

            var options = new SessionOptions();
            options.EnableMemoryPattern = true;
            options.InterOpNumThreads = 4;
            options.IntraOpNumThreads = 4;

            _session = new InferenceSession(_modelPath, options);
            _voiceEmbeddings = LoadVoices(_voicesPath);
            _loaded = true;
        }

        public float[] Synthesize(string text, string voice, float speed, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_loaded) throw new InvalidOperationException("TTS not loaded");
            if (string.IsNullOrEmpty(text)) return Array.Empty<float>();

            lock (_lock)
            {
                var tokens = Tokenize(text);
                DebugLog($"Synthesize text=\"{text}\" voice={voice} tokens={tokens.Length} embCount={_voiceEmbeddings.Count} hasVoice={_voiceEmbeddings.ContainsKey(voice)}");
                if (tokens.Length == 0) return Array.Empty<float>();

                if (!_voiceEmbeddings.TryGetValue(voice, out var embedding))
                {
                    if (_voiceEmbeddings.Count > 0)
                        embedding = _voiceEmbeddings.First().Value;
                    else
                        return Array.Empty<float>();
                }

                var batches = TokenBatcher.Split(tokens, 510);
                var chunks = new List<float[]>(batches.Count);
                foreach (var batch in batches)
                {
                    var style = embedding.GetStyle(batch.Length);
                    var chunk = Infer(batch, style, speed, cancellationToken);
                    chunks.Add(chunk);
                }

                if (chunks.Count == 0) return Array.Empty<float>();
                var total = chunks.Sum(c => c.Length);
                var samples = new float[total];
                var offset = 0;
                foreach (var chunk in chunks)
                {
                    Array.Copy(chunk, 0, samples, offset, chunk.Length);
                    offset += chunk.Length;
                }
                DebugLog($"Synthesize -> samples={samples.Length}");
                return samples;
            }
        }

        public void CancelActiveRun()
        {
            lock (_lock)
            {
                if (_activeRunOptions != null)
                    _activeRunOptions.Terminate = true;
            }
        }

        private float[] Infer(int[] tokens, float[] style, float speed, CancellationToken cancellationToken)
        {
            var B = 1;
            var T = tokens.Length;
            var C = EmbeddingDim;

            var tokenTensor = new DenseTensor<long>(new[] { B, T + 2 });
            var styleTensor = new DenseTensor<float>(new[] { B, C });
            var speedTensor = new DenseTensor<float>(new[] { speed }, new[] { B });

            for (int i = 0; i < T; i++)
                tokenTensor[0, i + 1] = tokens[i] >= 0 ? tokens[i] : 4;

            for (int j = 0; j < C; j++)
                styleTensor[0, j] = style[j];

            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor("tokens", tokenTensor),
                NamedOnnxValue.CreateFromTensor("style", styleTensor),
                NamedOnnxValue.CreateFromTensor("speed", speedTensor),
            };

            using var runOptions = new RunOptions();
            using var registration = cancellationToken.Register(() => runOptions.Terminate = true);
            lock (_lock) { _activeRunOptions = runOptions; }
            try
            {
                using var results = _session.Run(inputs, _session.OutputMetadata.Keys.ToArray(), runOptions);
                var output = results[0].AsTensor<float>();
                var samples = new float[output.Length];
                for (int i = 0; i < output.Length; i++)
                    samples[i] = output[i];
                return samples;
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
            finally
            {
                lock (_lock) { _activeRunOptions = null; }
            }
        }

        private int[] Tokenize(string text)
        {
            var phonemes = Phonemize(text);
            var tokens = new List<int>();
            foreach (char c in phonemes)
            {
                if (Vocab.TryGetValue(c, out var id))
                    tokens.Add(id);
            }
            return tokens.ToArray();
        }

        private string Phonemize(string text)
        {
            text = PreprocessText(text);
            if (string.IsNullOrWhiteSpace(text)) return "";

            try
            {
                return PhonemizeWithEspeak(text);
            }
            catch (Exception ex)
            {
                DebugLog($"Phonemize FAILED: {ex}");
                if (!_espeakWarningLogged)
                {
                    _espeakWarningLogged = true;
                    Console.Error.WriteLine($"[SITREP] espeak-ng phonemization failed: {ex.Message}. " +
                        "TTS synthesis disabled until espeak-ng is installed at %APPDATA%/sitrep/espeak/.");
                }
                return "";
            }
        }

        private string PhonemizeWithEspeak(string text)
        {
            var espeakPath = FindEspeakBinary();
            if (espeakPath == null)
                throw new FileNotFoundException("espeak-ng not found");

            var espeakDir = Path.GetDirectoryName(espeakPath);
            var dataPath = Path.Combine(espeakDir, "espeak-ng-data");
            if (!Directory.Exists(dataPath))
                dataPath = _espeakDir;

            // espeak-ng locates its data via ESPEAK_DATA_PATH or --path. The env var
            // is not reliably propagated to child processes under Unity Mono (the game
            // runtime), which makes espeak-ng.exe crash with an access violation on
            // startup. --path is passed as a command-line argument instead, so it works
            // regardless of how the runtime handles the child environment. --path points
            // at the directory that contains espeak-ng-data.
            string dataRoot = null;
            if (Directory.Exists(Path.Combine(espeakDir, "espeak-ng-data")))
                dataRoot = espeakDir;
            else if (Directory.Exists(_espeakDir))
                dataRoot = _espeakDir;

            var pathArg = "";
            if (dataRoot != null)
                pathArg = " --path=\"" + dataRoot + "\"";

            var psi = new ProcessStartInfo
            {
                FileName = espeakPath,
                Arguments = "--ipa=3 -b 1 -q -v en-us --stdin" + pathArg,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8
            };

            if (Directory.Exists(dataPath))
                psi.EnvironmentVariables["ESPEAK_DATA_PATH"] = dataPath;

            using var process = new Process { StartInfo = psi };
            process.Start();
            var inputBytes = Encoding.UTF8.GetBytes(text);
            process.StandardInput.BaseStream.Write(inputBytes, 0, inputBytes.Length);
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);
            DebugLog($"espeak path={espeakPath} dataRoot={dataRoot} exit={process.ExitCode} outLen={output.Length}");

            return output.Replace("\r\n", "\n").Trim();
        }

        private static void DebugLog(string msg)
        {
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "sitrep");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "tts-debug.log"),
                    $"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
            }
            catch { }
        }

        private string FindEspeakBinary()
        {
            // Under BepInEx ScriptEngine hot-reload, the assembly is loaded from bytes
            // and Location is empty, which makes Path.GetDirectoryName throw. Guard it.
            string assemblyDir = null;
            try
            {
                var loc = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(loc))
                    assemblyDir = Path.GetDirectoryName(loc);
            }
            catch { }

            DebugLog($"FindEspeakBinary: espeakDir={_espeakDir} assemblyDir={assemblyDir}");
            var candidates = new[]
            {
                Path.Combine(_espeakDir, "espeak-ng.exe"),
                Path.Combine(_espeakDir, "espeak-ng"),
                assemblyDir != null ? Path.Combine(assemblyDir, "espeak", "espeak-ng.exe") : null,
                "espeak-ng.exe",
                "espeak-ng",
            };

            foreach (var candidate in candidates)
            {
                try
                {
                    if (candidate == null) continue;
                    if (Path.IsPathRooted(candidate))
                    {
                        if (File.Exists(candidate)) return candidate;
                    }
                    else
                    {
                        var found = (new[] { ".exe", "" })
                            .Select(ext => Path.Combine(Environment.CurrentDirectory, candidate + ext))
                            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "")
                                .Split(Path.PathSeparator)
                                .SelectMany(dir => new[] { ".exe", "" }
                                    .Select(ext => Path.Combine(dir.Trim(), candidate + ext))))
                            .FirstOrDefault(File.Exists);
                        if (found != null) return found;
                    }
                }
                catch { }
            }

            return null;
        }

        private static string PreprocessText(string text)
        {
            text = text.Replace("\r\n", "\n");
            text = Regex.Replace(text, @"\s+", " ");
            text = Regex.Replace(text, @"(\d)(\.)(\d+)", m => $"{m.Groups[1]} point {string.Join(" ", m.Groups[3].Value.ToCharArray())}");
            text = text.Replace("...", " …");
            text = text.Trim();
            return text;
        }

        private static Dictionary<string, VoiceEmbedding> LoadVoices(string voicesPath)
        {
            var result = new Dictionary<string, VoiceEmbedding>();

            using var archive = ZipFile.OpenRead(voicesPath);
            foreach (var entry in archive.Entries)
            {
                if (!entry.Name.EndsWith(".npy")) continue;

                var voiceName = Path.GetFileNameWithoutExtension(entry.Name);
                using var stream = entry.Open();
                var embedding = ReadNpyVoiceEmbedding(stream);
                result[voiceName] = embedding;
            }

            return result;
        }

        private static VoiceEmbedding ReadNpyVoiceEmbedding(Stream stream)
        {
            using var reader = new BinaryReader(stream);
            var magic = reader.ReadBytes(6);
            if (magic[0] != (byte)'\x93' || magic[1] != (byte)'N' || magic[2] != (byte)'U' ||
                magic[3] != (byte)'M' || magic[4] != (byte)'P' || magic[5] != (byte)'Y')
                throw new InvalidDataException("Not a valid .npy file");

            var majorVersion = reader.ReadByte();
            var minorVersion = reader.ReadByte();
            var headerLen = majorVersion == 1
                ? reader.ReadUInt16()
                : reader.ReadUInt32();

            var headerBytes = reader.ReadBytes((int)headerLen);
            if (headerBytes.Length != (int)headerLen)
                throw new InvalidDataException("Truncated .npy header");

            var header = Encoding.ASCII.GetString(headerBytes);
            if (!Regex.IsMatch(header, @"'descr':\s*'<f4'"))
                throw new InvalidDataException("Voice embedding must be little-endian float32 (<f4)");

            var shapeMatch = Regex.Match(header, @"'shape':\s*\(([^)]*)\)");
            if (!shapeMatch.Success)
                throw new InvalidDataException("Voice embedding header missing shape");

            var dims = shapeMatch.Groups[1].Value.Split(',')
                .Select(s => s.Trim())
                .Where(s => s.Length > 0)
                .Select(int.Parse)
                .ToArray();

            int totalElements = 1;
            foreach (var dim in dims)
                totalElements *= dim;

            var floatBytes = new byte[totalElements * 4];
            var read = 0;
            while (read < floatBytes.Length)
            {
                var n = reader.Read(floatBytes, read, floatBytes.Length - read);
                if (n <= 0)
                    throw new InvalidDataException("Truncated .npy float payload");
                read += n;
            }

            var values = new float[totalElements];
            Buffer.BlockCopy(floatBytes, 0, values, 0, floatBytes.Length);
            return new VoiceEmbedding(values, dims);
        }

        private static readonly Dictionary<char, int> Vocab = new()
        {
            ['\n'] = -1, ['$'] = 0, [';'] = 1, [':'] = 2, [','] = 3, ['.'] = 4, ['!'] = 5,
            ['?'] = 6, ['¡'] = 7, ['¿'] = 8, ['—'] = 9, ['…'] = 10, ['\"'] = 11, ['('] = 12,
            [')'] = 13, ['"'] = 11,
            ['\u0303'] = 17, ['ʣ'] = 18, ['ʥ'] = 19, ['ʦ'] = 20, ['ʨ'] = 21, ['ᵝ'] = 22,
            ['\uAB67'] = 23, ['A'] = 24, ['I'] = 25, ['O'] = 31, ['Q'] = 33, ['S'] = 35,
            ['T'] = 36, ['W'] = 39, ['Y'] = 41, ['ᵊ'] = 42, ['a'] = 43, ['b'] = 44, ['c'] = 45,
            ['d'] = 46, ['e'] = 47, ['f'] = 48, ['h'] = 50, ['i'] = 51, ['j'] = 52, ['k'] = 53,
            ['l'] = 54, ['m'] = 55, ['n'] = 56, ['o'] = 57, ['p'] = 58, ['q'] = 59, ['r'] = 60,
            ['s'] = 61, ['t'] = 62, ['u'] = 63, ['v'] = 64, ['w'] = 65, ['x'] = 66, ['y'] = 67,
            ['z'] = 68, ['ɑ'] = 69, ['ɐ'] = 70, ['ɒ'] = 71, ['æ'] = 72, ['β'] = 75, ['ɔ'] = 76,
            ['ɕ'] = 77, ['ç'] = 78, ['ɖ'] = 80, ['ð'] = 81, ['ʤ'] = 82, ['ə'] = 83, ['ɚ'] = 85,
            ['ɛ'] = 86, ['ɜ'] = 87, ['ɟ'] = 90, ['ɡ'] = 92, ['ɥ'] = 99, ['ɨ'] = 101, ['ɪ'] = 102,
            ['ʝ'] = 103, ['ɯ'] = 110, ['ɰ'] = 111, ['ŋ'] = 112, ['ɳ'] = 113, ['ɲ'] = 114,
            ['ɴ'] = 115, ['ø'] = 116, ['ɸ'] = 118, ['θ'] = 119, ['œ'] = 120, ['ɹ'] = 123,
            ['ɾ'] = 125, ['ɻ'] = 126, ['ʁ'] = 128, ['ɽ'] = 129, ['ʂ'] = 130, ['ʃ'] = 131,
            ['ʈ'] = 132, ['ʧ'] = 133, ['ʊ'] = 135, ['ʋ'] = 136, ['ʌ'] = 138, ['ɣ'] = 139,
            ['ɤ'] = 140, ['χ'] = 142, ['ʎ'] = 143, ['ʒ'] = 147, ['ʔ'] = 148, ['ˈ'] = 156,
            ['ˌ'] = 157, ['ː'] = 158, ['ʰ'] = 162, ['ʲ'] = 164, ['↓'] = 169, ['→'] = 171,
            ['↗'] = 172, ['↘'] = 173, ['ᵻ'] = 177
        };

        public void Dispose()
        {
            _session?.Dispose();
            _session = null;
            _loaded = false;
        }
    }
}
