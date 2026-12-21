using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DynabookFan
{
    // Owned by the Silent guard process. The original plan is never edited.
    internal sealed class PowerCopy : IDisposable
    {
        private static readonly Guid Processor = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        private static readonly Guid MaxMHz = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100");
        private static readonly Guid Boost = new Guid("be337238-0d82-4146-a960-4f3749d470c7");
        private const string Prefix = "Dynabook Fan Control - Silent (temporary) ";
        private readonly uint[] userMax = new uint[2];
        private int lastMHz;
        private bool applied, disposed;
        public Guid Original { get; private set; }
        public Guid Temporary { get; private set; }

        private static void Check(uint result, string operation)
        {
            if (result != 0)
                throw new Win32Exception((int)result, operation + " (" + result + ")");
        }

        private static Guid Take(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero) throw new InvalidOperationException("No power plan ID.");
            try { return (Guid)Marshal.PtrToStructure(pointer, typeof(Guid)); }
            finally { LocalFree(pointer); }
        }

        internal static Guid Active()
        {
            IntPtr id;
            Check(PowerGetActiveScheme(IntPtr.Zero, out id), "Read power plan");
            return Take(id);
        }

        private static string Label(Guid id) { return Prefix + id.ToString("N").Substring(0, 12); }

        private static string ReadName(Guid plan)
        {
            byte[] name = new byte[4096];
            uint bytes = (uint)name.Length;
            uint rc = PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, name, ref bytes);
            if (rc == 2 || rc == 3 || rc == 1168) return null;
            Check(rc, "Read power plan name");
            return Encoding.Unicode.GetString(name, 0, (int)bytes).TrimEnd('\0');
        }

        internal PowerCopy()
        {
            Guid original = Active();
            Original = original;
            if (original == Guid.Empty || ReadName(original) == Label(original))
                throw new InvalidOperationException("Select your original Windows power plan first.");
            for (int i = 0; i < 2; i++)
                userMax[i] = Read(original, MaxMHz, i);
            IntPtr clone;
            Check(PowerDuplicateScheme(IntPtr.Zero, ref original, out clone), "Copy Windows power plan");
            Guid id = Take(clone);
            if (id == Original || id == Guid.Empty) throw new InvalidOperationException("Power plan duplication failed.");
            Temporary = id;
            try
            {
                byte[] name = Encoding.Unicode.GetBytes(Label(id) + "\0");
                Check(PowerWriteFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, name, (uint)name.Length),
                    "Name temporary power plan");
                if (ReadName(id) != Label(id)) throw new InvalidOperationException("Power plan ownership check failed.");
            }
            catch
            {
                if (Active() != id) PowerDeleteScheme(IntPtr.Zero, ref id);
                throw;
            }
        }

        internal static uint Limited(uint existing, int mhz)
        {
            if (mhz < 800 || mhz > 3000 || mhz % 100 != 0)
                throw new ArgumentOutOfRangeException("mhz");
            return existing == 0 ? (uint)mhz : Math.Min(existing, (uint)mhz);
        }

        internal void VerifyApplied()
        {
            if (disposed || !applied || Active() != Temporary || ReadName(Temporary) != Label(Temporary))
                throw new SilentPlanChangedException();
            for (int i = 0; i < 2; i++)
                if (Read(Temporary, Boost, i) != 0 || Read(Temporary, MaxMHz, i) != Limited(userMax[i], lastMHz))
                    throw new InvalidOperationException("External CPU settings change. Silent stopped.");
        }

        public int Apply(int mhz)
        {
            if (disposed) throw new ObjectDisposedException("PowerCopy");
            Guid id = Temporary, expected = applied ? id : Original;
            if (applied) VerifyApplied();
            else if (Active() != expected || ReadName(id) != Label(id))
                throw new SilentPlanChangedException();
            for (int i = 0; i < 2; i++)
            {
                uint cap = Limited(userMax[i], mhz);
                if (!applied) Write(id, Boost, i, 0);
                if (!applied || mhz != lastMHz) Write(id, MaxMHz, i, cap);
            }
            if (!applied || mhz != lastMHz)
            {
                if (Active() != expected) throw new InvalidOperationException("Windows power plan changed.");
                Check(PowerSetActiveScheme(IntPtr.Zero, ref id), "Activate Silent power plan");
                if (Active() != id) throw new InvalidOperationException("Windows rejected Silent power plan.");
                for (int i = 0; i < 2; ++i)
                    if (Read(id, Boost, i) != 0 || Read(id, MaxMHz, i) != Limited(userMax[i], mhz))
                        throw new InvalidOperationException("CPU limit readback failed.");
                applied = true;
                lastMHz = mhz;
            }
            return EffectiveLimit(userMax[0], userMax[1], mhz, ReadSource);
        }

        internal static int EffectiveLimit(uint acMax, uint dcMax, int mhz, Func<byte> readSource)
        {
            int ac = (int)Limited(acMax, mhz), dc = (int)Limited(dcMax, mhz);
            // Both settings have been checked. A source change often makes no difference.
            if (ac == dc) return ac;
            // An AC transition can briefly report ACLineStatus = 255. Only repeat
            // the source query, never the writes or plan activation above.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    byte source = readSource();
                    if (source == 0) return dc;
                    if (source == 1) return ac;
                    if (source != 255 || attempt >= 2)
                        throw new InvalidOperationException("无法确认供电状态，ACLineStatus=" + source + "。");
                    Diagnostics.Record("供电状态暂时未知，重新读取。");
                }
                catch (Win32Exception error)
                {
                    int code = error.NativeErrorCode;
                    // Device not ready, general device failure, busy, or retry.
                    if (attempt >= 2 || (code != 21 && code != 31 && code != 170 && code != 1237)) throw;
                    Diagnostics.Record("重新读取供电状态，Win32 " + code + "。");
                }
                Thread.Sleep(100);
            }
        }

        private static byte ReadSource()
        {
            LocalPower status;
            if (!GetSystemPowerStatus(out status)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return status.AC;
        }

        public static void Recover(Guid original, Guid temporary)
        {
            if (original == Guid.Empty || temporary == Guid.Empty || temporary == original)
                throw new InvalidOperationException("Invalid temporary plan IDs.");
            string name = ReadName(temporary);
            if (name == null && Active() != temporary) return;
            if (name != Label(temporary)) throw new InvalidOperationException("Temporary plan ownership cannot be confirmed.");
            if (Active() == temporary)
            {
                Check(PowerSetActiveScheme(IntPtr.Zero, ref original), "Restore original Windows power plan");
                if (Active() != original) throw new InvalidOperationException("Original power plan was not restored.");
            }
            // A new plan chosen by the user wins. Never delete an active plan.
            if (Active() == temporary) throw new InvalidOperationException("Temporary plan still active.");
            uint rc = PowerDeleteScheme(IntPtr.Zero, ref temporary);
            if (rc != 2 && rc != 3 && rc != 1168) Check(rc, "Remove temporary power plan");
        }

        public void Dispose()
        {
            if (disposed) return;
            Recover(Original, Temporary);
            disposed = true;
        }

        private static uint Read(Guid plan, Guid setting, int source)
        {
            Guid group = Processor;
            uint value;
            uint rc = source == 0
                ? PowerReadACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out value)
                : PowerReadDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out value);
            Check(rc, "Read CPU setting");
            return value;
        }

        private static void Write(Guid plan, Guid setting, int source, uint value)
        {
            Guid group = Processor;
            uint rc = source == 0
                ? PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, value)
                : PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, value);
            Check(rc, "Write temporary CPU setting");
            if (Read(plan, setting, source) != value) throw new InvalidOperationException("CPU setting not applied.");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LocalPower { public byte AC, Flags, Percent, Saver; public int Remaining, Full; }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemPowerStatus(out LocalPower power);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr value);
        [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr id);
        [DllImport("powrprof.dll")] private static extern uint PowerDuplicateScheme(IntPtr root, ref Guid plan, out IntPtr id);
        [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid plan);
        [DllImport("powrprof.dll")] private static extern uint PowerDeleteScheme(IntPtr root, ref Guid plan);
        [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid plan, IntPtr group, IntPtr key, [Out] byte[] name, ref uint size);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteFriendlyName(IntPtr root, ref Guid plan, IntPtr group, IntPtr key, byte[] name, uint size);
        [DllImport("powrprof.dll")] private static extern uint PowerReadACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid key, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid key, out uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteACValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid key, uint value);
        [DllImport("powrprof.dll")] private static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid plan, ref Guid group, ref Guid key, uint value);
    }
}
