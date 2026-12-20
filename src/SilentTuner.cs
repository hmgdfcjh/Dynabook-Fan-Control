using System;

namespace DynabookFan
{
    // RAPL reports package power over the previous interval. The output is a
    // CPU frequency ceiling in MHz, not a guaranteed package power limit.
    internal sealed class SilentTuner
    {
        private const int InitialMHz = 1600, MinimumMHz = 800, MaximumMHz = 1700;
        private int limit, cut;
        private double last, overSince, lowSince;

        internal SilentTuner() { Reset(); }

        internal void Reset()
        {
            limit = InitialMHz;
            last = overSince = lowSince = double.NaN;
        }

        private static int Reduction(Metrics metrics, int rpm0, int rpm1)
        {
            // Each tachometer has a different quiet range. Power is only an
            // upper threshold: even a sub-15 W workload can be too loud.
            if (rpm0 > 4000 || rpm1 > 4200 || metrics.Temp > 65 || metrics.Watts >= 21) return 300;
            if (rpm0 > 3850 || rpm1 > 4100 || metrics.Temp >= 64 || metrics.Watts >= 18) return 200;
            if (rpm0 > 3700 || rpm1 > 4000 || metrics.Temp >= 62 || metrics.Watts > 15) return 100;
            return 0;
        }

        internal int Step(Metrics metrics, double seconds, int rpm0, int rpm1)
        {
            if (metrics == null) throw new ArgumentNullException("metrics");
            if (!metrics.Valid() || metrics.Watts == 0)
                throw new ArgumentException("Invalid sensor sample.", "metrics");
            if (rpm0 < 0 || rpm0 >= 65535) throw new ArgumentOutOfRangeException("rpm0");
            if (rpm1 < 0 || rpm1 >= 65535) throw new ArgumentOutOfRangeException("rpm1");
            if (!(seconds >= 0 && seconds < double.PositiveInfinity) || seconds < last)
                throw new ArgumentOutOfRangeException("seconds");

            double gap = seconds - last;
            last = seconds;
            if (double.IsNaN(gap) || gap > 3)
            {
                // The first interval may predate Silent mode. After a sampling
                // gap retain the current ceiling, but require fresh evidence.
                overSince = lowSince = double.NaN;
                return limit;
            }

            // A bad tachometer pair cannot establish quiet or noisy airflow.
            // Keep responding to power and temperature in that interval.
            bool reliable = Fans.ValidTachPair(rpm0, rpm1);
            int step = Reduction(metrics, reliable ? rpm0 : 0, reliable ? rpm1 : 0);
            if (step > 0)
            {
                lowSince = double.NaN;
                if (double.IsNaN(overSince))
                {
                    overSince = seconds;
                    cut = step;
                }
                // Use the smallest sustained cut so one spike cannot cause a big drop.
                cut = Math.Min(cut, step);
                if (seconds - overSince >= 2)
                {
                    limit = Math.Max(MinimumMHz, limit - cut);
                    overSince = double.NaN;
                }
                return limit;
            }

            overSince = double.NaN;
            // A continuous workload never earns another boost, even if the
            // firmware itself has throttled the CPU and power has fallen.
            if (reliable && metrics.Cpu <= 30 && metrics.Temp < 56 && metrics.Watts < 10
                && rpm0 <= 3600 && rpm1 <= 3900)
            {
                if (double.IsNaN(lowSince)) lowSince = seconds;
                if (seconds - lowSince >= 30)
                {
                    limit = Math.Min(MaximumMHz, limit + 100);
                    lowSince = seconds;
                }
            }
            else lowSince = double.NaN;
            return limit;
        }
    }
}
