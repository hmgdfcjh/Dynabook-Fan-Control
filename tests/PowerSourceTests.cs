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

            int reads = 0;
            int result = PowerCopy.EffectiveLimit(0, 950, 1600, delegate
            {
                if (++reads == 1) return 255;
                if (reads == 2) throw new Win32Exception(31);
                return 0;
            });
            if (reads != 3 || result != 950) throw new Exception("Missed battery transition.");
            reads = 0;
            result = PowerCopy.EffectiveLimit(0, 950, 1600, delegate
            {
                if (++reads == 1) return 255;
                return 1;
            });
            if (reads != 2 || result != 1600) throw new Exception("Missed AC transition.");

            reads = 0;
            try
            {
                PowerCopy.EffectiveLimit(0, 950, 1600, delegate { ++reads; return 255; });
                throw new Exception("Unknown power source was treated as known.");
            }
            catch (InvalidOperationException) { }
            if (reads != 3) throw new Exception("Wrong power source retry limit.");
            CheckSourceFailure(31, 3);
            CheckSourceFailure(5, 1);

            reads = 0;
            uint size = Hardware.Transfer(true, delegate
            {
                if (++reads == 1) throw new Win32Exception(32);
                return 24u;
            });
            if (size != 24 || reads != 2) throw new Exception("DVALZ read did not recover.");
            CheckTransferFailure(true, 170, 2);
            CheckTransferFailure(true, 5, 1);
            CheckTransferFailure(false, 32, 1);
            reads = 0;
            if (Hardware.Transfer(true, delegate { ++reads; return 0u; }) != 0 || reads != 1)
                throw new Exception("A malformed reply was retried.");
        }

        private static void CheckSourceFailure(int code, int expected)
        {
            int reads = 0;
            try
            {
                PowerCopy.EffectiveLimit(0, 950, 1600, delegate { ++reads; throw new Win32Exception(code); });
                throw new Exception("Failed source query was ignored.");
            }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode != code || reads != expected) throw;
            }
        }

        private static void CheckTransferFailure(bool readOnly, int code, int expected)
        {
            int calls = 0;
            try
            {
                Hardware.Transfer(readOnly, delegate { ++calls; throw new Win32Exception(code); });
                throw new Exception("DVALZ transport failure was ignored.");
            }
            catch (Win32Exception error)
            {
                if (error.NativeErrorCode != code || calls != expected) throw;
            }
        }
    }
}
