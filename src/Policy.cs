using System;

namespace DynabookFan
{
    public enum Mode { Original, Silent, Enhanced, Boost, Manual }

    /// <summary>Extra cooling requests only. Zero relinquishes the request to the EC.</summary>
    public sealed class Policy
    {
        private const double MaxSampleGap = 5.0;
        private double last = double.NaN;
        private double highSince = double.NaN;
        private double idleSince = double.NaN;
        private double lowerSince = double.NaN;
        private double safeSince = double.NaN;
        private Mode previous;
        private bool emergency, latched;
        private int floor;

        public void Reset()
        {
            previous = Mode.Original;
            last = highSince = idleSince = lowerSince = safeSince = double.NaN;
            latched = emergency = false;
            floor = 0;
        }

        private static bool Held(ref double start, bool condition, double now, double duration)
        {
            if (!condition) { start = double.NaN; return false; }
            if (double.IsNaN(start)) start = now;
            return now - start >= duration;
        }

        private static int Curve(Mode mode, double c)
        {
            if (mode == Mode.Silent)
            {
                // The EC can always request more. Never restrict cooling or throttle the CPU.
                if (c >= 75) return 50;
                if (c >= 70) return 40;
                if (c >= 60) return 30;
                return 0;
            }
            if (c >= 75) return 100;
            if (c >= 70) return 90;
            if (c >= 65) return 80;
            if (c >= 60) return 65;
            if (c >= 55) return 50;
            if (c >= 50) return 40;
            return 0;
        }

        /// <param name="seconds">Monotonic time in seconds, e.g. Stopwatch.Elapsed.TotalSeconds.</param>
        public int[] Step(Mode mode, Metrics metric, double seconds, int manual0, int manual1)
        {
            if (mode == Mode.Original) { Reset(); return Both(0); }
            if (!Enum.IsDefined(typeof(Mode), mode)) throw new ArgumentOutOfRangeException("mode");
            if (metric == null) throw new ArgumentNullException("metric");
            if (!(seconds >= 0 && seconds < double.PositiveInfinity) || seconds < last)
                throw new ArgumentOutOfRangeException("seconds");
            if (!metric.Valid()) throw new ArgumentException("Invalid sensor sample.", "metric");
            if (mode == Mode.Manual && (manual0 < 0 || manual0 > 100 || manual1 < 0 || manual1 > 100))
                throw new ArgumentOutOfRangeException("manual0", "Both targets must be between 0 and 100.");

            if (seconds - last > MaxSampleGap)
            {
                // A gap is not evidence of continuous cooling or continuous load.
                highSince = idleSince = safeSince = lowerSince = double.NaN;
            }
            last = seconds;
            if (mode != previous)
            {
                latched = false;
                highSince = idleSince = lowerSince = double.NaN;
                floor = 0;
                previous = mode;
            }

            double c = metric.Temp;
            if (c >= 85) emergency = true;
            if (emergency && Held(ref safeSince, c <= 75, seconds, 10))
            {
                emergency = false;
                safeSince = double.NaN;
            }
            if (mode == Mode.Boost) return Both(100);
            if (mode == Mode.Manual)
                return emergency ? Both(100) : new[] { manual0, manual1 };

            if (mode == Mode.Enhanced)
            {
                // Anticipate the ~28 W workload. There is no power-limit write here.
                if (c >= 75 || Held(ref highSince, metric.Cpu >= 85 || metric.Watts >= 26, seconds, 2))
                    latched = true;
                if (latched && Held(ref idleSince, c < 60 && metric.Cpu <= 60 && metric.Watts <= 20, seconds, 30))
                {
                    latched = false;
                    highSince = idleSince = double.NaN;
                }
            }
            if (latched || emergency)
            {
                lowerSince = double.NaN;
                floor = 0;
                return Both(100);
            }

            // Raise promptly. Drop only after 5 s below a threshold, with a 3 C deadband.
            int next = Curve(mode, c);
            if (next >= floor)
            {
                floor = next;
                lowerSince = double.NaN;
            }
            else if (Held(ref lowerSince, Curve(mode, c + 3) < floor, seconds, 5))
            {
                floor = Curve(mode, c + 3);
                lowerSince = double.NaN;
            }
            return Both(floor);
        }

        private static int[] Both(int percent) { return new[] { percent, percent }; }
    }
}
