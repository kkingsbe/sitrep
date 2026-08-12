using System;
using System.Collections.Generic;

namespace Sitrep.Tts
{
    public static class TokenBatcher
    {
        public static List<int[]> Split(int[] tokens, int maxLength)
        {
            var result = new List<int[]>();
            if (tokens == null || tokens.Length == 0 || maxLength <= 0)
                return result;

            var offset = 0;
            while (offset < tokens.Length)
            {
                var count = Math.Min(maxLength, tokens.Length - offset);
                var batch = new int[count];
                Array.Copy(tokens, offset, batch, 0, count);
                result.Add(batch);
                offset += count;
            }

            return result;
        }
    }
}
