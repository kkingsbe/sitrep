namespace Sitrep.Ui
{
    internal enum PreviewMode
    {
        Clean,
        Radio
    }

    internal enum RadioPreset
    {
        Clean,
        FieldRadio,
        Damaged,
        DeepStatic,
        Custom
    }

    public enum TtsUiState
    {
        Loading,
        Ready,
        Error
    }

    public readonly struct TtsStatusSnapshot
    {
        public TtsStatusSnapshot(TtsUiState state, string detail)
        {
            State = state;
            Detail = detail ?? string.Empty;
        }

        public TtsUiState State { get; }
        public string Detail { get; }
    }

    internal static class UiPresentationPolicy
    {
        public const string PreviewLabel = "PREVIEW";
        private const float Epsilon = 0.005f;

        public static bool RadioOverride(PreviewMode mode)
        {
            return mode == PreviewMode.Radio;
        }

        public static bool RadioEnabledForDepth(float depth)
        {
            return depth > Epsilon;
        }

        public static RadioPreset GetRadioPreset(bool enabled, float quality, float depth)
        {
            if (!enabled || depth <= Epsilon) return RadioPreset.Clean;
            if (Near(quality, 0.70f) && Near(depth, 1.00f)) return RadioPreset.FieldRadio;
            if (Near(quality, 0.35f) && Near(depth, 1.00f)) return RadioPreset.Damaged;
            if (Near(quality, 0.15f) && Near(depth, 1.00f)) return RadioPreset.DeepStatic;
            return RadioPreset.Custom;
        }

        public static string StatusLabel(TtsUiState state)
        {
            switch (state)
            {
                case TtsUiState.Ready: return "TTS READY";
                case TtsUiState.Error: return "TTS ERROR";
                default: return "TTS LOADING";
            }
        }

        private static bool Near(float left, float right)
        {
            return System.Math.Abs(left - right) < Epsilon;
        }
    }
}
