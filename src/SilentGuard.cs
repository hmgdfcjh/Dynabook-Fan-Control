// Written by OpenAI Codex. See AI_DISCLOSURE.md for provenance.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Management;
using System.Text;
using System.Threading;

namespace DynabookFan
{
    // Each selection gets a new guard. An expired selection cannot be resumed.
    internal sealed class SilentGuard : IDisposable
    {
        private const int TimeoutMs = 8000;
        private const string SessionKey = "DYNABOOK_FAN_SILENT_SESSION";
        private const string LeaseName = @"Global\DynabookFan.X30WJ.750.SilentPlan";
        private const int Requested = 0, Effective = 4, ChildPid = 8, Restored = 12;
        private const int OriginalId = 16, TemporaryId = 32, ErrorSize = 48, ErrorText = 52;
        private readonly object gate = new object();
        private readonly Stopwatch beat = new Stopwatch();
        private Process child;
        private Link link;
        private Guid original, temporary;
        private bool disposed;

        // The parent sends only bounded frequencies, confirmation and stop signals.
        // Plan IDs travel exclusively from the child to the parent.
        private sealed class Link : IDisposable
        {
            private readonly List<IDisposable> handles = new List<IDisposable>();
            internal readonly MemoryMappedViewAccessor Data;
            internal readonly EventWaitHandle Request, Ack, Published, Stop;

            internal Link(Guid nonce, bool create)
            {
                string name = @"Local\DynabookFan.Silent." + nonce.ToString("N");
                try
                {
                    var map = create ? MemoryMappedFile.CreateNew(name, 4096) :
                        MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
                    handles.Add(map);
                    Data = map.CreateViewAccessor(0, 4096, MemoryMappedFileAccess.ReadWrite);
                    handles.Add(Data);
                    Request = Open(name + ".request", create, EventResetMode.AutoReset);
                    Ack = Open(name + ".ack", create, EventResetMode.AutoReset);
                    Published = Open(name + ".published", create, EventResetMode.ManualReset);
                    Stop = Open(name + ".stop", create, EventResetMode.ManualReset);
                }
                catch { Dispose(); throw; }
            }

            private EventWaitHandle Open(string name, bool create, EventResetMode mode)
            {
                bool fresh = true;
                var handle = create ? new EventWaitHandle(false, mode, name, out fresh) :
                    EventWaitHandle.OpenExisting(name);
                handles.Add(handle);
                if (!fresh) throw new InvalidOperationException("Silent watchdog event collision.");
                return handle;
            }

            internal Guid ReadId(int offset)
            {
                var bytes = new byte[16];
                Data.ReadArray(offset, bytes, 0, bytes.Length);
                return new Guid(bytes);
            }

            internal void Report(string message)
            {
                byte[] bytes = Encoding.UTF8.GetBytes(message);
                int count = Math.Min(bytes.Length, 4000);
                Data.WriteArray(ErrorText, bytes, 0, count);
                Data.Write(ErrorSize, count);
            }

            internal string Error()
            {
                int count = Data.ReadInt32(ErrorSize);
                if (count < 1 || count > 4000) return "Silent watchdog stopped unexpectedly.";
                var bytes = new byte[count];
                Data.ReadArray(ErrorText, bytes, 0, count);
                return Encoding.UTF8.GetString(bytes);
            }

            public void Dispose()
            {
                for (int i = handles.Count - 1; i >= 0; --i) handles[i].Dispose();
                handles.Clear();
            }
        }

        private static void Validate(int mhz)
        {
            if (mhz < 800 || mhz > 3000 || mhz % 100 != 0)
                throw new ArgumentOutOfRangeException("mhz", "Expected 800–3000 MHz in 100 MHz steps.");
        }

        private void Start()
        {
            Guid nonce = Guid.NewGuid();
            link = new Link(nonce, true);
            using (var me = Process.GetCurrentProcess())
            {
                var start = new ProcessStartInfo
                {
                    FileName = me.MainModule.FileName,
                    Arguments = "--silent-watch " + me.Id.ToString(CultureInfo.InvariantCulture),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                start.EnvironmentVariables[SessionKey] = nonce.ToString("N");
                child = Process.Start(start);
                if (child == null) throw new InvalidOperationException("Silent watchdog could not start.");
            }
        }

        private void WaitFor(EventWaitHandle signal)
        {
            while (!signal.WaitOne(100))
            {
                if (child.HasExited) throw new InvalidOperationException(link.Error());
                if (beat.ElapsedMilliseconds >= TimeoutMs)
                    throw new TimeoutException("Silent watchdog did not respond.");
            }
            if (child.HasExited) throw new InvalidOperationException(link.Error());
            if (beat.ElapsedMilliseconds >= TimeoutMs) throw new TimeoutException("Silent selection expired.");
        }

        private void CacheIds()
        {
            if (link.Data.ReadInt32(ChildPid) != child.Id)
                throw new InvalidOperationException("Unexpected Silent watchdog identity.");
            Guid first = link.ReadId(OriginalId), second = link.ReadId(TemporaryId);
            if (first == Guid.Empty || second == Guid.Empty || first == second)
                throw new InvalidOperationException("Invalid Silent plan identities.");
            original = first;
            temporary = second;
        }

        internal int Apply(int mhz)
        {
            lock (gate)
            {
                if (disposed) throw new ObjectDisposedException("SilentGuard");
                try
                {
                    Validate(mhz);
                    bool first = child == null;
                    if (first) Start();
                    if (child.HasExited) throw new InvalidOperationException(link.Error());
                    if (beat.ElapsedMilliseconds >= TimeoutMs) throw new TimeoutException("Silent selection expired.");
                    beat.Restart();
                    link.Data.Write(Requested, mhz);
                    link.Request.Set();
                    if (first)
                    {
                        WaitFor(link.Published);
                        CacheIds();
                        // The child may activate the copy only after the parent can rescue it.
                        link.Request.Set();
                    }
                    WaitFor(link.Ack);
                    int result = link.Data.ReadInt32(Effective);
                    if (result <= 0 || result > mhz)
                        throw new InvalidOperationException("Unexpected Silent frequency readback.");
                    return result;
                }
                catch (Exception failure)
                {
                    string detail;
                    try { detail = Finish(); }
                    catch (Exception recovery)
                    {
                        throw new AggregateException("Silent mode failed and restoration is unverified.", failure, recovery);
                    }
                    if (detail != null) throw new InvalidOperationException(detail, failure);
                    throw;
                }
            }
        }

        private string Finish()
        {
            if (disposed) return null;
            disposed = true;
            try
            {
                if (child == null) return null;
                link.Stop.Set();
                if (!child.WaitForExit(5000))
                    throw new TimeoutException("Silent watchdog still running. Power plan restoration is unverified.");
                // Never race a live owner. A child can die after publishing but before activation.
                bool clean = link.Data.ReadInt32(Restored) == 1;
                if (!clean && link.Published.WaitOne(0))
                {
                    if (temporary == Guid.Empty) CacheIds();
                    PowerCopy.Recover(original, temporary);
                }
                return clean && child.ExitCode == 0 ? null : link.Error();
            }
            finally
            {
                if (child != null) child.Dispose();
                if (link != null) link.Dispose();
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                string error = Finish();
                if (error != null) throw new InvalidOperationException(error);
            }
        }

        private static bool IsParent(Process parent)
        {
            using (var me = Process.GetCurrentProcess())
            using (var info = new ManagementObject("Win32_Process.Handle='" +
                me.Id.ToString(CultureInfo.InvariantCulture) + "'"))
            {
                info.Get();
                return !parent.HasExited && parent.Id != me.Id && parent.SessionId == me.SessionId
                    && parent.Id == Convert.ToInt32(info["ParentProcessId"]) && parent.StartTime <= me.StartTime
                    && String.Equals(parent.MainModule.FileName, me.MainModule.FileName, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static int Run(string[] args)
        {
            int pid;
            Guid nonce;
            if (args == null || args.Length != 2 || args[0] != "--silent-watch" ||
                !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out pid) || pid <= 0 ||
                !Guid.TryParseExact(Environment.GetEnvironmentVariable(SessionKey), "N", out nonce) || nonce == Guid.Empty)
                return 2;
            Environment.SetEnvironmentVariable(SessionKey, null);
            try
            {
                using (var channel = new Link(nonce, false))
                {
                    try
                    {
                        using (var parent = Process.GetProcessById(pid))
                        using (var lease = new Mutex(false, LeaseName))
                        {
                            if (!IsParent(parent)) throw new InvalidOperationException("Invalid Silent watchdog parent.");
                            try
                            {
                                if (!lease.WaitOne(2500)) throw new InvalidOperationException("Silent power plan is busy.");
                            }
                            catch (AbandonedMutexException) { }
                            try { return Supervise(parent, channel); }
                            finally { lease.ReleaseMutex(); }
                        }
                    }
                    catch (Exception ex) { channel.Report(ex.Message); return 3; }
                }
            }
            catch (Exception) { return 4; }
        }

        private static bool Active(Process owner, Link channel, Stopwatch age)
        {
            if (channel.Stop.WaitOne(0) || owner.HasExited) return false;
            if (age.ElapsedMilliseconds >= TimeoutMs) throw new TimeoutException("Silent heartbeat expired.");
            return true;
        }

        private static bool Next(Process owner, Link channel, Stopwatch age)
        {
            while (Active(owner, channel, age))
                if (channel.Request.WaitOne(100)) return Active(owner, channel, age);
            return false;
        }

        private static int Supervise(Process owner, Link channel)
        {
            PowerCopy plan = null;
            var age = Stopwatch.StartNew();
            try
            {
                while (Next(owner, channel, age))
                {
                    age.Restart();
                    int mhz = channel.Data.ReadInt32(Requested);
                    Validate(mhz);
                    if (plan == null)
                    {
                        plan = new PowerCopy();
                        using (var me = Process.GetCurrentProcess()) channel.Data.Write(ChildPid, me.Id);
                        channel.Data.WriteArray(OriginalId, plan.Original.ToByteArray(), 0, 16);
                        channel.Data.WriteArray(TemporaryId, plan.Temporary.ToByteArray(), 0, 16);
                        channel.Published.Set();
                        if (!Next(owner, channel, age)) break;
                    }
                    if (!Active(owner, channel, age)) break;
                    int result = plan.Apply(mhz);
                    if (!Active(owner, channel, age)) break;
                    channel.Data.Write(Effective, result);
                    channel.Ack.Set();
                }
                return 0;
            }
            finally
            {
                if (plan != null) plan.Dispose();
                channel.Data.Write(Restored, 1);
            }
        }
    }
}
