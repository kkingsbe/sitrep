using System;
using System.Threading;
using Sitrep.Config;

namespace Sitrep.Audio
{
    public interface IAudioPlayer : IDisposable
    {
        void PlaySamples(float[] samples, int sampleRate, float volume, CancellationToken cancellationToken);
        void PlayWithRadio(float[] samples, int sampleRate, float volume, long squelchMs,
            float squelchVolume, float signalQuality, string playerName, PlayerDspConfig playerDsp, float dspDepth,
            CancellationToken cancellationToken);
    }
}
