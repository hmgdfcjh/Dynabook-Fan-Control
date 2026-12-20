using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DynabookFan
{
    internal static class ViewTests
    {
        private static void Press(Window view, string name)
        {
            ((Button)view.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        internal static void Run(string[] args)
        {
            var app = new Application();
            var panel = new PanelWindow(new Session(true));
            var view = panel.Window;
            var root = (FrameworkElement)view.Content;
            root.Measure(new Size(828, 747));
            root.Arrange(new Rect(0, 0, 828, 747));
            panel.PrimeDemo();
            root.UpdateLayout();
            if (((Canvas)view.FindName("Graph")).Children.Count < 9)
                throw new Exception("No history plot");
            Press(view, "M4");
            var left = (Slider)view.FindName("Slider0");
            var right = (Slider)view.FindName("Slider1");
            left.Value = 83;
            if (right.Value != 83 || right.IsEnabled) throw new Exception("Fans did not link");
            ((CheckBox)view.FindName("Link")).IsChecked = false;
            right.Value = 64;
            if (!right.IsEnabled || left.Value != 83) throw new Exception("Independent targets failed");
            Press(view, "Lang");
            if ((string)((Button)view.FindName("Apply")).Content != "Apply") throw new Exception("Language switch");
            if (args.Length < 2 || args[1] != "en") Press(view, "Lang");
            root.UpdateLayout();
            if (args.Length > 0)
            {
                var image = new RenderTargetBitmap(828, 747, 96, 96, PixelFormats.Pbgra32);
                var drawing = new DrawingVisual();
                using (var dc = drawing.RenderOpen())
                {
                    dc.DrawRectangle(view.Background, null, new Rect(0, 0, 828, 747));
                    dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.Fill }, null,
                        new Rect(22, 17, root.ActualWidth, root.ActualHeight - 29));
                }
                image.Render(drawing);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                using (var file = File.Create(args[0])) png.Save(file);
            }
            // Exercise the actual dispatcher, timer, profile buttons, tray hide and close path.
            // The window is never visible and the session has no hardware adapter.
            view.Opacity = 0;
            view.ShowInTaskbar = false;
            bool en = (string)((Button)view.FindName("Apply")).Content == "Apply";
            int phase = 0;
            var steps = new[] { "Boost", en ? "Manual" : "手动", en ? "Silent" : "静音", en ? "Original" : "原厂" };
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            var deadline = DateTime.UtcNow.AddSeconds(15);
            timer.Tick += delegate
            {
                if (phase == 0) { Press(view, "M3"); phase++; }
                else if (((TextBlock)view.FindName("Active")).Text.EndsWith(steps[phase - 1]))
                {
                    if (phase == 1) { Press(view, "M4"); Press(view, "Apply"); }
                    if (phase == 2) Press(view, "M1");
                    if (phase == 3)
                    {
                        if (!((TextBlock)view.FindName("Status")).Text.Contains("MHz"))
                            throw new Exception("Missing Silent CPU limit");
                        Press(view, "Reset");
                    }
                    if (phase == 4)
                    {
                        view.WindowState = WindowState.Minimized;
                        timer.Stop();
                        view.Close();
                    }
                    phase++;
                }
                if (DateTime.UtcNow > deadline) { timer.Stop(); view.Close(); }
            };
            timer.Start();
            app.Run(view);
            if (phase != 5) throw new Exception("Demo control loop failed at phase " + phase);
        }
    }
}
