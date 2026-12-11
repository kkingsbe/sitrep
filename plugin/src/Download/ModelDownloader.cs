using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Sitrep.Download
{
    public static class ModelDownloader
    {
        public const string ModelUrl =
            "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/kokoro-v1.0.onnx";
        public const string VoicesUrl =
            "https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0/voices-v1.0.bin";

        private static readonly HttpClient SharedClient = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };

        public static async Task DownloadResourceAsync(ModelResource resource, string destPath,
            CancellationToken cancellationToken, Action<long, long> onProgress = null)
        {
            await DownloadResourceAsync(resource, destPath, SharedClient, cancellationToken, onProgress);
        }

        internal static async Task DownloadResourceAsync(ModelResource resource, string destPath,
            HttpClient client, CancellationToken cancellationToken, Action<long, long> onProgress = null)
        {
            var dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var tempPath = destPath + "." + Guid.NewGuid().ToString("N") + ".download";
            try
            {
                using var response = await client.GetAsync(resource.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? -1;
                using var stream = await response.Content.ReadAsStreamAsync();
                using (var fileStream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {

                var buffer = new byte[81920];
                long read = 0;
                int bytesRead;
                while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, bytesRead, cancellationToken);
                    read += bytesRead;
                    onProgress?.Invoke(read, total);
                }
                await fileStream.FlushAsync();
                } // Release the exclusive writer before validation and atomic installation.

                if (!ModelResource.ValidateFile(tempPath, resource))
                    throw new InvalidDataException($"Downloaded {resource.FileName} failed integrity validation");

                InstallFile(tempPath, destPath);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            }
        }

        internal static void InstallFile(string tempPath, string destPath)
        {
            if (File.Exists(destPath))
            {
                if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                {
                    File.Replace(tempPath, destPath, null);
                }
                else
                {
                    File.Delete(destPath);
                    File.Move(tempPath, destPath);
                }
            }
            else
            {
                File.Move(tempPath, destPath);
            }
        }

        public static long FileSize(string path)
        {
            try { return new FileInfo(path).Length; }
            catch { return 0; }
        }
    }
}
