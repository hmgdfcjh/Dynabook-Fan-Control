using System;

namespace DynabookFan
{
    internal static class LevelsTests
    {
        internal static void Run()
        {
            for (int fan = 0; fan < 2; ++fan)
            {
                int previous = 0;
                for (int p = 0; p <= 100; ++p)
                {
                    int demand = Levels.Demand(fan, Levels.Code(fan, p, Mode.Manual));
                    if (demand < previous || (demand == 0) != (p == 0) || demand > 81)
                        throw new Exception("Non-monotonic manual control");
                    previous = demand;
                    if (p <= 50 && Levels.Demand(fan, Levels.Code(fan, p, Mode.Silent)) > 40)
                        throw new Exception("Excessive quiet request");
                }
                if (previous != 81 || Levels.Code(fan, 100, Mode.Silent) != 255)
                    throw new Exception("Peak request not reached");
            }
            if (Levels.Code(0, 50, Mode.Silent) != 32 || Levels.Code(1, 50, Mode.Silent) != 0
                || Levels.Demand(1, Levels.Code(1, 1, Mode.Manual)) != 42)
                throw new Exception("Incorrect low-end mapping");
        }
    }
}
