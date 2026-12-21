// Written by OpenAI Codex. See AI_DISCLOSURE.md for provenance.
using System;

namespace DynabookFan
{
    public sealed class Fans
    {
        public int Rpm0, Rpm1, Pwm0, Pwm1, Demand0, Demand1, ThermalMode;

        // On this firmware the two tachometers can both jump on the same
        // spin-down tick. Leave headroom above the observed ~8100 RPM maximum.
        internal static bool ValidTachPair(int first, int second)
        {
            return first >= 0 && first <= 9000 && second >= 0 && second <= 9000;
        }

        internal bool HasRpm { get { return ValidTachPair(Rpm0, Rpm1); } }
    }

    public interface IFans
    {
        void Verify();
        Fans Read();
        void SetLevel(int fan, int code);
        void Restore();
    }

    internal interface IGuard : IDisposable
    {
        void Arm();
        void Pulse();
        bool ShouldRestore();
    }

    public sealed class Controller
    {
        private sealed class Guard : IGuard
        {
            private readonly Watchdog watchdog = new Watchdog();
            public void Arm() { watchdog.Arm(); }
            public void Pulse() { watchdog.Pulse(); }
            public bool ShouldRestore() { return watchdog.ShouldRestore(); }
            internal bool Expired { get { return watchdog.Expired; } }
            public void Dispose() { watchdog.Dispose(); }
        }

        private readonly object gate = new object();
        private readonly IFans hardware;
        private readonly Func<IGuard> newGuard;
        private readonly Policy policy = new Policy();
        private IGuard guard;
        private bool verified, issued;
        private int code0, code1;
        private double stopped0 = double.NaN, stopped1 = double.NaN;

        public Controller() : this(new Hardware(), () => new Guard()) { }

        internal Controller(IFans hardware, Func<IGuard> newGuard)
        {
            this.hardware = hardware;
            this.newGuard = newGuard;
        }

        public void Verify()
        {
            lock (gate)
            {
                if (guard != null) throw new InvalidOperationException("Release fan control before verification.");
                verified = false;
                hardware.Verify();
                CheckFree(Read());
                verified = true;
            }
        }

        private Fans Read()
        {
            Fans f = hardware.Read();
            if (f.ThermalMode != 0) throw new InvalidOperationException("Firmware thermal mode changed.");
            return f;
        }

        private static void CheckFree(Fans f)
        {
            if (f.Demand0 != 0 || f.Demand1 != 0)
                throw new InvalidOperationException("Another fan request is active. Close the other controller first.");
        }

        private static void CheckCancellation(Func<bool> cancelled)
        {
            if (cancelled != null && cancelled()) throw new OperationCanceledException("Fan update cancelled.");
        }

        public Fans Tick(Mode mode, Metrics metrics, double seconds, Func<bool> cancelled = null)
        {
            lock (gate)
            {
                try
                {
                    if (!verified) throw new InvalidOperationException("Fan hardware is not verified.");
                    CheckCancellation(cancelled);
                    int target = policy.Step(mode, metrics, seconds);
                    int first = Levels.Code(0, target, mode), second = Levels.Code(1, target, mode);
                    Fans state;
                    if (first == 0 && second == 0)
                    {
                        // Continue tracking the policy's timers even while it needs no extra cooling.
                        state = EndLease() ?? Read();
                        CheckFree(state);
                    }
                    else
                    {
                        state = Apply(first, second, seconds, cancelled);
                    }
                    return state;
                }
                catch (Exception error)
                {
                    try { Release(); }
                    catch (Exception recovery)
                    {
                        throw new AggregateException("Fan control failed and recovery could not be verified.", error, recovery);
                    }
                    throw;
                }
            }
        }

        private Fans Apply(int first, int second, double seconds, Func<bool> cancelled)
        {
            Fans state = Read();
            CheckCancellation(cancelled);
            if (guard == null)
            {
                CheckFree(state);
                IGuard next = newGuard();
                // Arm independently verifies both zero requests under the firmware lease.
                // A refusal here never gives us the right to clear someone else's requests.
                try { next.Arm(); }
                catch { next.Dispose(); throw; }
                guard = next;
                CheckCancellation(cancelled);
            }
            else if (state.Demand0 != Levels.Demand(0, code0) || state.Demand1 != Levels.Demand(1, code1))
            {
                var active = guard as Guard;
                if (state.Demand0 == 0 && state.Demand1 == 0 && active != null && active.Expired)
                    throw new InterruptedCycleException();
                throw new InvalidOperationException("Fan request changed outside the control loop.");
            }

            if (first != code0)
            {
                guard.Pulse();
                CheckCancellation(cancelled);
                issued = true;
                hardware.SetLevel(0, first);
            }
            if (second != code1)
            {
                guard.Pulse();
                CheckCancellation(cancelled);
                issued = true;
                hardware.SetLevel(1, second);
            }
            if (first != code0 || second != code1) state = Read();
            CheckChannel(0, first, state.Demand0, state.HasRpm ? state.Rpm0 : 0, seconds, ref stopped0);
            CheckChannel(1, second, state.Demand1, state.HasRpm ? state.Rpm1 : 0, seconds, ref stopped1);
            guard.Pulse();
            CheckCancellation(cancelled);
            code0 = first;
            code1 = second;
            return state;
        }

        private static void CheckChannel(int fan, int code, int demand, int rpm, double seconds, ref double stopped)
        {
            if (demand != Levels.Demand(fan, code))
                throw new InvalidOperationException("Fan " + fan + " request failed readback.");

            // Allow spin-up, but changing a nonzero request must not restart the grace period.
            if (code == 0 || rpm > 0) stopped = double.NaN;
            else if (double.IsNaN(stopped)) stopped = seconds;
            else if (seconds - stopped >= 8)
                throw new InvalidOperationException("Fan " + fan + " has no valid nonzero RPM for 8 seconds.");
        }

        public void Release()
        {
            ReleaseAndConfirm();
        }

        // EndLease already read back both fan requests and the firmware thermal mode.
        // Avoid a second WMI enumeration while Windows services are suspending.
        internal bool ReleaseAndConfirm()
        {
            lock (gate)
            {
                policy.Reset();
                return EndLease() != null;
            }
        }

        private Fans EndLease()
        {
            IGuard active = guard;
            bool outstanding = issued;
            guard = null;
            issued = false;
            code0 = code1 = 0;
            stopped0 = stopped1 = double.NaN;
            if (active == null) return null;
            try
            {
                if (outstanding && active.ShouldRestore()) hardware.Restore();
                // Even a confirmed child recovery is a point-in-time observation.
                // Report a later foreign request instead of claiming the EC is free.
                Fans state = Read();
                CheckFree(state);
                active.Dispose();
                return state;
            }
            catch
            {
                // Do not disarm or resume pulses. The child will retry independently.
                // The parent must reverify a free baseline before taking another lease.
                verified = false;
                throw;
            }
        }
    }
}
