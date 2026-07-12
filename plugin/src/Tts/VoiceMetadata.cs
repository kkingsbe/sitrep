using System.Collections.Generic;

namespace Sitrep.Tts
{
    public class VoiceInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Gender { get; set; }
    }

    public static class VoiceMetadata
    {
        public static List<VoiceInfo> All { get; } = new()
        {
            new() { Id = "af_heart",   Name = "Heart",   Gender = "F" },
            new() { Id = "af_alloy",   Name = "Alloy",   Gender = "F" },
            new() { Id = "af_aoede",   Name = "Aoede",   Gender = "F" },
            new() { Id = "af_bella",   Name = "Bella",   Gender = "F" },
            new() { Id = "af_jessica", Name = "Jessica", Gender = "F" },
            new() { Id = "af_kore",    Name = "Kore",    Gender = "F" },
            new() { Id = "af_nicole",  Name = "Nicole",  Gender = "F" },
            new() { Id = "af_nova",    Name = "Nova",    Gender = "F" },
            new() { Id = "af_river",   Name = "River",   Gender = "F" },
            new() { Id = "af_sarah",   Name = "Sarah",   Gender = "F" },
            new() { Id = "af_sky",     Name = "Sky",     Gender = "F" },
            new() { Id = "am_adam",    Name = "Adam",    Gender = "M" },
            new() { Id = "am_echo",    Name = "Echo",    Gender = "M" },
            new() { Id = "am_eric",    Name = "Eric",    Gender = "M" },
            new() { Id = "am_fenrir",  Name = "Fenrir",  Gender = "M" },
            new() { Id = "am_liam",    Name = "Liam",    Gender = "M" },
            new() { Id = "am_michael", Name = "Michael", Gender = "M" },
            new() { Id = "am_onyx",    Name = "Onyx",    Gender = "M" },
            new() { Id = "am_puck",    Name = "Puck",    Gender = "M" },
            new() { Id = "am_santa",   Name = "Santa",   Gender = "M" },
            new() { Id = "bf_emma",    Name = "Emma",    Gender = "F" },
            new() { Id = "bf_isabella",Name = "Isabella",Gender = "F" },
            new() { Id = "bf_alice",   Name = "Alice",   Gender = "F" },
            new() { Id = "bf_lily",    Name = "Lily",    Gender = "F" },
            new() { Id = "bm_george",  Name = "George",  Gender = "M" },
            new() { Id = "bm_lewis",   Name = "Lewis",   Gender = "M" },
            new() { Id = "bm_daniel",  Name = "Daniel",  Gender = "M" },
            new() { Id = "bm_fable",   Name = "Fable",   Gender = "M" },
        };
    }
}
