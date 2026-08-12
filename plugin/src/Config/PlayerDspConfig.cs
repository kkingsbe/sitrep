namespace Sitrep.Config
{
    public class PlayerDspConfig
    {
        public float? FilterOffset { get; set; }
        public float? NoiseFloorOffset { get; set; }
        public float? HumOffset { get; set; }
        public float? DriveOffset { get; set; }

        public PlayerDspConfig Copy()
        {
            return new PlayerDspConfig
            {
                FilterOffset = FilterOffset,
                NoiseFloorOffset = NoiseFloorOffset,
                HumOffset = HumOffset,
                DriveOffset = DriveOffset
            };
        }
    }
}
