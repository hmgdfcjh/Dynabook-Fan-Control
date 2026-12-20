using System;

namespace DynabookFan
{
    // Calibrated HCI requests. Demand is a firmware field, not a tachometer reading.
    internal static class Levels
    {
        private static readonly int[] Codes = { 0, 32, 48, 64, 96, 128, 144, 160, 176, 255 };
        private static readonly int[][] Tables =
        {
            new[] { 0, 40, 45, 50, 55, 60, 65, 70, 75, 81 },
            new[] { 0, 42, 47, 53, 59, 64, 70, 75, 81, 81 }
        };

        internal static int Code(int fan, int percent, Mode mode)
        {
            if (fan < 0 || fan > 1 || percent < 0 || percent > 100)
                throw new ArgumentOutOfRangeException();
            if (percent == 0 || mode == Mode.Original) return 0;
            if (percent == 100) return 255;
            int[] table = Tables[fan];
            int target = percent * 81;
            if (mode == Mode.Silent)
            {
                // Do not round up across the 50% limit. Channel 1 starts at 42/81.
                for (int i = table.Length - 1; i > 0; --i)
                    if (table[i] * 100 <= Math.Min(target, 4050)) return Codes[i];
                return 0;
            }
            if (mode == Mode.Enhanced && target < 100 * table[1]) return 0;
            int best = 1;
            for (int i = 2; i < table.Length; ++i)
                if (Math.Abs(table[i] * 100 - target) < Math.Abs(table[best] * 100 - target)) best = i;
            return Codes[best];
        }

        internal static int Demand(int fan, int code)
        {
            int index = Array.IndexOf(Codes, code);
            if (index < 0 || fan < 0 || fan > 1) throw new ArgumentOutOfRangeException();
            return Tables[fan][index];
        }
    }
}
