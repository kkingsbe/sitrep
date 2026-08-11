using Sitrep.Ui;

static void Equal<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{name}: expected {expected}, got {actual}");
}

Equal(RadioPreset.Clean, UiPresentationPolicy.GetRadioPreset(false, 0.4f, 0.8f), "disabled is clean");
Equal(RadioPreset.Clean, UiPresentationPolicy.GetRadioPreset(true, 1.00f, 0.00f), "zero depth is clean");
Equal(RadioPreset.FieldRadio, UiPresentationPolicy.GetRadioPreset(true, 0.70f, 1.00f), "field preset");
Equal(RadioPreset.Damaged, UiPresentationPolicy.GetRadioPreset(true, 0.35f, 1.00f), "damaged preset");
Equal(RadioPreset.DeepStatic, UiPresentationPolicy.GetRadioPreset(true, 0.15f, 1.00f), "deep static preset");
Equal(RadioPreset.Custom, UiPresentationPolicy.GetRadioPreset(true, 0.62f, 1.00f), "quality edit is custom");
Equal(RadioPreset.Custom, UiPresentationPolicy.GetRadioPreset(true, 0.70f, 0.65f), "depth edit is custom");
Equal(false, UiPresentationPolicy.RadioOverride(PreviewMode.Clean), "clean preview");
Equal(true, UiPresentationPolicy.RadioOverride(PreviewMode.Radio), "radio preview");
Equal(true, UiPresentationPolicy.RadioEnabledForDepth(0.01f), "positive depth enables radio");
Equal(false, UiPresentationPolicy.RadioEnabledForDepth(0.00f), "zero depth disables radio");
Equal("PREVIEW", UiPresentationPolicy.PreviewLabel, "single preview action");
Equal("TTS READY", UiPresentationPolicy.StatusLabel(TtsUiState.Ready), "ready label");
Equal("TTS LOADING", UiPresentationPolicy.StatusLabel(TtsUiState.Loading), "loading label");
Equal("TTS ERROR", UiPresentationPolicy.StatusLabel(TtsUiState.Error), "error label");

foreach (var mode in new[] { PreviewMode.Clean, PreviewMode.Radio })
{
    bool footerOverride = UiPresentationPolicy.RadioOverride(mode);
    bool rowOverride = UiPresentationPolicy.RadioOverride(mode);
    Equal(footerOverride, rowOverride, $"row/footer preview parity for {mode}");
}

Console.WriteLine("All SITREP UI presentation contracts passed.");
