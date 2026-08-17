namespace Sitrep.Core
{
    internal sealed class SpeechJob
    {
        public ChatMessage Message { get; }
        public string Player { get; }
        public string Voice { get; }
        public bool IsBlacklisted { get; }
        public float Speed { get; }
        public float Volume { get; }
        public bool RadioEffect { get; }
        public float SignalQuality { get; }
        public float DspDepth { get; }
        public float SquelchVolume { get; }
        public Sitrep.Config.PlayerDspConfig PlayerDsp { get; }

        public SpeechJob(ChatMessage message, string player, string voice, bool isBlacklisted,
            float speed, float volume, bool radioEffect, float signalQuality, float dspDepth,
            float squelchVolume, Sitrep.Config.PlayerDspConfig playerDsp)
        {
            Message = message;
            Player = player;
            Voice = voice;
            IsBlacklisted = isBlacklisted;
            Speed = speed;
            Volume = volume;
            RadioEffect = radioEffect;
            SignalQuality = signalQuality;
            DspDepth = dspDepth;
            SquelchVolume = squelchVolume;
            PlayerDsp = playerDsp;
        }
    }
}
