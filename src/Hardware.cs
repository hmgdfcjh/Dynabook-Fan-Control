// Written by OpenAI Codex. See AI_DISCLOSURE.md for provenance.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DynabookFan
{
    // Specific to the validated A010C firmware. No portable/raw EC access.
    public sealed class Hardware : IFans
    {
        private const string TableKey = @"HARDWARE\ACPI\DSDT\TOSHIB\A010C\20240103";
        private const string TableHash =
            "0EA2D5FB8013671FA140C027D0FA83380E6B5B88AFE9CDF79F75C8FCA2A31917";
        private const uint FanGet = 0xFE00, FanSet = 0xFF00;
        private const uint ControlCode = 0x222880, FrameSize = 24;
        private const int MaximumDemand = 81; // Both channels, not the RPM reference.
        private readonly object gate = new object();
        private bool verified;

        public void Verify()
        {
            lock (gate)
            {
                verified = false;
                if (!Environment.Is64BitProcess || Environment.OSVersion.Platform != PlatformID.Win32NT)
                    throw new PlatformNotSupportedException("Windows x64 is required.");

                using (var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS"))
                {
                    if (bios == null || !Equals(bios.GetValue("SystemProductName"), "PORTEGE X30W-J")
                        || !Equals(bios.GetValue("BaseBoardProduct"), "A010C/0000"))
                        throw new PlatformNotSupportedException("Unrecognized computer model or mainboard.");
                }

                using (var key = Registry.LocalMachine.OpenSubKey(TableKey))
                using (var sha = SHA256.Create())
                {
                    byte[] table = key == null ? null : key.GetValue("00000000") as byte[];
                    if (table == null || BitConverter.ToString(sha.ComputeHash(table)).Replace("-", "") != TableHash)
                        throw new PlatformNotSupportedException("ACPI table does not match the tested firmware.");
                }

                using (var search = new ManagementObjectSearcher(
                    "SELECT SMBIOSBIOSVersion, EmbeddedControllerMajorVersion, EmbeddedControllerMinorVersion FROM Win32_BIOS"))
                using (var rows = search.Get())
                {
                    bool known = false;
                    foreach (ManagementBaseObject row in rows)
                    using (row)
                    {
                        known = Equals(row["SMBIOSBIOSVersion"], "Version 7.50")
                            && Convert.ToInt32(row["EmbeddedControllerMajorVersion"]) == 6
                            && Convert.ToInt32(row["EmbeddedControllerMinorVersion"]) == 30;
                        break;
                    }
                    if (!known)
                        throw new PlatformNotSupportedException("Requires BIOS 7.50 and EC 6.30.");
                }

                var target = new StringBuilder(512);
                using (var search = new ManagementObjectSearcher(
                    "SELECT Name FROM Win32_SystemDriver WHERE Name='DVALZ' AND State='Running'"))
                using (var drivers = search.Get())
                {
                    if (drivers.Count != 1 || QueryDosDevice("TVALZ", target, target.Capacity) == 0)
                        throw new DeviceNotReadyException("The original Dynabook DVALZ driver is unavailable.");
                    if (!String.Equals(target.ToString(), @"\Device\DVALZ", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Unexpected DVALZ device path.");
                }
                var driver = FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory, @"drivers\DVALZ.sys"));
                if (driver.FileMajorPart != 4 || driver.FileMinorPart != 3
                    || driver.FileBuildPart != 6 || driver.FilePrivatePart != 0)
                    throw new PlatformNotSupportedException("Requires the tested DVALZ 4.3.6.0 driver.");

                // The watchdog must be able to verify this machine during an active request.
                // Only the owner of a new control session requires both initial demands to be zero.
                if (Snapshot().ThermalMode != 0)
                    throw new InvalidOperationException("Unexpected firmware thermal mode.");
                verified = true;
            }
        }

        private void RequireVerified()
        {
            if (!verified) throw new InvalidOperationException("Hardware verification is required.");
        }

        public Fans Read()
        {
            lock (gate)
            {
                RequireVerified();
                return Snapshot();
            }
        }

        private static Fans Snapshot()
        {
            return new Fans
            {
                Rpm0 = Query(Operation.Rpm, 0), Rpm1 = Query(Operation.Rpm, 1),
                Pwm0 = Query(Operation.Pwm, 0), Pwm1 = Query(Operation.Pwm, 1),
                Demand0 = Query(Operation.Demand, 0), Demand1 = Query(Operation.Demand, 1),
                ThermalMode = Query(Operation.ThermalMode, 0)
            };
        }

        // The controller passes an HCI table code. It is neither a percent nor a PWM byte.
        public void SetLevel(int fan, int code)
        {
            if (fan < 0 || fan > 1) throw new ArgumentOutOfRangeException("fan");
            if (code < 0 || code > 255) throw new ArgumentOutOfRangeException("code");
            lock (gate)
            {
                RequireVerified();
                if (Query(Operation.ThermalMode, 0) != 0)
                    throw new InvalidOperationException("Firmware thermal mode changed.");
                ApplyAndCheck(fan, code);
            }
        }

        private static void ApplyAndCheck(int fan, int code)
        {
            Query(Operation.LevelRequest, fan, code);
            // RHCI can return success even if CNFN did not change the request.
            // The displayed fan level is an aggregate. Read the individual request instead.
            int demand = Query(Operation.Demand, fan);
            if ((code == 0 && demand != 0) || (code != 0 && demand == 0)
                || (code == 255 && demand != MaximumDemand) || demand > MaximumDemand)
                throw new IOException("Fan " + fan + " request failed readback (" + demand + ").");
        }

        // Caller owns a session that started with two zero demands. A zero request
        // returns the channel to that baseline, even when firmware still wants airflow.
        public void Restore()
        {
            lock (gate)
            {
                RequireVerified();
                Exception failure = null;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    failure = null;
                    for (int fan = 0; fan < 2; fan++)
                    {
                        try
                        {
                            if (Query(Operation.Demand, fan) != 0)
                                ApplyAndCheck(fan, 0);
                        }
                        catch (Exception ex)
                        {
                            // Still release the other channel on this pass.
                            failure = ex;
                        }
                    }
                    Thread.Sleep(120);
                    try
                    {
                        int first = Query(Operation.Demand, 0), second = Query(Operation.Demand, 1);
                        if (first == 0 && second == 0 && Query(Operation.ThermalMode, 0) == 0)
                            return;
                    }
                    catch (Exception ex) { failure = ex; }
                }
                throw new IOException("Could not verify factory fan control on both channels.", failure);
            }
        }

        private enum Operation { Rpm, Pwm, Demand, ThermalMode, LevelRequest }

        // A failed write may already have reached the firmware. Only a read
        // that failed at the Win32 transport layer can be repeated, once.
        internal static uint Transfer(bool readOnly, Func<uint> exchange)
        {
            if (!readOnly) return exchange();
            try { return exchange(); }
            catch (Win32Exception error)
            {
                int code = error.NativeErrorCode;
                // Not ready, sharing violation, lock violation, or device busy.
                if (code != 21 && code != 32 && code != 33 && code != 170) throw;
                Diagnostics.Record("DVALZ 读取暂时不可用，重试一次，Win32 " + code + "。");
                Thread.Sleep(75);
                return exchange();
            }
        }

        private static uint Exchange(uint[] input, uint[] response)
        {
            uint size;
            using (var handle = CreateFile(@"\\.\TVALZ", 0x80000000, 1, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                int openError = Marshal.GetLastWin32Error();
                if (handle.IsInvalid) throw new Win32Exception(openError);
                Thread.Sleep(25);
                if (!DeviceIoControl(handle, ControlCode, input, FrameSize, response, FrameSize, out size, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return size;
        }

        // Each exchange is exactly six DWORDs. This is the complete operation allowlist.
        // No parameter can select an arbitrary address or a different write function.
        private static int Query(Operation operation, int fan, int code = 0)
        {
            if (fan < 0 || fan > 1 || code < 0 || code > 255) throw new ArgumentOutOfRangeException();
            uint[] input;
            switch (operation)
            {
                case Operation.Rpm:
                    input = new uint[] { FanGet, 0xA2, (uint)fan, 1, 0, 1 };
                    break;
                case Operation.Pwm:
                    input = new uint[] { FanGet, 0x9A, (uint)fan, 0, 0, 1 };
                    break;
                case Operation.Demand:
                    input = new uint[] { FanGet, 0x4D, 1, fan == 0 ? 0xA200u : 0xAA00u, 0, 0 };
                    break;
                case Operation.ThermalMode:
                    input = new uint[] { FanGet, 0x4D, 0x2001, 0x0F00, 0, 0 };
                    break;
                case Operation.LevelRequest:
                    input = new uint[] { FanSet, 0x04, (uint)((fan << 8) | code), 0, 0, 0 };
                    break;
                default:
                    throw new ArgumentOutOfRangeException("operation");
            }

            uint[] response = null;
            uint size = Transfer(input[0] == FanGet, delegate
            {
                response = new uint[6];
                return Exchange(input, response);
            });
            if (size != FrameSize || response[0] != 0 || response[1] != input[1])
                throw new IOException("Invalid DVALZ reply for " + operation + " (0x" + response[0].ToString("X") + ").");
            switch (operation)
            {
                case Operation.Rpm:
                    if ((response[3] & 0xFFFF) != (fan == 0 ? 7500u : 8100u) || response[2] >= 65535)
                        throw new IOException("Unexpected fan RPM reference or invalid tachometer.");
                    return (int)response[2];
                case Operation.Pwm:
                    if (response[2] > 255) throw new IOException("Invalid PWM reading.");
                    return (int)response[2];
                case Operation.Demand:
                case Operation.ThermalMode:
                    if (response[3] != (input[3] >> 8) || response[4] > 255)
                        throw new IOException("Unexpected firmware status field.");
                    return (int)response[4];
                case Operation.LevelRequest:
                    return 0;
                default:
                    throw new ArgumentOutOfRangeException("operation");
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint QueryDosDevice(string name, StringBuilder path, int capacity);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle, uint ioctl,
            [In] uint[] input, uint inputSize, [Out] uint[] output, uint outputSize,
            out uint returned, IntPtr overlapped);
    }
}
