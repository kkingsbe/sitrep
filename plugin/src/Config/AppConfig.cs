using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Sitrep.Core;

namespace Sitrep.Config
{
    public class AppConfig
    {
        public string SelectedVoice { get; set; } = "af_heart";
        public float Speed { get; set; } = 1.0f;
        public float Volume { get; set; } = 3.0f;
        public string ModelPath { get; set; }
        public string VoicesPath { get; set; }
        public List<string> FavoriteVoices { get; set; } = new();
        public bool RadioEffect { get; set; } = true;
        public float UiScale { get; set; } = 1.0f;
        public List<string> BlacklistedPlayers { get; set; } = new();
        public Dictionary<string, string> PlayerVoiceOverrides { get; set; } = new();
        public float SignalQuality { get; set; } = 0.7f;
        public Dictionary<string, PlayerDspConfig> PlayerDspOverrides { get; set; } = new();
        public float DspDepth { get; set; } = 1.0f;
        public float SquelchVolume { get; set; } = 1.0f;
        public bool AutoAssignVoices { get; set; } = false;
        public bool ChatOverlayEnabled { get; set; } = false;

        private static string DataDir()
        {
            var appData = Environment.GetEnvironmentVariable("APPDATA")
                ?? ".";
            var dir = Path.Combine(appData, "sitrep");
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string ConfigPath() => Path.Combine(DataDir(), "config.json");

        public AppConfig()
        {
            var dir = DataDir();
            ModelPath = Path.Combine(dir, "kokoro-v1.0.onnx");
            VoicesPath = Path.Combine(dir, "voices-v1.0.bin");
        }

        internal SpeechJob CreateSpeechJob(ChatMessage msg)
        {
            var player = string.IsNullOrEmpty(msg.Player) ? "System" : msg.Player;
            var isBlacklisted = BlacklistedPlayers.Contains(player);
            var voice = !string.IsNullOrEmpty(msg.VoiceId) ? msg.VoiceId : VoiceResolver.Resolve(this, player);
            var dspCopy = VoiceResolver.ResolveDsp(this, player)?.Copy();
            var radio = msg.RadioEffectOverride ?? RadioEffect;
            return new SpeechJob(msg, player, voice, isBlacklisted, Speed, Volume, radio, SignalQuality, DspDepth, SquelchVolume, dspCopy);
        }

        public static AppConfig Load()
        {
            var path = ConfigPath();
            if (!File.Exists(path)) return new AppConfig();
            try
            {
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<AppConfig>(json) ?? new AppConfig();
            }
            catch
            {
                return new AppConfig();
            }
        }

        public void Save()
        {
            try
            {
                var path = ConfigPath();
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch (Exception ex)
            {
                SitrepPlugin.Logger?.LogError($"Failed to save config: {ex.Message}");
            }
        }
    }
}
