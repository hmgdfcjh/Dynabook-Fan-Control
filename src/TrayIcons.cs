using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DynabookFan
{
    // Both handles outlive the NotifyIcon. Polling only selects a cached icon.
    internal sealed class TrayIcons : IDisposable
    {
        internal readonly Icon Active;
        internal readonly Icon Inactive;
        private bool disposed;

        internal TrayIcons()
        {
            // Keep the shell-selected resolution of the multi-size application icon.
            Active = Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
            if (Active == null) throw new InvalidOperationException("Missing fan icon.");
            try { Inactive = Grayscale(Active); }
            catch { Active.Dispose(); throw; }
        }

        internal Icon For(bool active)
        {
            if (disposed) throw new ObjectDisposedException("TrayIcons");
            return active ? Active : Inactive;
        }

        private static Icon Grayscale(Icon source)
        {
            using (var image = source.ToBitmap())
            {
                for (int y = 0; y < image.Height; ++y)
                for (int x = 0; x < image.Width; ++x)
                {
                    Color color = image.GetPixel(x, y);
                    int gray = (30 * color.R + 59 * color.G + 11 * color.B) / 100;
                    image.SetPixel(x, y, Color.FromArgb(color.A, gray, gray, gray));
                }

                // FromHandle borrows the HICON. Clone it before releasing the original.
                IntPtr handle = image.GetHicon();
                try
                {
                    using (var borrowed = Icon.FromHandle(handle))
                        return (Icon)borrowed.Clone();
                }
                finally { DestroyIcon(handle); }
            }
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern bool DestroyIcon(IntPtr handle);

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Inactive.Dispose();
            Active.Dispose();
        }
    }
}
