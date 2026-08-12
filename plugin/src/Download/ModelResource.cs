using System;
using System.IO;
using System.Security.Cryptography;

namespace Sitrep.Download
{
    public sealed class ModelResource
    {
        public string FileName { get; }
        public string Url { get; }
        public long ExpectedBytes { get; }
        public string Sha256 { get; }

        public ModelResource(string fileName, string url, long expectedBytes, string sha256)
        {
            FileName = fileName;
            Url = url;
            ExpectedBytes = expectedBytes;
            Sha256 = sha256;
        }

        public static readonly ModelResource KokoroModel = new ModelResource(
            "kokoro-v1.0.onnx",
            ModelDownloader.ModelUrl,
            325532387L,
            "7d5df8ecf7d4b1878015a32686053fd0eebe2bc377234608764cc0ef3636a6c5");

        public static readonly ModelResource KokoroVoices = new ModelResource(
            "voices-v1.0.bin",
            ModelDownloader.VoicesUrl,
            28214398L,
            "bca610b8308e8d99f32e6fe4197e7ec01679264efed0cac9140fe9c29f1fbf7d");

        public static bool ValidateFile(string path, ModelResource resource)
        {
            if (string.IsNullOrEmpty(path) || resource == null) return false;
            try
            {
                if (!File.Exists(path)) return false;
                if (new FileInfo(path).Length != resource.ExpectedBytes) return false;

                using var stream = File.OpenRead(path);
                using var sha = SHA256.Create();
                var hash = sha.ComputeHash(stream);
                var hex = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                return string.Equals(hex, resource.Sha256, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
