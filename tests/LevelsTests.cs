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
                    int demand = Levels.Demand(fan, Levels.Code(fan, p, Mode.Enhanced));
                    if (demand < previous || (demand == 0) != (p < (fan == 0 ? 50 : 52)) || demand > 81)
                        throw new Exception("Incorrect enhanced mapping");
                    previous = demand;
                    if (p < 100 && Levels.Code(fan, p, Mode.Silent) != 0)
                        throw new Exception("Excessive quiet request");
                    if (Levels.Code(fan, p, Mode.Original) != 0)
                        throw new Exception("Original must always release both requests");
                }
                if (previous != 81 || Levels.Code(fan, 100, Mode.Silent) != 255
                    || Levels.Code(fan, 100, Mode.Boost) != 255 || Levels.Code(fan, 100, Mode.Enhanced) != 255)
                    throw new Exception("Peak request not reached");
            }
            if (Levels.Demand(0, Levels.Code(0, 50, Mode.Enhanced)) != 40 ||
                Levels.Code(1, 50, Mode.Enhanced) != 0 ||
                Levels.Demand(1, Levels.Code(1, 52, Mode.Enhanced)) != 42)
                throw new Exception("Incorrect low-end mapping");
        }
    }
}
