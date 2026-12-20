using System;

namespace DynabookFan
{
    internal static class SilentTunerTests
    {
        private static Metrics Load(double watts, double celsius = 59, double cpu = 99)
        {
            return new Metrics { Watts = watts, Temp = celsius, Cpu = cpu };
        }

        private static void Expect(int actual, int expected, string label)
        {
            if (actual != expected)
                throw new Exception(label + ": expected " + expected + " MHz, got " + actual);
        }

        private static void Reject(Action action)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            throw new Exception("Silent tuner accepted invalid input.");
        }

        private static void CheckCut(Metrics load, int rpm0, int rpm1, int cut)
        {
            var tuner = new SilentTuner();
            Expect(tuner.Step(load, 0, rpm0, rpm1), 1600, "Ignore pre-Silent interval");
            Expect(tuner.Step(load, 1, rpm0, rpm1), 1600, "One fresh sample");
            Expect(tuner.Step(load, 2, rpm0, rpm1), 1600, "Hold a transient");
            Expect(tuner.Step(load, 3, rpm0, rpm1), 1600 - cut, "Sustained reduction");
        }

        public static void Run()
        {
            var tuner = new SilentTuner();
            var busy = Load(10, 50);
            var idle = Load(5, 48, 10);
            CheckCut(Load(15), 3700, 4000, 0);
            CheckCut(Load(15.1), 0, 0, 100);
            CheckCut(Load(18), 0, 0, 200);
            CheckCut(Load(21), 0, 0, 300);
            CheckCut(busy, 3701, 0, 100);
            CheckCut(busy, 0, 4001, 100);
            CheckCut(busy, 3851, 0, 200);
            CheckCut(busy, 0, 4101, 200);
            CheckCut(busy, 4001, 0, 300);
            CheckCut(busy, 0, 4201, 300);
            CheckCut(Load(8, 62), 0, 0, 100);
            CheckCut(Load(8, 64), 0, 0, 200);
            CheckCut(Load(8, 65.1), 0, 0, 300);
            CheckCut(busy, 7900, 57000, 0);
            CheckCut(Load(18), 7900, 57000, 200);
            for (int t = 0; t < 40; ++t)
                Expect(tuner.Step(idle, t, 57000, 0), 1600, "Unreliable RPM cannot prove quiet");
            tuner.Reset();

            // A short flare from either fan, temperature or power should not persist.
            for (int t = 0; t < 20; t++)
            {
                bool spike = t % 2 == 0;
                Expect(tuner.Step(spike ? Load(28, 75) : busy, t, spike ? 5500 : 3500, 3800),
                    1600, "Ignore isolated spikes");
            }
            for (int t = 20; t < 23; t++)
                Expect(tuner.Step(busy, t, t == 21 ? 6000 : 3750, 0), t == 22 ? 1500 : 1600,
                    "Single spike cannot enlarge a cut");

            // Sustained fan noise must reach the floor even below 15 W.
            tuner.Reset();
            for (int t = 0; t <= 20; t++)
            {
                int expected = t < 3 ? 1600 : t < 6 ? 1300 : t < 9 ? 1000 : 800;
                Expect(tuner.Step(busy, t, 3500, 4400), expected, "Loud second fan");
            }
            for (int t = 21; t < 101; t++)
                Expect(tuner.Step(busy, t, 0, 0), 800, "No boost during sustained work");

            // Interrupt recovery with each of the gates, including the RPM deadbands.
            for (int t = 101; t <= 250; t++)
            {
                var m = t == 130 ? busy : t == 160 ? Load(10, 49, 20) :
                    t == 190 ? Load(5, 56, 20) : idle;
                Expect(tuner.Step(m, t, t == 220 ? 3601 : 3500, t == 250 ? 3901 : 3800),
                    800, "Recovery needs continuous quiet, cool, light load");
            }
            for (int t = 251; t <= 550; t++)
            {
                int expected = Math.Min(1700, 800 + (t - 251) / 30 * 100);
                Expect(tuner.Step(idle, t, 3500, 3800), expected, "Gradual recovery and upper limit");
            }

            tuner.Reset();
            Expect(tuner.Step(idle, 0, 0, 0), 1600, "New session starts fresh");
            for (int t = 1; t < 3; t++) tuner.Step(busy, t, 4100, 0);
            Expect(tuner.Step(busy, 20, 4100, 0), 1600, "Gap breaks sustained noise");
            for (int t = 21; t <= 29; t++) tuner.Step(Load(9, 66), t, 0, 0);
            Expect(tuner.Step(idle, 30, 0, 0), 800, "Heat alone can reach the minimum");
            Expect(tuner.Step(idle, 80, 0, 0), 800, "Gap cannot prove quiet recovery");

            Reject(() => tuner.Step(null, 100, 0, 0));
            Reject(() => tuner.Step(Load(0), 100, 0, 0));
            Reject(() => tuner.Step(Load(double.NaN), 100, 0, 0));
            Reject(() => tuner.Step(Load(15, 0), 100, 0, 0));
            Reject(() => tuner.Step(Load(15, 60, 101), 100, 0, 0));
            Reject(() => tuner.Step(busy, double.PositiveInfinity, 0, 0));
            Reject(() => tuner.Step(busy, double.NaN, 0, 0));
            Reject(() => tuner.Step(busy, 79, 0, 0));
            Reject(() => tuner.Step(busy, 100, -1, 0));
            Reject(() => tuner.Step(busy, 100, 0, 65535));
        }
    }
}
