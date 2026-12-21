// Written by OpenAI Codex. See AI_DISCLOSURE.md for provenance.
using System;

namespace DynabookFan
{
    internal static class ControllerTests
    {
        // No drivers, child processes, sensors or real-time delays.
        private sealed class Rig : IFans
        {
            internal readonly Controller Control;
            internal readonly Fans State = new Fans { Rpm0 = 2000, Rpm1 = 2200 };
            internal int Writes, Restores, Arms, Pulses, Disarms;
            internal bool DenyArm, Revoke, Recovered, FailRestore, IgnoreRestore, WrongMaximum;
            internal int FailWrite = -1;
            private bool armed;

            internal Rig() { Control = new Controller(this, () => new FakeGuard(this)); }
            public void Verify() { }
            public Fans Read() { return State; }
            public void SetLevel(int fan, int code)
            {
                Check(armed && Pulses > 0 && !Revoke, "Write without a confirmed lease");
                ++Writes;
                int demand = WrongMaximum ? 40 : Levels.Demand(fan, code);
                if (fan == 0) State.Demand0 = demand;
                else State.Demand1 = demand;
                if (fan == FailWrite) throw new InvalidOperationException("Injected partial write.");
            }
            public void Restore()
            {
                Check(armed, "Restore without a lease");
                ++Restores;
                if (FailRestore) throw new InvalidOperationException("Injected restore failure.");
                if (!IgnoreRestore) State.Demand0 = State.Demand1 = 0;
            }

            private sealed class FakeGuard : IGuard
            {
                private readonly Rig rig;
                internal FakeGuard(Rig rig) { this.rig = rig; }
                public void Arm()
                {
                    ++rig.Arms;
                    if (rig.DenyArm) throw new InvalidOperationException("Busy.");
                    Check(!rig.armed && rig.State.Demand0 == 0 && rig.State.Demand1 == 0, "Not free");
                    rig.armed = true;
                }
                public void Pulse()
                {
                    Check(rig.armed, "Heartbeat without a lease");
                    if (rig.Revoke) throw new InvalidOperationException("Lease revoked.");
                    ++rig.Pulses;
                }
                public bool ShouldRestore() { return !rig.Recovered; }
                public void Dispose()
                {
                    if (!rig.armed) return;
                    Check(rig.State.Demand0 == 0 && rig.State.Demand1 == 0, "Disarmed before restore");
                    rig.armed = false;
                    ++rig.Disarms;
                }
            }
        }

        private static void Check(bool condition, string reason)
        {
            if (!condition) throw new Exception(reason);
        }

        private static void Reject<T>(Action operation) where T : Exception
        {
            try { operation(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        private static readonly Metrics Idle = new Metrics { Temp = 45, Watts = 5, Cpu = 10 };

        private static Rig Running()
        {
            var rig = new Rig();
            rig.Control.Verify();
            rig.Control.Tick(Mode.Boost, Idle, 0);
            return rig;
        }

        private static void Cancellation()
        {
            var r = new Rig();
            r.Control.Verify();
            Reject<OperationCanceledException>(() => r.Control.Tick(Mode.Boost, Idle, 0, () => true));
            Check(r.Arms == 0 && r.Writes == 0, "Stale sample armed a guard");
            Reject<OperationCanceledException>(() => r.Control.Tick(Mode.Boost, Idle, 1, () => r.Arms > 0));
            Check(r.Arms == 1 && r.Pulses == 0 && r.Writes == 0 && r.Disarms == 1, "Cancelled during startup");
            Reject<OperationCanceledException>(() => r.Control.Tick(Mode.Boost, Idle, 2, () => r.Pulses > 0));
            Check(r.Writes == 0 && r.Restores == 0 && r.Disarms == 2, "Cancelled during first heartbeat");
            int start = r.Pulses;
            Reject<OperationCanceledException>(() => r.Control.Tick(Mode.Boost, Idle, 3, () => r.Pulses >= start + 2));
            Check(r.Writes == 1 && r.Restores == 1 && r.Disarms == 3, "Cancellation missed a partial write");

            r = Running();
            r.FailRestore = true;
            Reject<AggregateException>(() => r.Control.Tick(Mode.Boost, Idle, 1, () => true));
            Check(r.Restores == 1 && r.Disarms == 0, "Cancellation hid a rollback failure");
        }

        private static void ChildRecovery()
        {
            var r = Running();
            r.Revoke = r.Recovered = true;
            r.State.Demand0 = r.State.Demand1 = 0;
            Check(r.Control.ReleaseAndConfirm(), "Missing confirmation after child recovery");
            Check(!r.Control.ReleaseAndConfirm(), "A previous readback cannot confirm another release");
            Check(r.Restores == 0 && r.Disarms == 1, "Repeated a completed child recovery");

            r = Running();
            r.Revoke = r.Recovered = true;
            r.State.Demand0 = 40;
            r.State.Demand1 = 0;
            Reject<InvalidOperationException>(r.Control.Release);
            Check(r.Restores == 0 && r.State.Demand0 == 40, "Overwrote a new owner after recovery");
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 1));
            Check(r.Arms == 1, "Rearmed without rechecking the baseline");

            // Even a new request matching our last values is no longer ours.
            r = Running();
            r.Revoke = r.Recovered = true;
            Reject<AggregateException>(() => r.Control.Tick(Mode.Boost, Idle, 1));
            Check(r.Restores == 0 && r.State.Demand0 == 81 && r.State.Demand1 == 81,
                  "Overwrote identical requests after lease expiry");
        }

        public static void Run()
        {
            Cancellation();
            ChildRecovery();
            var r = new Rig();
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 0));
            r.State.Demand1 = 34;
            Reject<InvalidOperationException>(r.Control.Verify);
            r.Control.Release();
            r.State.Demand1 = 0;
            r.Control.Verify();
            r.Control.Tick(Mode.Original, null, 0);
            r.Control.Tick(Mode.Silent, Idle, 1);
            r.State.Demand0 = 22;
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 2));
            Check(r.State.Demand0 == 22 && r.Writes == 0 && r.Restores == 0 && r.Arms == 0,
                  "Foreign request or idle controller was modified");
            r.State.Demand0 = 0;
            r.DenyArm = true;
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 3));
            Check(r.Writes == 0 && r.Restores == 0, "Wrote after lease refusal");

            r = new Rig();
            r.State.ThermalMode = 1;
            Reject<InvalidOperationException>(r.Control.Verify);
            r.State.ThermalMode = 0;
            r.Control.Verify();
            r.State.Rpm1 = 0;
            var warm = new Metrics { Temp = 78, Watts = 22, Cpu = 75 };
            for (int t = 0; t <= 10; ++t) r.Control.Tick(Mode.Silent, warm, t);
            Check(r.Writes == 0 && r.State.Demand0 == 0 && r.State.Demand1 == 0,
                  "Quiet mode should leave both channels with the EC");
            r.Control.Release();
            var busy = new Metrics { Temp = 45, Watts = 28, Cpu = 95 };
            for (int t = 0; t <= 2; ++t) r.Control.Tick(Mode.Enhanced, busy, t);
            Check(r.State.Demand0 == 81 && r.State.Demand1 == 81, "Lost load timer during zero requests");
            r.Control.Release();

            r = Running();
            int pulses = r.Pulses;
            r.Control.Tick(Mode.Boost, Idle, 1);
            Check(r.Writes == 2 && r.Pulses > pulses && r.State.Demand0 == 81 && r.State.Demand1 == 81,
                  "Repeated boost must heartbeat without rewriting");
            // At 50%, the first channel can request its lowest step. The second must release.
            var mild = new Metrics { Temp = 56, Watts = 12, Cpu = 15 };
            r.Control.Tick(Mode.Enhanced, mild, 2);
            Check(r.Writes == 4 && r.State.Demand0 == 40 && r.State.Demand1 == 0,
                  "Independent channel mapping");
            r.Control.Tick(Mode.Original, null, 3);
            r.Control.Release();
            Check(r.Restores == 1 && r.Disarms == 1 && r.State.Demand0 == 0 && r.State.Demand1 == 0,
                  "Idempotent restoration");
            r.Control.Tick(Mode.Enhanced, mild, 4);
            r.Control.Tick(Mode.Silent, Idle, 5);
            Check(r.Arms == 2 && r.Disarms == 2, "New session needs a fresh guard");

            r = new Rig { FailWrite = 1 };
            r.Control.Verify();
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 0));
            Check(r.Restores == 1 && r.Disarms == 1 && r.State.Demand0 == 0 && r.State.Demand1 == 0, "Partial update rollback");
            r = new Rig { WrongMaximum = true };
            r.Control.Verify();
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 0));
            Check(r.Disarms == 1, "Invalid full-speed readback");

            r = Running();
            r.Revoke = true;
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Enhanced, mild, 1));
            Check(r.Writes == 2 && r.Restores == 1 && r.Disarms == 1, "Dead guard needs parent restoration");
            r = Running();
            r.State.Demand1 = 0;
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 1));
            Check(r.Writes == 2 && r.Disarms == 1, "Did not detect lost request");
            r = Running();
            Reject<ArgumentException>(() => r.Control.Tick(Mode.Boost, new Metrics(), 1));
            Check(r.Disarms == 1, "Invalid sensors did not trigger release");

            r = new Rig();
            r.State.Rpm1 = 0;
            r.Control.Verify();
            var active = new Metrics { Temp = 62, Watts = 12, Cpu = 15 };
            for (int t = 0; t < 4; ++t) r.Control.Tick(Mode.Enhanced, active, t);
            for (int t = 4; t < 8; ++t) r.Control.Tick(Mode.Boost, Idle, t);
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 8));
            Check(r.Disarms == 1, "Stalled fan did not trigger release");

            r = Running();
            r.State.Rpm0 = 8033;
            r.State.Rpm1 = 8091;
            Check(r.State.HasRpm, "Full-speed tachometers should be valid");
            r.State.Rpm1 = 57000;
            Check(!r.State.HasRpm, "Bad tachometer pair during spin-down");
            r.Control.Tick(Mode.Boost, Idle, 1);
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 9));
            Check(r.Disarms == 1, "Invalid tachometers must not mask a stalled fan");

            r = Running();
            r.FailRestore = true;
            Reject<AggregateException>(() => r.Control.Tick(Mode.Boost, null, 1));
            Reject<InvalidOperationException>(() => r.Control.Tick(Mode.Boost, Idle, 2));
            Check(r.Disarms == 0 && r.Arms == 1, "Failed recovery disarmed or resumed the watchdog");
            r = Running();
            r.IgnoreRestore = true;
            Reject<InvalidOperationException>(r.Control.Release);
            Check(r.Disarms == 0, "Failed readback disarmed the watchdog");
        }
    }
}
