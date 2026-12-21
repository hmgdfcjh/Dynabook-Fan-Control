using System;

namespace DynabookFan
{
    internal static class SensorTests
    {
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
        }

        private static string Reject(Action operation, bool retryable, bool rebuild = false)
        {
            try { operation(); }
            catch (InvalidOperationException ex)
            {
                Check((ex is TransientSampleException) == retryable && (ex is DeviceNotReadyException) == rebuild,
                    "Wrong error category: " + ex);
                return ex.Message;
            }
            throw new Exception("Bad sample accepted.");
        }

        private static Metrics Sample(double watts = 7.5, double temp = 52, double cpu = 18)
        {
            return new Metrics { Watts = watts, Temp = temp, Cpu = cpu };
        }

        internal static void Run()
        {
            CpuTimes start = new CpuTimes(500, 800, 400);
            Check(new CpuTimes(600, 900, 400).BusySince(start) == 0, "Idle");
            Check(new CpuTimes(500, 830, 470).BusySince(start) == 100, "Busy");
            Check(new CpuTimes(530, 860, 440).BusySince(start) == 70, "Idle is part of kernel time");
            Check(new CpuTimes(515, 850, 450).BusySince(start) == 85, "Enhanced threshold");
            Check(new CpuTimes(570, 880, 420).BusySince(start) == 30, "Silent recovery threshold");
            const ulong edge = 0xFFFFFFFFUL;
            Check(new CpuTimes(edge+21, edge+31, edge+11).BusySince(new CpuTimes(edge-1, edge-1, edge-1)) == 50,
                "FILETIME low word rollover");
            Check(new CpuTimes(0, ulong.MaxValue, ulong.MaxValue).BusySince(new CpuTimes()) == 100, "Wide total");
            Reject(() => start.BusySince(start), true);
            Reject(() => new CpuTimes(499, 860, 440).BusySince(start), true);
            Reject(() => new CpuTimes(501, 799, 440).BusySince(start), true);
            Reject(() => new CpuTimes(501, 860, 399).BusySince(start), true);
            Reject(() => new CpuTimes(550, 840, 500).BusySince(start), true);

            foreach (uint status in new uint[] { 0x800007D1, 0x800007D3, 0x800007D4, 0x800007D5, 0x800007D6, 0x800007D7,
                                                0x800007D8, 0xC0000BBA, 0xC0000BC6 })
            {
                int attempts = 0, baselines = 0;
                var good = Sample();
                var result = Sensors.ReadFresh(delegate
                {
                    if (++attempts == 1) Sensors.Check(status, "Counter", true);
                    if (attempts == 2) return Sample(0);
                    return good;
                }, () => baselines++);
                Check(result == good && attempts == 3 && baselines == 2, "Must resample after transient errors");
                bool rebuild = status == 0x800007D1 || status == 0x800007D4 || status == 0x800007D5;
                Reject(() => Sensors.Check(status, "Setup"), false, rebuild);
            }

            int count = 0, resets = 0;
            Reject(() => Sensors.ReadFresh(delegate
            {
                ++count;
                Sensors.Check(0x800007D6, "Processor time", true);
                return Sample();
            }, () => resets++), true);
            Check(count == 3 && resets == 2, "Persistent failures must reach safe release");

            Action neverReset = delegate { throw new Exception("Unexpected retry"); };
            foreach (uint status in new uint[] { 5, 6, 0xC0000BBC, 0xC0000BB9, 0xC0000BDB, 0xC0000BC4, 0xC0000BB8 })
            {
                string message = Reject(() => Sensors.ReadFresh(delegate
                {
                    Sensors.Check(status, "RAPL", true);
                    return Sample();
                }, neverReset), false, status == 0xC0000BB8);
                Check(message.Contains("RAPL") && message.Contains(status.ToString("X8")), "PDH status lost");
            }

            foreach (double temp in new[] { 0, -1, 125.1, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
                Check(Reject(() => Sensors.ReadFresh(() => Sample(-1, temp), neverReset), false).Contains("TZ02"),
                    "Reject a bad temperature before considering any retry");

            foreach (double watts in new[] { -0.01, 0, 250.01, 251, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
                CheckResampling(Sample(watts, 84.9), "RAPL", watts);
            foreach (double cpu in new[] { -1, 101, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
                CheckResampling(Sample(7, 84.9, cpu), "CPU", cpu);

            count = resets = 0;
            Reject(() => Sensors.ReadFresh(() => ++count == 1 ? Sample(-1) : Sample(0, 85), () => resets++), false);
            Check(count == 2 && resets == 1, "Stop resampling as soon as a hot incomplete sample arrives");

            foreach (var valid in new[] { Sample(15, 85, 100), Sample(250, 125, 0), Sample(0.1, 1, 100) })
                Check(Sensors.ReadFresh(() => valid, neverReset) == valid, "Do not delay a valid sample");
        }

        private static void CheckResampling(Metrics bad, string sensor, double value)
        {
            int count = 0, resets = 0;
            var fresh = Sample(10, 40, 15);
            Metrics result = Sensors.ReadFresh(() => ++count == 1 ? bad : fresh, () => resets++);
            Check(result == fresh && count == 2 && resets == 1, "Never reuse a failed " + sensor + " sample");
            count = resets = 0;
            string reason = Reject(() => Sensors.ReadFresh(delegate { count++; return bad; }, () => resets++), true);
            Check(count == 3 && resets == 2, "Persistent " + sensor + " failures must exhaust a bounded budget");
            Check(reason.Contains(sensor) && reason.Contains(value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
                "Report the failing sensor and reading");
            bad.Temp = 85;
            string hot = Reject(() => Sensors.ReadFresh(() => bad, () => { throw new Exception("Hot retry"); }), false);
            Check(hot.Contains("TZ02") && hot.Contains(sensor), "Hot samples must fail closed");
        }
    }
}
