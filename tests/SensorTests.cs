using System;

namespace DynabookFan
{
    internal static class SensorTests
    {
        private static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
        }

        private static void Reject(Action operation, bool retryable)
        {
            try { operation(); }
            catch (InvalidOperationException ex)
            {
                Check((ex is TransientSampleException) == retryable, "Wrong error category: " + ex);
                return;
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

            foreach (uint status in new uint[] { 0x800007D1, 0x800007D4, 0x800007D5, 0x800007D6, 0x800007D7,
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
                Reject(() => Sensors.Check(status, "Setup"), false);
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
            foreach (uint status in new uint[] { 5, 0xC0000BBC, 0xC0000BB9, 0xC0000BDB })
                Reject(() => Sensors.ReadFresh(delegate
                {
                    Sensors.Check(status, "Invalid operation", true);
                    return Sample();
                }, neverReset), false);

            foreach (Metrics bad in new[] { Sample(7, double.NaN), Sample(7, 140), Sample(-1),
                                             Sample(0, 85), Sample(7, 55, 101), Sample(double.PositiveInfinity) })
                Reject(() => Sensors.ReadFresh(() => bad, neverReset), false);

            var hot = Sample(15, 85, 100);
            Check(Sensors.ReadFresh(() => hot, neverReset) == hot, "Do not delay emergency cooling");
        }

    }
}
