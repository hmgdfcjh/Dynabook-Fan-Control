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

    internal sealed class TransientSampleException : InvalidOperationException
    {
        internal TransientSampleException(string reason) : base(reason) { }
    }

    // These three cumulative FILETIMEs cover all logical CPUs on the X30W-J.
    internal struct CpuTimes
    {
        private readonly ulong idle, kernel, user;

        internal CpuTimes(ulong idle, ulong kernel, ulong user)
        {
            this.idle = idle;
            this.kernel = kernel;
            this.user = user;
        }

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        internal static CpuTimes Capture()
        {
            ulong idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(), "GetSystemTimes failed.");
            return new CpuTimes(idle, kernel, user);
        }

        internal double BusySince(CpuTimes previous)
        {
            if (idle < previous.idle || kernel < previous.kernel || user < previous.user)
                throw new TransientSampleException("CPU time went backwards.");
            ulong dk = kernel - previous.kernel, du = user - previous.user, di = idle - previous.idle;
            // Windows includes idle time in kernel time. Subtract before converting to double.
            if (di > dk || (dk == 0 && du == 0))
                throw new TransientSampleException("Invalid CPU time interval.");
            return ((double)(dk - di) + du) / ((double)dk + du) * 100.0;
        }
    }

    /// <summary>Read temperature and package power via PDH and CPU time via GetSystemTimes.</summary>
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
        private readonly IntPtr temperature, power;
        private CpuTimes previous;
        private readonly Stopwatch interval = new Stopwatch();
        private readonly object sync = new object();

        public Sensors()
        {
            Check(PdhOpenQueryW(IntPtr.Zero, UIntPtr.Zero, out query), "Open query");
            try
            {
                temperature = Add(@"\Thermal Zone Information(\_TZ.TZ02)\High Precision Temperature");
                power = Add(@"\Energy Meter(RAPL_Package0_PKG)\Power");
                Check(PdhCollectQueryData(query), "Prime counters", true);
                previous = CpuTimes.Capture();
                interval.Start();
            }
            catch
            {
                query.Dispose();
                throw;
            }
        }

        internal static void Check(uint status, string operation, bool sample = false)
        {
            if (status == 0) return;
            string detail = operation + " (PDH 0x" + status.ToString("X8") + ")";
            // Only data collection can retry. Never retry permission, handle or setup errors.
            if (sample && (status == 0x800007D1 || (status >= 0x800007D4 && status <= 0x800007D8)
                || status == 0xC0000BBA || status == 0xC0000BC6))
                throw new TransientSampleException(detail);
            throw new InvalidOperationException(detail);
        }

        private IntPtr Add(string path)
        {
            IntPtr counter;
            uint status = PdhAddEnglishCounterW(query, path, UIntPtr.Zero, out counter);
            if (status == 0x800007D1 || status == 0x800007D5 || status == 0xC0000BB8)
                throw new DeviceNotReadyException("Counter not ready: " + path);
            Check(status, path);
            return counter;
        }

        private static double Value(IntPtr counter, string name)
        {
            // PDH_FMT_DOUBLE | PDH_FMT_NOSCALE | PDH_FMT_NOCAP100. mW and tenths K exceed 100.
            const uint format = 0x0200 | 0x1000 | 0x8000;
            Result result;
            Check(PdhGetFormattedCounterValue(counter, format, IntPtr.Zero, out result), name, true);
            if (result.Status != 1) Check(result.Status, name, true); // 0 = valid, 1 = new data
            return result.Value;
        }

        internal static Metrics ReadFresh(Func<Metrics> collect, Action resetCpu)
        {
            // Two extra half-second intervals at most. Never replay an old measurement.
            for (int attempt = 0; ; ++attempt)
            {
                try
                {
                    Metrics sample = collect();
                    if (!sample.Valid()) throw new InvalidOperationException("Invalid TZ02, RAPL or CPU reading.");
                    if (sample.Watts == 0)
                    {
                        if (sample.Temp >= 85) throw new InvalidOperationException("High TZ02 with missing package power.");
                        throw new TransientSampleException("No RAPL package energy.");
                    }
                    return sample;
                }
                catch (TransientSampleException)
                {
                    if (attempt >= 2) throw;
                    resetCpu();
                }
            }
        }

        private Metrics Collect()
        {
            long wait = 500 - interval.ElapsedMilliseconds;
            if (wait > 0) Thread.Sleep((int)wait);
            uint status = PdhCollectQueryData(query);
            interval.Restart();
            Check(status, "Read counters", true);
            double temp = Value(temperature, "TZ02") / 10.0 - 273.15;
            if (!(temp >= 1 && temp <= 125))
                throw new InvalidOperationException("Invalid TZ02 temperature.");
            try
            {
                double watts = Value(power, "RAPL package") / 1000.0;
                CpuTimes current = CpuTimes.Capture();
                double cpu = current.BusySince(previous);
                previous = current;
                return new Metrics { Temp = temp, Watts = watts, Cpu = cpu };
            }
            catch (TransientSampleException error)
            {
                if (temp >= 85) throw new InvalidOperationException("High TZ02 with incomplete telemetry.", error);
                throw;
            }
        }

        public Metrics Read()
        {
            lock (sync)
            {
                if (query.IsClosed) throw new ObjectDisposedException("Sensors");
                return ReadFresh(Collect, delegate
                {
                    previous = CpuTimes.Capture();
                    interval.Restart();
                });
            }
        }

        public void Dispose()
        {
            lock (sync) query.Dispose();
        }
    }
}
