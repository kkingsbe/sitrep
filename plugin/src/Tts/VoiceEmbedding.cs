using System;
using System.IO;

namespace Sitrep.Tts
{
    public sealed class VoiceEmbedding
    {
        private readonly float[] _values;
        private readonly int[] _shape;

        public VoiceEmbedding(float[] values, int[] shape)
        {
            if (shape == null || shape.Length == 0)
                throw new InvalidDataException("Voice embedding shape must be non-empty");
            if (shape[shape.Length - 1] != 256)
                throw new InvalidDataException("Voice embedding shape must end with 256");

            long total = 1;
            for (int i = 0; i < shape.Length; i++)
            {
                if (shape[i] <= 0)
                    throw new InvalidDataException("Voice embedding shape dimensions must be positive");
                total *= shape[i];
            }

            if (total != values.Length)
                throw new InvalidDataException("Voice embedding values length mismatch");
            if (values.Length % 256 != 0)
                throw new InvalidDataException("Voice embedding values length must be a multiple of 256");

            _values = values;
            _shape = shape;
        }

        public int RowCount => _values.Length / 256;

        public float[] GetStyle(int tokenCount)
        {
            var row = Clamp(tokenCount, 0, RowCount - 1);
            var result = new float[256];
            Array.Copy(_values, row * 256, result, 0, 256);
            return result;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
