using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace DynabookFan
{
    public sealed class Metrics
    {
        public double Temp;   // TZ02 in degrees Celsius, not the CPU's digital junction sensor.
        public double Watts;  // RAPL package average over this sample interval.
        public double Cpu;    // Total processor busy time in percent.

        internal bool Valid()
        {
            return Temp >= 1 && Temp <= 125 && Watts >= 0 && Watts <= 250 && Cpu >= 0 && Cpu <= 100;
        }
    }

    /// <summary>Collect all three local Windows counters on one worker in a single query.</summary>
    public sealed class Sensors : IDisposable
    {
        private sealed class Query : SafeHandleZeroOrMinusOneIsInvalid
        {
            public Query() : base(true) { }
            protected override bool ReleaseHandle() { return PdhCloseQuery(handle) == 0; }
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct Result
        {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }

        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhOpenQueryW(IntPtr source, UIntPtr data, out Query query);
        [DllImport("pdh.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounterW(Query query, string path, UIntPtr data, out IntPtr counter);
        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhCollectQueryData(Query query);
        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Result value);
        [DllImport("pdh.dll", ExactSpelling = true)]
        private static extern uint PdhCloseQuery(IntPtr query);

        private readonly Query query;
        private readonly IntPtr temperature, power, processor;
        private readonly Stopwatch interval = new Stopwatch();
        private readonly object sync = new object();

        public Sensors()
        {
            Check(PdhOpenQueryW(IntPtr.Zero, UIntPtr.Zero, out query), "Open query");
            try
            {
                temperature = Add(@"\Thermal Zone Information(\_TZ.TZ02)\High Precision Temperature");
                power = Add(@"\Energy Meter(RAPL_Package0_PKG)\Power");
                processor = Add(@"\Processor Information(_Total)\% Processor Time");
                Check(PdhCollectQueryData(query), "Prime counters");
                interval.Start();
            }
            catch
            {
                query.Dispose();
                throw;
            }
        }

        private static void Check(uint status, string operation)
        {
            if (status != 0) throw new InvalidOperationException(operation + " (PDH 0x" + status.ToString("X8") + ")");
        }

        private IntPtr Add(string path)
        {
            IntPtr counter;
            Check(PdhAddEnglishCounterW(query, path, UIntPtr.Zero, out counter), path);
            return counter;
        }

        private static double Value(IntPtr counter, string name)
        {
            // PDH_FMT_DOUBLE | PDH_FMT_NOSCALE | PDH_FMT_NOCAP100. mW and tenths K exceed 100.
            const uint format = 0x0200 | 0x1000 | 0x8000;
            Result result;
            Check(PdhGetFormattedCounterValue(counter, format, IntPtr.Zero, out result), name);
            if (result.Status != 1) Check(result.Status, name); // 0 = valid, 1 = new data
            return result.Value;
        }

        public Metrics Read()
        {
            lock (sync)
            {
                if (query.IsClosed) throw new ObjectDisposedException("Sensors");
                // Both CPU usage and RAPL power require two distinct collections.
                long wait = 500 - interval.ElapsedMilliseconds;
                if (wait > 0) Thread.Sleep((int)wait);
                Check(PdhCollectQueryData(query), "Read counters");
                interval.Restart();
                var sample = new Metrics
                {
                    Temp = Value(temperature, "TZ02") / 10.0 - 273.15,
                    Watts = Value(power, "RAPL package") / 1000.0,
                    Cpu = Value(processor, "Processor time")
                };
                if (!sample.Valid() || sample.Watts == 0)
                    throw new InvalidOperationException("Invalid TZ02, RAPL or CPU reading.");
                return sample;
            }
        }

        public void Dispose()
        {
            lock (sync) query.Dispose();
        }
    }
}
