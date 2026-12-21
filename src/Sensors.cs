using System;
using System.Diagnostics;
using System.Globalization;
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

        internal static bool ValidTemperature(double temp) { return temp >= 1 && temp <= 125; }
        internal bool ValidPower() { return Watts >= 0 && Watts <= 250; }
        internal bool ValidCpu() { return Cpu >= 0 && Cpu <= 100; }
        internal bool Valid() { return ValidTemperature(Temp) && ValidPower() && ValidCpu(); }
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
            {
                int code = Marshal.GetLastWin32Error();
                throw new System.ComponentModel.Win32Exception(code, "读取 CPU 时间失败（Win32 " + code + "）。");
            }
            return new CpuTimes(idle, kernel, user);
        }

        internal double BusySince(CpuTimes previous)
        {
            if (idle < previous.idle || kernel < previous.kernel || user < previous.user)
                throw new TransientSampleException("CPU 累计时间倒退。");
            ulong dk = kernel - previous.kernel, du = user - previous.user, di = idle - previous.idle;
            // Windows includes idle time in kernel time. Subtract before converting to double.
            if (di > dk || (dk == 0 && du == 0))
                throw new TransientSampleException("CPU 时间差异常（空闲 " + di + "，内核 " + dk + "，用户 " + du + "）。");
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
            Check(PdhOpenQueryW(IntPtr.Zero, UIntPtr.Zero, out query), "创建传感器查询");
            try
            {
                temperature = Add(@"\Thermal Zone Information(\_TZ.TZ02)\High Precision Temperature", "TZ02 温区");
                power = Add(@"\Energy Meter(RAPL_Package0_PKG)\Power", "RAPL 封装功耗");
                Check(PdhCollectQueryData(query), "初始化传感器", true);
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
            string detail = operation + "（PDH 0x" + status.ToString("X8") + "）";
            // Retry short-lived data errors on the same query. A missing object needs a fresh query.
            if (sample && (status == 0x800007D1 || (status >= 0x800007D3 && status <= 0x800007D8)
                || status == 0xC0000BBA || status == 0xC0000BC6))
                throw new TransientSampleException("暂时无法采集" + detail);
            if (status == 0xC0000BB8 || status == 0x800007D1 || status == 0x800007D4 || status == 0x800007D5)
                throw new DeviceNotReadyException("传感器尚未就绪，" + detail);
            if (status == 5 || status == 0xC0000BDB)
                throw new InvalidOperationException("权限不足，" + detail);
            if (status == 6 || status == 0xC0000BBC)
                throw new InvalidOperationException("查询句柄无效，" + detail);
            if (status == 0xC0000BB9)
                throw new InvalidOperationException("找不到计数器，" + detail);
            throw new InvalidOperationException("传感器查询失败，" + detail);
        }

        private IntPtr Add(string path, string name)
        {
            IntPtr counter;
            Check(PdhAddEnglishCounterW(query, path, UIntPtr.Zero, out counter), name);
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

        private static void CheckTemperature(double temp)
        {
            if (!Metrics.ValidTemperature(temp))
                throw new InvalidOperationException("TZ02 温区读数异常（" + temp.ToString("R", CultureInfo.InvariantCulture) + " °C）。");
        }

        private static InvalidOperationException HotSample(double temp, string reason, Exception cause = null)
        {
            return new InvalidOperationException("TZ02 已达 " + temp.ToString("F1") + " °C，" + reason, cause);
        }

        internal static Metrics ReadFresh(Func<Metrics> collect, Action resetCpu)
        {
            // Two extra half-second intervals at most. Never replay an old measurement.
            for (int attempt = 0; ; ++attempt)
            {
                try
                {
                    Metrics sample = collect();
                    CheckTemperature(sample.Temp);
                    string problem;
                    if (!sample.ValidPower() || sample.Watts == 0)
                        problem = "RAPL 封装功耗读数异常（" + sample.Watts.ToString("R", CultureInfo.InvariantCulture) + " W）。";
                    else if (!sample.ValidCpu())
                        problem = "CPU 占用率读数异常（" + sample.Cpu.ToString("R", CultureInfo.InvariantCulture) + "%）。";
                    else return sample;
                    if (sample.Temp >= 85) throw HotSample(sample.Temp, problem);
                    throw new TransientSampleException(problem);
                }
                catch (TransientSampleException error)
                {
                    if (attempt >= 2) throw;
                    Diagnostics.Record("丢弃本次采样，准备第 " + (attempt + 1) + " 次重采。" + error.Message);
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
            Check(status, "温区及功耗数据", true);
            double temp = Value(temperature, "TZ02 温区") / 10.0 - 273.15;
            CheckTemperature(temp);
            try
            {
                double watts = Value(power, "RAPL 封装功耗") / 1000.0;
                CpuTimes current = CpuTimes.Capture();
                double cpu = current.BusySince(previous);
                previous = current;
                return new Metrics { Temp = temp, Watts = watts, Cpu = cpu };
            }
            catch (InvalidOperationException error)
            {
                if (temp >= 85) throw HotSample(temp, error.Message, error);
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
