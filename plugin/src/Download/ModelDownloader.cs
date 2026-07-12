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
