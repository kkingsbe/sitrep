using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace Sitrep.Tts
{
    internal sealed class EspeakPhonemizer
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
        private readonly string _espeakRoot;

        public EspeakPhonemizer(string espeakRoot)
        {
            _espeakRoot = espeakRoot;
        }

        internal static string FindEspeakBinary(string espeakRoot)
        {
            if (!string.IsNullOrEmpty(espeakRoot))
            {
                var exe = Path.Combine(espeakRoot, "espeak-ng.exe");
                if (File.Exists(exe)) return exe;
                var noExt = Path.Combine(espeakRoot, "espeak-ng");
                if (File.Exists(noExt)) return noExt;
            }

            var appData = Environment.GetEnvironmentVariable("APPDATA");
            if (!string.IsNullOrEmpty(appData))
            {
                var appDataCandidate = Path.Combine(appData, "sitrep", "espeak", "espeak-ng.exe");
                if (File.Exists(appDataCandidate)) return appDataCandidate;
            }

            var path = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(path))
            {
                foreach (var dir in path.Split(Path.PathSeparator))
                {
                    var trimmed = dir.Trim();
                    if (trimmed.Length == 0) continue;
                    var exe = Path.Combine(trimmed, "espeak-ng.exe");
                    if (File.Exists(exe)) return exe;
                    var noExt = Path.Combine(trimmed, "espeak-ng");
                    if (File.Exists(noExt)) return noExt;
                }
            }

            return null;
        }

        public string Phonemize(string text, CancellationToken cancellationToken)
        {
            var espeakPath = FindEspeakBinary(_espeakRoot);
            if (espeakPath == null)
                throw new FileNotFoundException("espeak-ng not found");

            var espeakDir = Path.GetDirectoryName(espeakPath);
            string dataRoot = null;
            if (Directory.Exists(Path.Combine(espeakDir, "espeak-ng-data")))
                dataRoot = espeakDir;
            else if (!string.IsNullOrEmpty(_espeakRoot) && Directory.Exists(_espeakRoot))
                dataRoot = _espeakRoot;

            var pathArg = "";
            if (dataRoot != null)
                pathArg = " --path=\"" + dataRoot + "\"";

            var psi = new ProcessStartInfo
            {
                FileName = espeakPath,
                Arguments = "--ipa=3 -b 1 -q -v en-us --stdin" + pathArg,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                CreateNoWindow = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8
            };

            if (dataRoot != null)
                psi.EnvironmentVariables["ESPEAK_DATA_PATH"] = dataRoot;

            using var process = new Process { StartInfo = psi };
            try
            {
                process.Start();
            }
            catch (Exception ex)
            {
                throw new FileNotFoundException("espeak-ng failed to start", espeakPath, ex);
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();

            try
            {
                var inputBytes = Encoding.UTF8.GetBytes(text);
                process.StandardInput.BaseStream.Write(inputBytes, 0, inputBytes.Length);
                process.StandardInput.BaseStream.Flush();
                process.StandardInput.Close();
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }

            var deadline = DateTime.UtcNow + Timeout;
            while (true)
            {
                if (process.WaitForExit(50)) break;
                if (cancellationToken.IsCancellationRequested)
                {
                    KillQuietly(process);
                    try { outputTask.Wait(500); } catch { }
                    throw new OperationCanceledException(cancellationToken);
                }
                if (DateTime.UtcNow >= deadline)
                {
                    KillQuietly(process);
                    try { outputTask.Wait(500); } catch { }
                    throw new TimeoutException("espeak-ng timed out after 5 seconds");
                }
            }

            var output = outputTask.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"espeak-ng exited with code {process.ExitCode}");
            return output.Replace("\r\n", "\n").Trim();
        }

        private static void KillQuietly(Process process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch { }
        }
    }
}
