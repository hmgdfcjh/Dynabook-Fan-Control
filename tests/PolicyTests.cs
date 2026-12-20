using System;

namespace DynabookFan
{
    // No driver, sensors, clock or physical fans are used by this suite.
    internal static class PolicyTests
    {
        private static Metrics Sample(double celsius, double watts, double cpu)
        {
            return new Metrics { Temp = celsius, Watts = watts, Cpu = cpu };
        }

        private static void Expect(int[] actual, int a, int b, string label)
        {
            if (actual.Length != 2 || actual[0] != a || actual[1] != b)
                throw new Exception(label + ": expected " + a + "/" + b + ", got " + string.Join("/", actual));
        }

        private static void Rejected(Action action)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            throw new Exception("Invalid input was accepted.");
        }

        public static void Run()
        {
            var p = new Policy();
            var idle = Sample(45, 4, 8);
            var hot = Sample(86, 30, 95);
            Expect(p.Step(Mode.Original, null, 0, 0, 0), 0, 0, "Original needs no telemetry");
            Expect(p.Step(Mode.Boost, idle, 1, 0, 0), 100, 100, "Boost at idle");
            Expect(p.Step(Mode.Manual, idle, 2, 0, 77), 0, 77, "Independent targets");
            Expect(p.Step(Mode.Manual, hot, 3, 20, 40), 100, 100, "Manual thermal protection");
            Expect(p.Step(Mode.Silent, idle, 4, 0, 0), 100, 100, "Profile switch cannot clear heat guard");
            Expect(p.Step(Mode.Manual, idle, 9, 20, 40), 100, 100, "Hold after heat");
            Expect(p.Step(Mode.Manual, idle, 14, 20, 40), 20, 40, "Thermal recovery");
            Expect(p.Step(Mode.Silent, idle, 15, 0, 0), 0, 0, "Quiet idle");
            Expect(p.Step(Mode.Silent, Sample(75, 22, 70), 16, 0, 0), 50, 50, "Quiet request maximum");
            Expect(p.Step(Mode.Silent, Sample(84, 26, 98), 17, 0, 0), 50, 50, "Quiet below override");
            Expect(p.Step(Mode.Silent, hot, 18, 0, 0), 100, 100, "Quiet override");
            Expect(p.Step(Mode.Original, hot, 19, 0, 0), 0, 0, "Release even when hot");

            // Sustained CPU use must keep high cooling when package power and temperature collapse.
            var high = Sample(58, 21, 91);
            var throttled = Sample(69, 19, 100);
            Expect(p.Step(Mode.Enhanced, high, 0, 0, 0), 50, 50, "Brief load");
            Expect(p.Step(Mode.Enhanced, high, 2, 0, 0), 100, 100, "Sustained load");
            for (int t = 3; t < 78; ++t)
                Expect(p.Step(Mode.Enhanced, throttled, t, 0, 0), 100, 100, "Power drop");
            for (int t = 78; t < 107; ++t)
                Expect(p.Step(Mode.Enhanced, idle, t, 0, 0), 100, 100, "Cooldown");
            Expect(p.Step(Mode.Enhanced, high, 107, 0, 0), 100, 100, "Interrupt cooling");
            for (int t = 108; t < 138; ++t)
                Expect(p.Step(Mode.Enhanced, idle, t, 0, 0), 100, 100, "Restart 30-second delay");
            Expect(p.Step(Mode.Enhanced, idle, 138, 0, 0), 0, 0, "Idle release");

            p.Reset();
            var nearTarget = Sample(56, 27, 65);
            Expect(p.Step(Mode.Enhanced, nearTarget, 0, 0, 0), 50, 50, "Brief power surge");
            Expect(p.Step(Mode.Enhanced, nearTarget, 10, 0, 0), 50, 50, "Discontinuous data");
            Expect(p.Step(Mode.Enhanced, nearTarget, 12, 0, 0), 100, 100, "RAPL early trigger");
            Expect(p.Step(Mode.Enhanced, idle, 13, 0, 0), 100, 100, "Start idle timer");
            Expect(p.Step(Mode.Enhanced, idle, 90, 0, 0), 100, 100, "Gap cannot prove idle");
            Expect(p.Step(Mode.Manual, idle, 91, 87, 12), 87, 12, "Leave enhanced");

            p.Reset();
            Expect(p.Step(Mode.Enhanced, Sample(65, 10, 10), 0, 0, 0), 80, 80, "Curve step");
            Expect(p.Step(Mode.Enhanced, Sample(63, 10, 10), 4, 0, 0), 80, 80, "Deadband");
            Expect(p.Step(Mode.Enhanced, Sample(61, 10, 10), 7, 0, 0), 80, 80, "Short dip");
            Expect(p.Step(Mode.Enhanced, Sample(61, 10, 10), 12, 0, 0), 65, 65, "Hysteresis release");
            Expect(p.Step(Mode.Enhanced, Sample(75, 10, 10), 13, 0, 0), 100, 100, "Immediate hot request");
            Rejected(() => p.Step(Mode.Manual, idle, 14, -1, 0));
            Rejected(() => p.Step(Mode.Manual, idle, 14, 50, 101));
            Rejected(() => p.Step(Mode.Silent, Sample(double.NaN, 20, 50), 14, 0, 0));
            Rejected(() => p.Step(Mode.Enhanced, Sample(58, -2, 50), 14, 0, 0));
            Rejected(() => p.Step(Mode.Boost, Sample(58, 15, 110), 14, 0, 0));
            Rejected(() => p.Step(Mode.Boost, idle, double.PositiveInfinity, 0, 0));
            Rejected(() => p.Step(Mode.Enhanced, idle, 12, 0, 0));
        }
    }
}
