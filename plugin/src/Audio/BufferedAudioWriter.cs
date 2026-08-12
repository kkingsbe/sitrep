using NAudio.Wave;
using System;
using System.Threading;

namespace Sitrep.Audio
{
    internal static class BufferedAudioWriter
    {
        internal static void WriteAll(BufferedWaveProvider provider, byte[] bytes,
            CancellationToken cancellationToken, Func<bool> isDisposed)
        {
            int offset = 0;
            int blockAlign = provider.WaveFormat.BlockAlign;
            while (offset < bytes.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (isDisposed()) throw new ObjectDisposedException("AudioPlayer");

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
    }
}
