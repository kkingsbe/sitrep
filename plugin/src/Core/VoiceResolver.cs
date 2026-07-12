using System.Collections.Generic;
using Sitrep.Config;
using Sitrep.Tts;

namespace Sitrep.Core
{
    public static class VoiceResolver
    {
        public static string Resolve(AppConfig config, string player)
        {
            if (config.PlayerVoiceOverrides.TryGetValue(player, out var voice))
                return voice;
            if (config.AutoAssignVoices)
                return PickVoiceForPlayer(player, config.SelectedVoice);
            return config.SelectedVoice;
        }

        public static PlayerDspConfig ResolveDsp(AppConfig config, string player)
        {
            config.PlayerDspOverrides.TryGetValue(player, out var dsp);
            return dsp;
        }

        private static string PickVoiceForPlayer(string playerName, string excludeVoice)
        {
            var filtered = VoiceMetadata.All.FindAll(v => v.Id != excludeVoice);
            if (filtered.Count == 0)
                return VoiceMetadata.All[0].Id;
            var hash = Djb2Hash(playerName);
            var idx = hash % (uint)filtered.Count;
            return filtered[(int)idx].Id;
        }

        private static uint Djb2Hash(string s)
        {
            uint hash = 5381;
            foreach (char c in s)
                hash = (hash << 5) + hash + (uint)c;
            return hash;
        }
    }
}
