using System;

namespace DynabookFan
{
    internal static class WakeCycleTests
    {
        private static void Check(bool result, string name)
        {
            if (!result) throw new Exception(name);
        }

        internal static void Run()
        {
            var wake = new WakeCycle();
            Check(wake.Ready(0) && !wake.MissedNotification(5999) && wake.MissedNotification(11999),
                "Missing power notification threshold");
            Check(wake.Resume(11999) && !wake.Ready(13198) && wake.Ready(13199), "Wake settle interval");
            Check(!wake.Resume(13200), "Duplicate wake during recovery");
            Check(!wake.Retry(new SilentPlanChangedException(), 13200) &&
                !wake.Retry(new InvalidOperationException(), 13200) &&
                !wake.Retry(new AggregateException(new TransientSampleException("cleanup")), 13200),
                "Never retry ownership, identity or release failures");
            var sample = new TransientSampleException("sample");
            Check(wake.Retry(sample, 13200) && !wake.Ready(15199) && wake.Ready(15200), "First retry");
            Check(wake.Retry(new DeviceNotReadyException("driver"), 15200) &&
                !wake.Ready(19199) && wake.Ready(19200), "Second retry");
            Check(wake.Retry(sample, 19200) && !wake.Ready(27199) && wake.Ready(27200), "Third retry");
            Check(!wake.Retry(sample, 27200), "Unbounded retries");
            wake.Suspend(27201);
            Check(wake.Sleeping && !wake.Recovering && !wake.Ready(29000), "Suspend must cancel retries");
            Check(wake.Resume(29000) && wake.Retry(new InterruptedCycleException(), 31000),
                "A slow first hardware check after wake must allow a bounded retry");
            wake.Complete();
            Check(!wake.Resume(33000) && wake.Ready(33000) && !wake.Retry(sample, 33000),
                "Replayed resume or retry outside of wake");
            wake.Suspend(33001);
            Check(wake.Resume(33002), "Real suspend must bypass duplicate wake filter");
        }
    }
}
