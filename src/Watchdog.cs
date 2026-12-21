// Written by OpenAI Codex. See AI_DISCLOSURE.md for provenance.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Threading;

namespace DynabookFan
{
    // One lease per control session. A failed lease cannot be rearmed.
    public sealed class Watchdog : IDisposable
    {
        private const int TimeoutMs = 8000;
        private const string LeaseName = @"Global\DynabookFan.X30WJ.750.FirmwareLease";
        private readonly object gate = new object();
        private readonly Stopwatch heartbeat = new Stopwatch();
        private Process child;
        private Signals signals;
        private bool used, armed, disposed;
        internal bool Expired { get { return heartbeat.ElapsedMilliseconds >= TimeoutMs; } }

        private sealed class Signals : IDisposable
        {
            // Events carry no device addresses, fan levels, paths or commands.
            private readonly List<EventWaitHandle> opened = new List<EventWaitHandle>();
            internal readonly EventWaitHandle Ready, Ping, Ack, Disarm, Revoked, Recovered;

            internal Signals(string nonce, bool create)
            {
                string prefix = @"Local\DynabookFan.X30WJ." + nonce + ".";
                try
                {
                    Ready = Open(prefix + "ready", create, EventResetMode.ManualReset);
                    Ping = Open(prefix + "ping", create, EventResetMode.AutoReset);
                    Ack = Open(prefix + "ack", create, EventResetMode.AutoReset);
                    Disarm = Open(prefix + "disarm", create, EventResetMode.ManualReset);
                    Revoked = Open(prefix + "revoked", create, EventResetMode.ManualReset);
                    Recovered = Open(prefix + "recovered", create, EventResetMode.ManualReset);
                }
                catch { Dispose(); throw; }
            }

            private EventWaitHandle Open(string name, bool create, EventResetMode mode)
            {
                bool fresh = true;
                var handle = create ? new EventWaitHandle(false, mode, name, out fresh)
                                    : EventWaitHandle.OpenExisting(name);
                opened.Add(handle);
                if (!fresh) throw new InvalidOperationException("Watchdog event collision.");
                return handle;
            }

            public void Dispose()
            {
                foreach (var handle in opened) handle.Dispose();
                opened.Clear();
            }
        }

        public void Arm()
        {
            lock (gate)
            {
                if (used || disposed) throw new InvalidOperationException("A fresh watchdog is required.");
                used = true;
                try
                {
                    string nonce = Guid.NewGuid().ToString("N");
                    signals = new Signals(nonce, true);
                    using (Process me = Process.GetCurrentProcess())
                    {
                        child = Process.Start(new ProcessStartInfo
                        {
                            FileName = me.MainModule.FileName,
                            Arguments = "--watch " + me.Id.ToString(CultureInfo.InvariantCulture) + " " + nonce,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WindowStyle = ProcessWindowStyle.Hidden
                        });
                    }
                    var startup = Stopwatch.StartNew();
                    while (!signals.Ready.WaitOne(100))
                    {
                        if (child == null || child.HasExited || startup.ElapsedMilliseconds >= 15000)
                            throw new InvalidOperationException("Watchdog could not verify a free fan controller.");
                    }
                    // The child stays read-only until it acknowledges this first ping.
                    signals.Ping.Set();
                    if (!signals.Ack.WaitOne(2500) || signals.Revoked.WaitOne(0) || child.HasExited)
                        throw new InvalidOperationException("Watchdog did not confirm the lease.");
                    heartbeat.Restart();
                    armed = true;
                }
                catch
                {
                    // No controller write is permitted before Arm returns.
                    Dispose();
                    throw;
                }
            }
        }

        // Call from the healthy control loop, immediately before positive requests.
        // A blocked or sleeping worker must never resume with an old lease.
        public void Pulse()
        {
            lock (gate)
            {
                if (!armed || disposed) throw new InvalidOperationException("No active fan lease.");
                try
                {
                    if (Expired) throw new InterruptedCycleException();
                    if (child.HasExited || signals.Revoked.WaitOne(0))
                        throw new InvalidOperationException("Watchdog lease expired.");
                    signals.Ping.Set();
                    bool acknowledged = signals.Ack.WaitOne(1500);
                    if (Expired) throw new InterruptedCycleException();
                    if (!acknowledged || signals.Revoked.WaitOne(0) || child.HasExited)
                        throw new InvalidOperationException("Watchdog heartbeat was lost.");
                    heartbeat.Restart();
                }
                catch
                {
                    armed = false;
                    signals.Revoked.Set();
                    throw;
                }
            }
        }

        // A suspended owner can resume after the child has finished recovery and
        // another program has taken over. Never clear that program's requests.
        internal bool ShouldRestore()
        {
            lock (gate)
            {
                if (disposed || child == null || signals == null)
                    throw new InvalidOperationException("Missing watchdog state.");
                if (signals.Recovered.WaitOne(0)) return false;
                if (armed)
                {
                    // Confirm a live lease even when the user selected Original
                    // directly, without first passing through an active tick.
                    try { Pulse(); return true; }
                    catch (InvalidOperationException) { /* Revocation starts child recovery. */ }
                }
                if (!child.WaitForExit(3000) && !signals.Recovered.WaitOne(0))
                    throw new InvalidOperationException("Watchdog recovery is still pending.");
                // If the child died or failed without confirming recovery, the
                // parent must still attempt to release its outstanding requests.
                return !signals.Recovered.WaitOne(0);
            }
        }

        // Only call after the owner has verified both original requests. On failure,
        // stop pulsing instead. The child will perform its own bounded recovery.
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                try
                {
                    if (signals != null && !signals.Revoked.WaitOne(0)) signals.Disarm.Set();
                    if (child != null) child.WaitForExit(3000);
                }
                catch (InvalidOperationException) { }
                finally
                {
                    armed = false;
                    if (child != null) child.Dispose(); // Never terminate a recovering child.
                    if (signals != null) signals.Dispose();
                }
            }
        }

        private static bool IsParent(Process parent)
        {
            using (var me = Process.GetCurrentProcess())
            using (var info = new ManagementObject("Win32_Process.Handle='" +
                me.Id.ToString(CultureInfo.InvariantCulture) + "'"))
            {
                info.Get();
                return parent.Id != me.Id && !parent.HasExited && parent.SessionId == me.SessionId
                    && parent.Id == Convert.ToInt32(info["ParentProcessId"])
                    && parent.StartTime <= me.StartTime && String.Equals(parent.MainModule.FileName,
                        me.MainModule.FileName, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static bool IsOriginal(Fans fans)
        {
            return fans.Demand0 == 0 && fans.Demand1 == 0 && fans.ThermalMode == 0;
        }

        // Invoked before the UI process takes its single-instance mutex.
        public static int Run(string[] args)
        {
            int pid;
            Guid nonce;
            if (args == null || args.Length != 3 || args[0] != "--watch" ||
                !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid <= 0 ||
                !Guid.TryParseExact(args[2], "N", out nonce) || nonce == Guid.Empty)
                return 2;
            try
            {
                using (Process parent = Process.GetProcessById(pid))
                {
                    if (!IsParent(parent)) return 2;
                    using (var events = new Signals(nonce.ToString("N"), false))
                    using (var lease = new Mutex(false, LeaseName))
                    {
                        try { if (!lease.WaitOne(3000)) return 3; }
                        catch (AbandonedMutexException) { } // Recheck actual requests below.
                        try
                        {
                            var hardware = new Hardware();
                            hardware.Verify();
                            if (!IsOriginal(hardware.Read()) || parent.HasExited || events.Disarm.WaitOne(0))
                                return 3;
                            var handles = new WaitHandle[] { events.Disarm, events.Revoked, events.Ping };
                            events.Ready.Set();
                            if (WaitHandle.WaitAny(handles, 5000) != 2 || parent.HasExited ||
                                !IsOriginal(hardware.Read()) || events.Disarm.WaitOne(0) || events.Revoked.WaitOne(0))
                                return 3;
                            return Supervise(parent, hardware, events, handles);
                        }
                        finally { lease.ReleaseMutex(); }
                    }
                }
            }
            catch (Exception) { return 4; }
        }

        private static int Supervise(Process owner, IFans hardware, Signals events, WaitHandle[] handles)
        {
            try
            {
                var age = Stopwatch.StartNew();
                events.Ack.Set();
                while (!owner.HasExited && age.ElapsedMilliseconds < TimeoutMs)
                {
                    int signal = WaitHandle.WaitAny(handles, 200);
                    if (signal == 0 && IsOriginal(hardware.Read())) return 0;
                    if (signal == 0 || signal == 1 || age.ElapsedMilliseconds >= TimeoutMs) break;
                    if (signal == 2)
                    {
                        age.Restart();
                        events.Ack.Set();
                    }
                }
            }
            catch (Exception) { /* Any failure after the handshake must release the lease. */ }

            events.Revoked.Set();
            // Recheck after a short delay so an in-flight owner request cannot silently
            // follow the first restoration. Restore itself retries both channels.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    hardware.Restore();
                    Thread.Sleep(350);
                    if (IsOriginal(hardware.Read()))
                    {
                        events.Recovered.Set();
                        return 0;
                    }
                }
                catch (Exception) { Thread.Sleep(150); }
            }
            return 5;
        }
    }
}
