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

        private static void Expect(int actual, int expected, string label)
        {
            if (actual != expected)
                throw new Exception(label + ": expected " + expected + ", got " + actual);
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
            Expect(p.Step(Mode.Original, null, 0), 0, "Original needs no telemetry");
            Expect(p.Step(Mode.Boost, idle, 1), 100, "Boost at idle");
            Expect(p.Step(Mode.Enhanced, hot, 3), 100, "Enhanced thermal protection");
            Expect(p.Step(Mode.Silent, idle, 4), 100, "Profile switch cannot clear heat guard");
            Expect(p.Step(Mode.Silent, idle, 9), 100, "Hold after heat");
            Expect(p.Step(Mode.Silent, idle, 14), 0, "Thermal recovery");
            Expect(p.Step(Mode.Silent, idle, 15), 0, "Quiet idle");
            Expect(p.Step(Mode.Silent, Sample(75, 22, 70), 16), 0, "Quiet automatic cooling");
            Expect(p.Step(Mode.Silent, Sample(84, 26, 98), 17), 0, "Quiet below override");
            Expect(p.Step(Mode.Silent, hot, 18), 100, "Quiet override");
            Expect(p.Step(Mode.Original, hot, 19), 0, "Release even when hot");

            // Sustained CPU use must keep high cooling when package power and temperature collapse.
            var high = Sample(58, 21, 91);
            var throttled = Sample(69, 19, 100);
            Expect(p.Step(Mode.Enhanced, high, 0), 50, "Brief load");
            Expect(p.Step(Mode.Enhanced, high, 2), 100, "Sustained load");
            for (int t = 3; t < 78; ++t)
                Expect(p.Step(Mode.Enhanced, throttled, t), 100, "Power drop");
            for (int t = 78; t < 107; ++t)
                Expect(p.Step(Mode.Enhanced, idle, t), 100, "Cooldown");
            Expect(p.Step(Mode.Enhanced, high, 107), 100, "Interrupt cooling");
            for (int t = 108; t < 138; ++t)
                Expect(p.Step(Mode.Enhanced, idle, t), 100, "Restart 30-second delay");
            Expect(p.Step(Mode.Enhanced, idle, 138), 0, "Idle release");

            p.Reset();
            var nearTarget = Sample(56, 27, 65);
            Expect(p.Step(Mode.Enhanced, nearTarget, 0), 50, "Brief power surge");
            Expect(p.Step(Mode.Enhanced, nearTarget, 10), 50, "Discontinuous data");
            Expect(p.Step(Mode.Enhanced, nearTarget, 12), 100, "RAPL early trigger");
            Expect(p.Step(Mode.Enhanced, idle, 13), 100, "Start idle timer");
            Expect(p.Step(Mode.Enhanced, idle, 90), 100, "Gap cannot prove idle");
            Expect(p.Step(Mode.Silent, idle, 91), 0, "Leave enhanced");

            p.Reset();
            Expect(p.Step(Mode.Enhanced, Sample(65, 10, 10), 0), 80, "Curve step");
            Expect(p.Step(Mode.Enhanced, Sample(63, 10, 10), 4), 80, "Deadband");
            Expect(p.Step(Mode.Enhanced, Sample(61, 10, 10), 7), 80, "Short dip");
            Expect(p.Step(Mode.Enhanced, Sample(61, 10, 10), 12), 65, "Hysteresis release");
            Expect(p.Step(Mode.Enhanced, Sample(75, 10, 10), 13), 100, "Immediate hot request");
            Rejected(() => p.Step((Mode)4, idle, 14));
            Rejected(() => p.Step((Mode)(-1), idle, 14));
            Rejected(() => p.Step(Mode.Silent, Sample(double.NaN, 20, 50), 14));
            Rejected(() => p.Step(Mode.Enhanced, Sample(58, -2, 50), 14));
            Rejected(() => p.Step(Mode.Boost, Sample(58, 15, 110), 14));
            Rejected(() => p.Step(Mode.Boost, idle, double.PositiveInfinity));
            Rejected(() => p.Step(Mode.Enhanced, idle, 12));
        }
    }
}
