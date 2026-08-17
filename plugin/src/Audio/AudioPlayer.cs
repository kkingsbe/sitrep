using NAudio.Wave;
using Sitrep.Config;
using System;
using System.Threading;

namespace Sitrep.Audio
{
    public class AudioPlayer : IAudioPlayer
    {
        private IWavePlayer _output;
        private BufferedWaveProvider _bufferedProvider;
        private WaveFormat _waveFormat;
        private int _disposed;

        public AudioPlayer()
        {
            _waveFormat = new WaveFormat(24000, 16, 1);
            _bufferedProvider = new BufferedWaveProvider(_waveFormat);
            _bufferedProvider.BufferDuration = TimeSpan.FromSeconds(10);
            _bufferedProvider.DiscardOnBufferOverflow = false;

            _output = new WaveOutEvent();
            _output.Init(_bufferedProvider);
            _output.Play();
        }

        public int QueueDepth => (_bufferedProvider?.BufferedBytes ?? 0) / (_waveFormat.Channels * 2);

        public void PlaySamples(float[] samples, int sampleRate, float volume, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sampleRate != _waveFormat.SampleRate)
                throw new ArgumentOutOfRangeException(nameof(sampleRate), sampleRate, $"Playback sample rate {sampleRate} does not match audio device rate {_waveFormat.SampleRate}");

            var scaled = ApplyVolume(samples, volume);
            var bytes = ConvertTo16BitPcm(scaled);
            BufferedAudioWriter.WriteAll(_bufferedProvider, bytes, cancellationToken, () => _disposed == 1);
        }

        public void PlayWithRadio(float[] ttsSamples, int sampleRate, float volume,
            long squelchMs, float squelchVolume, float signalQuality, string playerName,
            PlayerDspConfig playerDsp, float dspDepth, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var channel = new RadioChannel(sampleRate, signalQuality, playerName, playerDsp);
            var processed = channel.ProcessBuffer(ttsSamples);

            var depth = Clamp(dspDepth, 0f, 1f);
            var mixed = new float[ttsSamples.Length];
            for (int i = 0; i < ttsSamples.Length; i++)
                mixed[i] = ttsSamples[i] * (1f - depth) + processed[i] * depth;

            var squelchPre = channel.GenerateSquelch(squelchMs, true, squelchVolume);
            var squelchPost = channel.GenerateSquelch(squelchMs, true, squelchVolume);
            var final = new float[squelchPre.Length + mixed.Length + squelchPost.Length];
            squelchPre.CopyTo(final, 0);
            mixed.CopyTo(final, squelchPre.Length);
            squelchPost.CopyTo(final, squelchPre.Length + mixed.Length);

            PlaySamples(final, sampleRate, volume, cancellationToken);
        }

        private static float[] ApplyVolume(float[] samples, float volume)
        {
            var result = new float[samples.Length];
            for (int i = 0; i < samples.Length; i++)
                result[i] = samples[i] * volume;
            return result;
        }

        private static byte[] ConvertTo16BitPcm(float[] samples)
        {
            var bytes = new byte[samples.Length * 2];
            for (int i = 0; i < samples.Length; i++)
            {
                var clamped = Clamp(samples[i], -1f, 1f);
                var shortVal = (short)(clamped * 32767f);
                bytes[i * 2] = (byte)(shortVal & 0xFF);
                bytes[i * 2 + 1] = (byte)((shortVal >> 8) & 0xFF);
            }
            return bytes;
        }

        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _output?.Stop();
            _output?.Dispose();
        }
    }
}
