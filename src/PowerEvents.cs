using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace DynabookFan
{
    // Opt in to suspend/resume delivery even on Modern Standby, including --tray launches.
    internal sealed class PowerEvents : IDisposable
    {
        private readonly PowerModeChangedEventHandler handler;
        private readonly HwndSource source;
        private IntPtr subscription;

        internal PowerEvents(Window window, PowerModeChangedEventHandler handler)
        {
            this.handler = handler;
            IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
            source = HwndSource.FromHwnd(hwnd);
            subscription = RegisterSuspendResumeNotification(hwnd, 0); // DEVICE_NOTIFY_WINDOW_HANDLE
            if (subscription != IntPtr.Zero) source.AddHook(Receive);
            else SystemEvents.PowerModeChanged += handler;
        }

        internal bool Registered { get { return subscription != IntPtr.Zero; } }

        private IntPtr Receive(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x0218) // WM_POWERBROADCAST
            {
                switch (wParam.ToInt32())
                {
                    case 4: // PBT_APMSUSPEND
                        handler(this, new PowerModeChangedEventArgs(PowerModes.Suspend));
                        break;
                    case 18: // PBT_APMRESUMEAUTOMATIC
                    case 7:  // PBT_APMRESUMESUSPEND
                        handler(this, new PowerModeChangedEventArgs(PowerModes.Resume));
                        break;
                }
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            if (subscription == IntPtr.Zero) SystemEvents.PowerModeChanged -= handler;
            else
            {
                if (!source.IsDisposed) source.RemoveHook(Receive);
                UnregisterSuspendResumeNotification(subscription);
                subscription = IntPtr.Zero;
            }
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr RegisterSuspendResumeNotification(IntPtr recipient, uint flags);
        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool UnregisterSuspendResumeNotification(IntPtr handle);
    }
}
