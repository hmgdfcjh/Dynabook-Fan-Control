using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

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
            Check(Session.BusyAtStartup(new COMException("busy", unchecked((int)0x800706BB))) &&
                Session.BusyAtStartup(new Win32Exception(1722)) && Session.BusyAtStartup(new Win32Exception(170)) &&
                !Session.BusyAtStartup(new Win32Exception(5)) && !Session.BusyAtStartup(new UnauthorizedAccessException()) &&
                !Session.BusyAtStartup(new COMException("denied", unchecked((int)0x80070005))),
                "Only transient service and device errors can delay verification");
            using (var log = new MemoryStream())
            {
                Diagnostics.Append(log, "first");
                long previous = log.Length;
                Diagnostics.Append(log, "second");
                Check(log.Length > previous, "Diagnostic records overwritten");
                log.SetLength(Diagnostics.MaxBytes);
                Diagnostics.Append(log, "first");
                Check(log.Length == previous, "Local diagnostics grew past their size limit");
            }
            var startup = new WakeCycle();
            Check(!startup.Retry(new InvalidOperationException("hot"), 0) &&
                !startup.Retry(new AggregateException(new DeviceNotReadyException("release")), 0) &&
                !startup.Recovering, "Do not restart control after a safety error at launch");
            Check(startup.Retry(new DeviceNotReadyException("driver"), 500) &&
                startup.Recovering && !startup.Ready(2499) && startup.Ready(2500),
                "Login before the driver is ready");
            Check(!startup.Resume(2000) && startup.Attempts == 1, "Wake reset the in-flight retry budget");
            startup.Complete();
            Check(startup.Attempts == 0 && !startup.Recovering, "Successful startup did not clear retries");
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
            Check(wake.Sleeping && !wake.Recovering && !wake.Ready(29000) &&
                !wake.Retry(sample, 29000), "Suspend must cancel retries");
            Check(wake.Resume(29000) && wake.Retry(new InterruptedCycleException(), 31000),
                "A slow first hardware check after wake must allow a bounded retry");
            wake.Complete();
            Check(!wake.Resume(33000) && wake.Ready(33000) && wake.Retry(sample, 33000) &&
                wake.Recovering && !wake.Ready(34999) && wake.Attempts == 1,
                "A fresh transient error after wake should start its own recovery");
            wake.Suspend(33001);
            Check(wake.Resume(33002), "Real suspend must bypass duplicate wake filter");
        }
    }
}
