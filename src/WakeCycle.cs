using System;

namespace DynabookFan
{
    internal sealed class DeviceNotReadyException : InvalidOperationException
    {
        internal DeviceNotReadyException(string message, Exception cause = null) : base(message, cause) { }
    }

    internal sealed class InterruptedCycleException : InvalidOperationException
    {
        internal InterruptedCycleException() : base("Fan control sampling was interrupted.") { }
    }

    // All timestamps use elapsed milliseconds. The dispatcher owns this state machine.
    internal sealed class WakeCycle
    {
        internal const int GapMs = 6000; // Reinitialize before touching a potentially expired 8 s lease.
        private long lastTick, lastWake = -6000, nextTry;
        private int retries;
        internal bool Sleeping { get; private set; }
        internal bool Recovering { get; private set; }

        internal bool MissedNotification(long now)
        {
            bool gap = now - lastTick >= GapMs;
            lastTick = now;
            return gap;
        }

        internal void Suspend(long now)
        {
            lastTick = now;
            Sleeping = true;
            Complete();
        }

        internal bool Resume(long now)
        {
            // Windows can send both automatic and interactive wake messages.
            if (!Sleeping && (Recovering || now - lastWake < GapMs)) return false;
            Sleeping = false;
            Recovering = true;
            lastTick = lastWake = now;
            nextTry = now + 1200;
            retries = 0;
            return true;
        }

        internal bool Ready(long now)
        {
            return !Sleeping && (!Recovering || now >= nextTry);
        }

        internal bool Retry(Exception error, long now)
        {
            if (!Recovering || retries >= 3 ||
                !(error is TransientSampleException || error is DeviceNotReadyException ||
                  error is InterruptedCycleException || error is SilentExpiredException)) return false;
            nextTry = now + (2000L << retries++);
            return true;
        }

        internal void Complete()
        {
            Recovering = false;
            retries = 0;
        }
    }
}
