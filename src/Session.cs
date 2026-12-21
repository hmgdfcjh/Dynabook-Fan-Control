using System;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace DynabookFan
{
    internal sealed class Reading
    {
        internal Mode Mode;
        internal Metrics Metrics;
        internal Fans Fans;
        internal int CapMHz;
        internal Guid? OriginalPlan;
    }

    // One sample per UI tick. If the UI freezes it cannot keep the watchdog alive.
    internal sealed class Session
    {
        private readonly object sync = new object();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Controller controller;
        private readonly Policy demoPolicy = new Policy();
        private readonly SilentTuner tuner = new SilentTuner();
        private SilentGuard silent;
        private Sensors sensors;
        private bool paused;
        private bool checkRecovery;
        private int generation;
        internal readonly bool Demo;

        internal Session(bool demo)
        {
            Demo = demo;
            if (!demo) controller = new Controller();
        }

        internal int Generation { get { return System.Threading.Volatile.Read(ref generation); } }

        // Only the read-only verification phase may reinterpret a service error as transient.
        internal static bool BusyAtStartup(Exception error)
        {
            var wmi = error as ManagementException;
            if (wmi != null)
                return wmi.ErrorCode == ManagementStatus.Timedout || wmi.ErrorCode == ManagementStatus.TransportFailure ||
                       wmi.ErrorCode == ManagementStatus.ServerTooBusy || wmi.ErrorCode == ManagementStatus.NotAvailable;
            var rpc = error as COMException;
            if (rpc != null)
                return rpc.ErrorCode == unchecked((int)0x800706BA) || rpc.ErrorCode == unchecked((int)0x800706BB);
            var win32 = error as System.ComponentModel.Win32Exception;
            if (win32 == null) return false;
            switch (win32.NativeErrorCode)
            {
                case 2: case 21: case 32: case 33: case 170: case 1167: case 1722: case 1723: return true;
                default: return false;
            }
        }

        private void Initialize()
        {
            try
            {
                controller.Verify();
                checkRecovery = false;
            }
            catch (Exception error)
            {
                if (!BusyAtStartup(error)) throw;
                throw new DeviceNotReadyException("风扇设备或系统服务尚未就绪。" + error.Message, error);
            }
            sensors = new Sensors();
        }

        internal Reading Poll(int expected, Mode mode, Guid? expectedPlan = null)
        {
            lock (sync)
            {
                if (paused || expected != Generation) return null;
                if (Demo) return Simulate(clock.Elapsed.TotalSeconds + 120, mode);
                try
                {
                    long started = clock.ElapsedMilliseconds;
                    if (mode != Mode.Silent) EndSilent();
                    if (sensors == null) Initialize();
                    Metrics metric = sensors.Read();
                    if (expected != Generation) return null;
                    if (clock.ElapsedMilliseconds - started >= WakeCycle.GapMs)
                        throw new InterruptedCycleException();
                    if (mode != Mode.Original) checkRecovery = true;
                    Fans state = controller.Tick(mode, metric, clock.Elapsed.TotalSeconds,
                        () => expected != Generation);
                    checkRecovery = state.Demand0 != 0 || state.Demand1 != 0;
                    int cap = 0;
                    if (mode == Mode.Silent)
                    {
                        if (expected != Generation) return null;
                        int requested = tuner.Step(metric, clock.Elapsed.TotalSeconds, state.Rpm0, state.Rpm1);
                        if (silent == null) silent = new SilentGuard(expectedPlan);
                        cap = silent.Apply(requested);
                    }
                    return new Reading
                    {
                        Mode = mode, Metrics = metric, Fans = state, CapMHz = cap,
                        OriginalPlan = silent == null ? (Guid?)null : silent.Original
                    };
                }
                catch (Exception failure)
                {
                    try { Clear(); }
                    catch (Exception error)
                    {
                        throw new AggregateException("Recovery could not be verified.", failure, error);
                    }
                    throw;
                }
            }
        }

        private void EndSilent()
        {
            var guard = silent;
            silent = null;
            tuner.Reset();
            if (guard != null) guard.Dispose();
        }

        private void Clear()
        {
            try
            {
                if (!Demo)
                {
                    bool verified = controller.ReleaseAndConfirm();
                    // A failed Tick may have already abandoned its lease to the watchdog.
                    // Persist the warning through close/suspend until a free baseline is verified.
                    if (checkRecovery)
                    {
                        if (!verified) controller.Verify();
                        checkRecovery = false;
                    }
                }
                demoPolicy.Reset();
            }
            finally
            {
                try { EndSilent(); }
                finally
                {
                    if (sensors != null) sensors.Dispose();
                    sensors = null;
                }
            }
        }

        internal Task PauseAsync()
        {
            // Invalidate in-flight work before returning to WM_POWERBROADCAST.
            System.Threading.Interlocked.Increment(ref generation);
            return Task.Run(new Action(PauseCore));
        }

        internal void Pause()
        {
            System.Threading.Interlocked.Increment(ref generation);
            PauseCore();
        }

        private void PauseCore()
        {
            lock (sync)
            {
                paused = true;
                Clear();
            }
        }

        internal void Resume()
        {
            lock (sync)
            {
                System.Threading.Interlocked.Increment(ref generation);
                paused = false;
            }
        }

        internal Reading Simulate(double seconds, Mode mode)
        {
            if (!Demo) throw new InvalidOperationException();
            double wave = Math.Sin(seconds / 8), ripple = Math.Sin(seconds * 1.73);
            // Illustrative points from quiet CPU load, light-load Boost and sustained work.
            var m = new Metrics { Cpu = 100, Watts = 27 + wave * 2 + ripple,
                Temp = 71.1 + Math.Round(wave * 3 + ripple * .6) };
            if (mode == Mode.Silent)
            {
                m.Watts = 9.8 + wave * .6 + ripple * .5;
                m.Temp = 53.1 + Math.Round(wave * 2 + ripple);
            }
            else if (mode == Mode.Boost)
            {
                m.Cpu = 14 + wave * 4 + ripple * 2;
                m.Watts = 6 + wave + ripple;
                m.Temp = 48.1 + Math.Round(wave + ripple);
            }
            int target = demoPolicy.Step(mode, m, seconds);
            int d0 = Levels.Demand(0, Levels.Code(0, target, mode));
            int d1 = Levels.Demand(1, Levels.Code(1, target, mode));
            double rpm0 = mode == Mode.Silent ? 3494 + wave * 28 : 5600 + wave * 220;
            double rpm1 = mode == Mode.Silent ? 3720 + wave * 52 : 6000 + wave * 220;
            var fans = new Fans { Demand0 = d0, Demand1 = d1,
                Rpm0 = 29 * (int)Math.Round((Math.Max(rpm0, d0 * 8004.0 / 81) + ripple * 29) / 29),
                Rpm1 = 29 * (int)Math.Round((Math.Max(rpm1, d1 * 8062.0 / 81) - ripple * 29) / 29) };
            if (mode != Mode.Silent) tuner.Reset();
            return new Reading { Mode = mode, Metrics = m,
                CapMHz = mode == Mode.Silent ? tuner.Step(m, seconds, fans.Rpm0, fans.Rpm1) : 0,
                Fans = fans };
        }
    }
}
