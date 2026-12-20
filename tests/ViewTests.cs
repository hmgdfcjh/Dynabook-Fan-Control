using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DynabookFan
{
    internal static class ViewTests
    {
        private static void Check(bool ok, string why)
        {
            if (!ok) throw new Exception(why);
        }

        private static void Press(Window window, string name)
        {
            ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        private static bool Active(Window window, string name)
        {
            return AutomationProperties.GetItemStatus((Button)window.FindName(name)) == "已启用";
        }

        private static void Preview(Window window, string path)
        {
            var root = (FrameworkElement)window.Content;
            root.UpdateLayout();
            var png = new PngBitmapEncoder();
            var image = new RenderTargetBitmap((int)Math.Ceiling(window.Width * 1.25),
                (int)Math.Ceiling(window.Height * 1.25), 120, 120, PixelFormats.Pbgra32);
            image.Render(root);
            png.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) png.Save(file);
        }

        internal static void Run(string[] args)
        {
            foreach (object bad in new object[] { null, "Original", "Manual", "Invalid", "3", 3, "Silent" })
                Check(Profiles.Decode(bad) == Mode.Silent, "Invalid profile did not default to Silent");
            Check(Profiles.Decode("Enhanced") == Mode.Enhanced && Profiles.Decode("Boost") == Mode.Boost,
                "Profile round trip");

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var panel = new PanelWindow(new Session(true));
            var view = app.MainWindow = panel.Window;
            view.Opacity = 0;
            view.ShowActivated = false;
            Check(((UniformGrid)view.FindName("Modes")).Children.Count == 3, "Profile count");
            Check(view.Left + view.Width <= SystemParameters.WorkArea.Right &&
                  view.Top + view.Height <= SystemParameters.WorkArea.Bottom, "Panel covers taskbar");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset);
            var wake = Program.Listen(signal, panel);
            int phase = 0;
            var deadline = DateTime.UtcNow.AddSeconds(12);
            timer.Tick += delegate
            {
                if (phase == 0 && Active(view, "M1"))
                {
                    Check(!view.IsVisible, "Tray startup showed the window");
                    signal.Set();
                    phase++;
                }
                else if (phase == 1 && view.IsVisible)
                {
                    view.UpdateLayout();
                    for (int i = 0; i < 3; ++i)
                    {
                        var bar = (ProgressBar)view.FindName("Bar" + i);
                        Check(bar.Value > 0 && bar.Value < bar.Maximum, "Gauge has no value");
                        var fill = (Border)bar.Template.FindName("PART_Indicator", bar);
                        Check(Math.Abs(fill.ActualWidth - bar.ActualWidth * bar.Value / bar.Maximum) < 2,
                            "Gauge fill width");
                    }
                    if (args.Length > 0) Preview(view, args[0]);
                    Press(view, "M2");
                    phase++;
                }
                else if (phase == 2 && Active(view, "M2"))
                {
                    Press(view, "Dismiss");
                    Check(!view.IsVisible && Active(view, "M2"), "Dismiss lost the current profile");
                    signal.Set();
                    Press(view, "M3");
                    phase++;
                }
                else if (phase == 3 && view.IsVisible && Active(view, "M3"))
                {
                    view.Close();
                    Check(!view.IsVisible && Active(view, "M3"), "Close did not keep Boost in the tray");
                    panel.Reveal();
                    Press(view, "M1");
                    phase++;
                }
                else if (phase == 4 && Active(view, "M1"))
                {
                    Check(view.IsVisible, "Could not reopen the panel");
                    phase++;
                    timer.Stop();
                    panel.Exit();
                }
                if (DateTime.UtcNow > deadline) { timer.Stop(); panel.Exit(); }
            };
            app.Startup += delegate { panel.Start(true); timer.Start(); };
            try { app.Run(); }
            finally { wake.Unregister(null); signal.Dispose(); }
            Check(phase == 5, "Tray loop failed at phase " + phase);
        }
    }
}
