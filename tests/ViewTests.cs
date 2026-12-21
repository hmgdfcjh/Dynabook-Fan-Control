using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DynabookFan
{
    internal static class ViewTests
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
        private static extern int GetWindowLong(IntPtr handle, int index);

        private static void CheckPinned(Window view)
        {
            const int ExtendedWindowStyle = -20, Topmost = 0x00000008;
            IntPtr handle = new WindowInteropHelper(view).Handle;
            Check(view.IsVisible && view.Topmost && handle != IntPtr.Zero &&
                (GetWindowLong(handle, ExtendedWindowStyle) & Topmost) != 0, "Panel lost topmost window style");
        }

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
            var session = new Session(true);
            var panel = new PanelWindow(session);
            var view = app.MainWindow = panel.Window;
            view.Opacity = 0;
            view.ShowActivated = false;
            Check(((UniformGrid)view.FindName("Modes")).Children.Count == 3, "Profile count");
            Check(view.Left + view.Width <= SystemParameters.WorkArea.Right &&
                  view.Top + view.Height <= SystemParameters.WorkArea.Bottom, "Panel covers taskbar");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset);
            var wake = Program.Listen(signal, panel);
            int phase = 0, beforeSleep = -1;
            var deadline = DateTime.UtcNow.AddSeconds(20);
            timer.Tick += delegate
            {
                if (phase == 0 && Active(view, "M1"))
                {
                    Check(!view.IsVisible, "Tray startup showed the window");
                    Check(panel.TrayActive, "Confirmed mode missing the active tray icon");
                    Console.WriteLine("Native power subscription: " + panel.PowerRegistered);
                    signal.Set();
                    phase++;
                }
                else if (phase == 1 && view.IsVisible)
                {
                    CheckPinned(view);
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
                    CheckPinned(view);
                    view.Close();
                    Check(!view.IsVisible && Active(view, "M3"), "Close did not keep Boost in the tray");
                    panel.Reveal();
                    Press(view, "M1");
                    phase++;
                }
                else if (phase == 4 && Active(view, "M1"))
                {
                    CheckPinned(view);
                    Press(view, "M2");
                    Press(view, "M1");
                    Press(view, "M3");
                    phase++;
                }
                else if (phase == 5 && Active(view, "M3"))
                {
                    Check(!Active(view, "M1") && !Active(view, "M2") &&
                        ((ProgressBar)view.FindName("Bar0")).Value > 7500, "Rapid switches lost the final request");
                    beforeSleep = session.Generation;
                    panel.OnPower(panel, new PowerModeChangedEventArgs(PowerModes.Suspend));
                    Check(!panel.TrayActive, "Suspension kept a colored tray icon");
                    phase++;
                }
                else if (phase == 6 && !panel.Releasing && !((Button)view.FindName("M3")).IsEnabled)
                {
                    Check(session.Generation != beforeSleep && session.Poll(session.Generation, Mode.Silent) == null,
                        "Paused session accepted a sample");
                    Check(!Active(view, "M3") && ((ProgressBar)view.FindName("Bar0")).Value == 0,
                        "Suspension left stale readings");
                    panel.OnPower(panel, new PowerModeChangedEventArgs(PowerModes.Resume));
                    int generation = session.Generation;
                    panel.OnPower(panel, new PowerModeChangedEventArgs(PowerModes.Resume));
                    Check(session.Generation == generation && !panel.TrayActive,
                        "Duplicate resume reset the session or exposed an unconfirmed profile");
                    phase++;
                }
                else if (phase == 7 && Active(view, "M3"))
                {
                    Check(panel.TrayActive && ((Button)view.FindName("M3")).IsEnabled &&
                        session.Poll(beforeSleep, Mode.Silent) == null,
                        "Resume accepted work from the previous generation");
                    Press(view, "M1");
                    phase++;
                }
                else if (phase == 8 && Active(view, "M1"))
                {
                    Check(((ProgressBar)view.FindName("Bar0")).Value < 4000, "Missing quiet sample after resume");
                    panel.AfterPollFailure(new TransientSampleException("RAPL"));
                    Check(!panel.TrayActive && !Active(view, "M1") &&
                        ((ProgressBar)view.FindName("Bar0")).Value == 0 &&
                        ((TextBlock)view.FindName("Heading")).Text.Contains("1/3"),
                        "An interrupted sample left stale state or failed to schedule recovery");
                    phase++;
                }
                else if (phase == 9 && Active(view, "M1"))
                {
                    Check(panel.TrayActive, "Normal polling did not recover automatically");
                    panel.AfterPollFailure(new SilentPlanChangedException());
                    Check(!panel.TrayActive && !Active(view, "M1"), "Failure kept an active tray icon");
                    panel.OnPower(panel, new PowerModeChangedEventArgs(PowerModes.Suspend));
                    panel.OnPower(panel, new PowerModeChangedEventArgs(PowerModes.Resume));
                    phase++;
                }
                else if (phase == 10 && !panel.Releasing)
                {
                    Check(!panel.TrayActive && ((TextBlock)view.FindName("Heading")).Text.Contains("控制已停"),
                        "Resume cleared a permanent stop");
                    Press(view, "M1");
                    phase++;
                }
                else if (phase == 11 && Active(view, "M1"))
                {
                    Check(panel.TrayActive, "Successful manual retry left a gray tray icon");
                    phase++;
                    timer.Stop();
                    panel.Exit();
                }
                if (DateTime.UtcNow > deadline) { timer.Stop(); panel.Exit(); }
            };
            app.Startup += delegate { panel.Start(true); timer.Start(); };
            try { app.Run(); }
            finally { wake.Unregister(null); signal.Dispose(); }
            Check(phase == 12, "Tray loop failed at phase " + phase);
            Check(session.Poll(session.Generation, Mode.Boost) == null, "Exit left the session active");
        }
    }
}
