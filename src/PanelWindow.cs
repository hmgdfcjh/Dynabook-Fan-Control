using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace DynabookFan
{
    internal sealed class PanelWindow
    {
        internal readonly Window Window;
        private readonly Session worker;
        private readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        private static readonly Mode[] Modes = { Mode.Silent, Mode.Enhanced, Mode.Boost };
        private static readonly Brush Accent = Ink("#48E0C2"), Dark = Ink("#0B322F"),
            Normal = Ink("#29333F"), Light = Ink("#DFE7F0"), Warning = Ink("#FF958B");
        private readonly Button[] buttons = new Button[3];
        private readonly ProgressBar[] bars = new ProgressBar[3];
        private readonly TextBlock heading;
        private Forms.NotifyIcon tray;
        private Forms.ContextMenuStrip menu;
        private System.Drawing.Icon icon;
        private Mode requested, remembered;
        private bool busy, suspended, stopped, closing;
        private int change, appliedChange;
        private Reading last;

        private T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
        private static Brush Ink(string hex)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(hex);
            brush.Freeze();
            return brush;
        }

        private static string Name(Mode mode)
        {
            return mode == Mode.Silent ? "静音" : mode == Mode.Enhanced ? "增强" : "Boost";
        }

        internal PanelWindow(Session session)
        {
            worker = session;
            remembered = requested = worker.Demo ? Mode.Silent : Profiles.Load();
            using (Stream stream = typeof(PanelWindow).Assembly.GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(stream);
            heading = Get<TextBlock>("Heading");
            for (int i = 0; i < Modes.Length; i++)
            {
                var mode = Modes[i];
                buttons[i] = Get<Button>("M" + (i + 1));
                buttons[i].Click += delegate { Request(mode); };
                bars[i] = Get<ProgressBar>("Bar" + i);
            }
            Get<Grid>("Drag").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.LeftButton == MouseButtonState.Pressed) Window.DragMove();
            };
            Get<Button>("Dismiss").Click += delegate { Window.Hide(); };
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (closing) return;
                e.Cancel = true;
                Window.Hide();
            };
            Window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Window.Hide(); }
            };
            timer.Tick += delegate { Poll(); };
            Position();
            Render();
        }

        private void Position()
        {
            Rect area = SystemParameters.WorkArea;
            Window.Left = Math.Max(area.Left, area.Right - Window.Width - 16);
            Window.Top = Math.Max(area.Top, area.Bottom - Window.Height - 12);
        }

        internal void Reveal()
        {
            if (closing) return;
            if (!Window.IsVisible)
            {
                Position();
                Window.Show();
            }
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            if (Window.ShowActivated) Window.Activate();
        }

        internal void Start(bool inTray)
        {
            icon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
            menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示窗口", null, delegate { Dispatch(Reveal); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出并恢复原厂", null, delegate { Dispatch(Exit); });
            tray = new Forms.NotifyIcon { Icon = icon, Text = "Fan Control", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) Dispatch(Reveal);
            };
            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.DisplaySettingsChanged += OnDisplay;
            Application.Current.SessionEnding += OnEnding;
            if (!inTray) Reveal();
            timer.Start();
            Poll();
        }

        internal void Dispatch(Action action)
        {
            if (!Window.Dispatcher.HasShutdownStarted)
                Window.Dispatcher.BeginInvoke(new Action(delegate { if (!closing) action(); }));
        }

        private void OnDisplay(object sender, EventArgs e) { Dispatch(Position); }

        private void Request(Mode mode)
        {
            if (closing || suspended) return;
            if (!stopped && mode == requested) return;
            requested = mode;
            change++;
            stopped = false;
            try { Render(); }
            catch (Exception error) { StopAfterUiError(error); return; }
            Poll();
        }

        private async void Poll()
        {
            if (busy || closing || suspended || stopped) return;
            busy = true;
            int version = change, generation = worker.Generation;
            Mode mode = requested;
            try
            {
                Reading data;
                try { data = await Task.Run(() => worker.Poll(generation, mode)); }
                catch (Exception error)
                {
                    if (closing) return;
                    bool sameGeneration = generation == worker.Generation;
                    if (!sameGeneration && error is OperationCanceledException) return;
                    // Only a superseded sample with a clean release may yield to the new profile.
                    if (sameGeneration && version != change && error is TransientSampleException) return;
                    Fail(error);
                    return;
                }
                if (data == null || closing || generation != worker.Generation || version != change) return;
                last = data;
                appliedChange = version;
                if (remembered != data.Mode)
                {
                    remembered = data.Mode;
                    if (!worker.Demo)
                    {
                        try { Profiles.Save(data.Mode); }
                        catch (Exception)
                        {
                            tray.ShowBalloonTip(5000, "Fan Control", "当前档位已生效，但未能保存启动偏好。", Forms.ToolTipIcon.Warning);
                        }
                    }
                }
                Render();
            }
            catch (Exception error)
            {
                if (!closing) StopAfterUiError(error);
            }
            finally
            {
                busy = false;
                if (version != change && !closing && !stopped && !suspended) Poll();
            }
        }

        private void StopAfterUiError(Exception error)
        {
            // The worker may already have applied a profile before displaying it failed.
            try { worker.Pause(); }
            catch (Exception recovery)
            {
                error = new AggregateException("无法确认恢复状态。", error, recovery);
            }
            finally { if (!suspended) worker.Resume(); }
            Fail(error);
        }

        private void Fail(Exception error)
        {
            stopped = true;
            last = null;
            Render();
            heading.ToolTip = "请检查风扇和电源方案。\n" + error.Message;
            if (tray != null)
            {
                tray.Text = "Fan Control · 控制已停";
                tray.ShowBalloonTip(6000, "Fan Control", "控制已停，请检查风扇和电源方案。\n" + error.Message, Forms.ToolTipIcon.Error);
            }
        }

        private void Render()
        {
            heading.Text = stopped ? "控制已停 · 点击档位重试" : worker.Demo ? "Fan Control  ·  模拟" : "Fan Control";
            heading.Foreground = stopped ? Warning : Light;
            if (!stopped) heading.ToolTip = null;
            for (int i = 0; i < Modes.Length; ++i)
            {
                bool selected = !stopped && requested == Modes[i];
                bool active = selected && last != null && last.Mode == requested && appliedChange == change;
                buttons[i].Background = active ? Accent : Normal;
                buttons[i].Foreground = active ? Dark : Light;
                buttons[i].BorderBrush = selected && !active ? Accent : Brushes.Transparent;
                buttons[i].IsEnabled = !suspended;
                System.Windows.Automation.AutomationProperties.SetItemStatus(buttons[i],
                    active ? "已启用" : selected ? "切换中" : "");
            }

            bool valid = last != null && last.Fans.HasRpm;
            int first = valid ? last.Fans.Rpm0 : 0, second = valid ? last.Fans.Rpm1 : 0;
            Get<TextBlock>("Rpm0").Text = valid ? first.ToString("N0") : "—";
            Get<TextBlock>("Rpm1").Text = valid ? second.ToString("N0") : "—";
            Get<TextBlock>("Temp").Text = last == null ? "—" : last.Metrics.Temp.ToString("F1");
            bars[0].Value = first;
            bars[1].Value = second;
            bars[2].Value = last == null ? 0 : last.Metrics.Temp;
            if (last == null) return;

            string status = Name(last.Mode);
            if (last.Mode == Mode.Silent)
                status += last.Fans.Demand0 > 0 ? " · 高温保护" : " · " + last.CapMHz + " MHz";
            heading.ToolTip = status + " · " + last.Metrics.Watts.ToString("F1") + " W";
            if (tray != null)
                tray.Text = (worker.Demo ? "模拟 · " : "") + status + "\n" +
                    (valid ? first + " / " + second + " RPM" : "— / — RPM") +
                    " · " + last.Metrics.Temp.ToString("F1") + " °C";
        }

        internal void OnPower(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.StatusChange) return;
            if (e.Mode == PowerModes.Suspend)
            {
                Exception failure = null;
                try { worker.Pause(); } catch (Exception ex) { failure = ex; }
                Dispatch(delegate
                {
                    suspended = true;
                    last = null;
                    if (failure == null) Render(); else Fail(failure);
                });
            }
            else if (e.Mode == PowerModes.Resume)
            {
                Dispatch(delegate
                {
                    suspended = false;
                    try { worker.Pause(); }
                    catch (Exception error) { worker.Resume(); Fail(error); return; }
                    worker.Resume();
                    change++;
                    last = null;
                    try { Render(); }
                    catch (Exception error) { StopAfterUiError(error); return; }
                    Poll();
                });
            }
        }

        private void OnEnding(object sender, SessionEndingCancelEventArgs e) { Finish(); }

        internal void Exit()
        {
            Finish();
            var app = Application.Current;
            if (app != null) app.Shutdown();
        }

        internal void Finish()
        {
            if (closing) return;
            closing = true;
            Exception failure = null;
            try { worker.Pause(); } catch (Exception error) { failure = error; }
            timer.Stop();
            SystemEvents.PowerModeChanged -= OnPower;
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            var app = Application.Current;
            if (app != null) app.SessionEnding -= OnEnding;
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (menu != null) menu.Dispose();
            if (icon != null) icon.Dispose();
            if (failure != null)
            {
                MessageBox.Show("无法确认恢复状态，请检查风扇和 Windows 电源方案。\n" + failure.Message, "Fan Control",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
