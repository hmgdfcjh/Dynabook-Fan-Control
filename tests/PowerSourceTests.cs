using System;
using System.ComponentModel;

namespace DynabookFan
{
    internal static class PowerSourceTests
    {
        internal static void Run()
        {
            Func<byte> unavailable = delegate { throw new Win32Exception(31); };
            if (PowerCopy.EffectiveLimit(0, 0, 1600, unavailable) != 1600 ||
                PowerCopy.EffectiveLimit(950, 950, 1600, unavailable) != 950 ||
                PowerCopy.EffectiveLimit(0, 1200, 1000, unavailable) != 1000)
                throw new Exception("Equal effective limits must be independent of the power source.");

            if (PowerCopy.EffectiveLimit(0, 950, 1600, () => 1) != 1600 ||
                PowerCopy.EffectiveLimit(0, 950, 1600, () => 0) != 950 ||
                PowerCopy.EffectiveLimit(1100, 0, 1600, () => 1) != 1100)
                throw new Exception("Wrong AC or battery CPU limit.");

            try
            {
                PowerCopy.EffectiveLimit(0, 950, 1600, () => 255);
                throw new Exception("Unknown power source was treated as known.");
            }
            catch (InvalidOperationException) { }
            try
            {
                PowerCopy.EffectiveLimit(0, 950, 1600, unavailable);
                throw new Exception("Failed source query was ignored with unequal limits.");
            }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode != 31) throw;
            }
        }
    }
}
