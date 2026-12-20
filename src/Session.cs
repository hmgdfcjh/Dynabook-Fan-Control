using System;
using System.Diagnostics;

namespace DynabookFan
{
    internal sealed class Reading
    {
        internal Mode Mode;
        internal Metrics Metrics;
        internal Fans Fans;
        internal int Target0, Target1, CapMHz;
        internal DateTime Time;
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

        internal Reading Poll(int expected, Mode mode, int manual0, int manual1)
        {
            lock (sync)
            {
                if (paused || expected != Generation) return null;
                if (Demo) return Simulate(clock.Elapsed.TotalSeconds + 120, mode, manual0, manual1);
                try
                {
                    if (mode != Mode.Silent) EndSilent();
                    if (sensors == null)
                    {
                        controller.Verify();
                        checkRecovery = false;
                        sensors = new Sensors();
                    }
                    Metrics metric = sensors.Read();
                    if (expected != Generation) return null;
                    if (mode != Mode.Original) checkRecovery = true;
                    Fans state = controller.Tick(mode, metric, clock.Elapsed.TotalSeconds, manual0, manual1,
                        () => expected != Generation);
                    checkRecovery = state.Demand0 != 0 || state.Demand1 != 0;
                    int cap = 0;
                    if (mode == Mode.Silent)
                    {
                        if (expected != Generation) return null;
                        int requested = tuner.Step(metric, clock.Elapsed.TotalSeconds, state.Rpm0, state.Rpm1);
                        if (silent == null) silent = new SilentGuard();
                        cap = silent.Apply(requested);
                    }
                    return new Reading
                    {
                        Mode = mode, Metrics = metric, Fans = state, Time = DateTime.UtcNow,
                        Target0 = controller.Target0, Target1 = controller.Target1, CapMHz = cap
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
                    controller.Release();
                    // A failed Tick may have already abandoned its lease to the watchdog.
                    // Persist the warning through close/suspend until a free baseline is verified.
                    if (checkRecovery)
                    {
                        controller.Verify();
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

        internal void Pause()
        {
            System.Threading.Interlocked.Increment(ref generation);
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

        internal Reading Simulate(double seconds, Mode mode, int a, int b)
        {
            if (!Demo) throw new InvalidOperationException();
            double wave = Math.Sin(seconds / 8), ripple = Math.Sin(seconds * 1.73);
            var m = new Metrics { Temp = 68 + wave * 5 + ripple * .6,
                Watts = 24 + 5 * Math.Sin(seconds / 8 + .8) + ripple, Cpu = 86 + 7 * wave + ripple * 3 };
            int[] targets = demoPolicy.Step(mode, m, seconds, a, b);
            int d0 = Levels.Demand(0, Levels.Code(0, targets[0], mode));
            int d1 = Levels.Demand(1, Levels.Code(1, targets[1], mode));
            var fans = new Fans { Demand0 = d0, Demand1 = d1,
                Rpm0 = (int)(Math.Max(4800 + wave * 780, d0 * 99) + ripple * 35),
                Rpm1 = (int)(Math.Max(5700 + wave * 840, d1 * 100) - ripple * 35) };
            if (mode != Mode.Silent) tuner.Reset();
            return new Reading { Time = DateTime.UtcNow, Mode = mode, Metrics = m,
                CapMHz = mode == Mode.Silent ? tuner.Step(m, seconds, fans.Rpm0, fans.Rpm1) : 0,
                Fans = fans, Target0 = targets[0], Target1 = targets[1] };
        }
    }
}
