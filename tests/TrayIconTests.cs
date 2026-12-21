using System;
using System.Drawing;

namespace DynabookFan
{
    internal static class TrayIconTests
    {
        internal static void Run()
        {
            var icons = new TrayIcons();
            using (icons)
            {
                for (int i = 0; i < 1000; ++i)
                    if (!ReferenceEquals(icons.For(i % 2 == 0), i % 2 == 0 ? icons.Active : icons.Inactive))
                        throw new Exception("Tray status selected the wrong icon or allocated a new one.");

                using (Bitmap active = icons.Active.ToBitmap())
                using (Bitmap inactive = icons.Inactive.ToBitmap())
                {
                    if (inactive.Size != active.Size) throw new Exception("Tray icon resolution changed.");
                    bool color = false, transparent = false;
                    int darkest = 255, lightest = 0;
                    for (int y = 0; y < active.Height; ++y)
                    for (int x = 0; x < active.Width; ++x)
                    {
                        Color a = active.GetPixel(x, y), b = inactive.GetPixel(x, y);
                        if (a.A != b.A) throw new Exception("Tray icon alpha changed.");
                        if (a.A == 0) transparent = true;
                        if (a.A > 0 && (b.R != b.G || b.G != b.B))
                            throw new Exception("Stopped tray icon is still colored.");
                        if (a.A < 240) continue;
                        color |= a.G - a.R > 60;
                        darkest = Math.Min(darkest, (int)b.R);
                        lightest = Math.Max(lightest, (int)b.R);
                    }
                    if (!color || !transparent || lightest - darkest < 70)
                        throw new Exception("Fan icon lost color, transparency or contrast.");
                }
            }
            icons.Dispose();
            try { icons.For(true); }
            catch (ObjectDisposedException) { return; }
            throw new Exception("A released tray icon was reused.");
        }
    }
}
