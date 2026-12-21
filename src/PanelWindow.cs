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
        private TrayIcons icons;
        private PowerEvents powerEvents;
        private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly WakeCycle wake = new WakeCycle();
        private Task releasing;
        private Guid? expectedPlan;
        private long sampleStarted;
        private Mode requested, remembered;
        private bool busy, stopped, closing;
        private int change, appliedChange;
        private Reading last;

        internal bool TrayActive { get { return tray != null && tray.Icon == icons.Active; } }
        internal bool Releasing { get { return releasing != null; } }
        internal bool PowerRegistered { get { return powerEvents != null && powerEvents.Registered; } }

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
            timer.Tick += delegate { Tick(); };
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
            if (wake.Sleeping) BeginWake(clock.ElapsedMilliseconds);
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
            icons = new TrayIcons();
            menu = new Forms.ContextMenuStrip();
            menu.Items.Add("显示窗口", null, delegate { Dispatch(Reveal); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出并恢复原厂", null, delegate { Dispatch(Exit); });
            tray = new Forms.NotifyIcon { Icon = icons.Inactive, Text = "Fan Control · 正在检查", ContextMenuStrip = menu, Visible = true };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
            {
                if (e.Button == Forms.MouseButtons.Left) Dispatch(Reveal);
            };
            powerEvents = new PowerEvents(Window, OnPower);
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

        private void Notify(string text, Forms.ToolTipIcon kind)
        {
            if (tray == null || worker.Demo) return;
            try { tray.ShowBalloonTip(6000, "Fan Control", text, kind); }
            catch (Exception error) { Diagnostics.Record("托盘通知失败 " + error.GetType().Name); }
        }

        private void Request(Mode mode)
        {
            if (closing || wake.Sleeping || Releasing) return;
            if (!stopped && mode == requested) return;
            expectedPlan = null;
            wake.Complete();
            requested = mode;
            change++;
            stopped = false;
            try { Render(); }
            catch (Exception error) { StopAfterUiError(error); return; }
            Poll();
        }

        internal void Tick()
        {
            if (closing) return;
            long now = clock.ElapsedMilliseconds;
            bool gap = wake.MissedNotification(now);
            bool stalled = busy && now - sampleStarted >= WakeCycle.GapMs;
            if ((gap || stalled) && (wake.Sleeping || (!stopped && (last != null || busy))))
                BeginWake(now);
            Poll();
        }

        private async void Poll()
        {
            if (busy || closing || Releasing || stopped || !wake.Ready(clock.ElapsedMilliseconds)) return;
            busy = true;
            sampleStarted = clock.ElapsedMilliseconds;
            int version = change, generation = worker.Generation;
            Mode mode = requested;
            Guid? plan = expectedPlan;
            try
            {
                Reading data;
                try { data = await Task.Run(() => worker.Poll(generation, mode, plan)); }
                catch (Exception error)
                {
                    if (closing) return;
                    bool sameGeneration = generation == worker.Generation;
                    // Never discard a failed release or an ownership change, even on an obsolete poll.
                    if (!sameGeneration && error is OperationCanceledException) return;
                    if ((!sameGeneration || version != change) && WakeCycle.Transient(error)) return;
                    AfterPollFailure(error);
                    return;
                }
                if (data == null || closing || generation != worker.Generation || version != change) return;
                long received = clock.ElapsedMilliseconds;
                if (received - sampleStarted >= WakeCycle.GapMs)
                {
                    expectedPlan = data.OriginalPlan;
                    if (!BeginWake(received))
                    {
                        if (wake.Retry(new InterruptedCycleException(), received)) RetireSession();
                        else StopAfterUiError(new InterruptedCycleException());
                    }
                    return;
                }
                if (wake.Recovering) Diagnostics.Record(Name(data.Mode) + " 已恢复，重试次数 " + wake.Attempts);
                wake.Complete();
                expectedPlan = null;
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
                            Notify("当前档位已生效，但未能保存启动偏好。", Forms.ToolTipIcon.Warning);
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
                if (version != change) Poll();
            }
        }

        // Session.Poll has already discarded the query and released any active controls.
        // Cleanup failures are aggregates and never qualify for an automatic retry.
        internal void AfterPollFailure(Exception error)
        {
            if (!wake.Retry(error, clock.ElapsedMilliseconds)) { Fail(error); return; }
            ClearReading();
            Diagnostics.Record(Name(requested) + " 等待第 " + wake.Attempts + " 次重试 " +
                error.GetType().Name + " " + error.Message);
            Render();
        }

        private void ClearReading()
        {
            if (last != null && last.Mode == Mode.Silent) expectedPlan = last.OriginalPlan;
            last = null;
        }

        private void StopAfterUiError(Exception error)
        {
            // The worker may already have applied a profile before displaying it failed.
            try { worker.Pause(); }
            catch (Exception recovery)
            {
                error = new AggregateException("无法确认恢复状态。", error, recovery);
            }
            finally { if (!wake.Sleeping && !Releasing) worker.Resume(); }
            Fail(error);
        }

        internal void Fail(Exception error)
        {
            Diagnostics.Record(Name(requested) + " 已停控 " + error.GetType().Name + " " + error.Message);
            wake.Complete();
            stopped = true;
            last = null;
            Render();
            heading.ToolTip = "请检查风扇和电源方案。\n" + error.Message;
            Notify("控制已停，请检查风扇和电源方案。\n" + error.Message, Forms.ToolTipIcon.Error);
        }

        private void Render()
        {
            bool confirmed = !stopped && !wake.Sleeping && !wake.Recovering && !Releasing &&
                last != null && last.Mode == requested && appliedChange == change;
            string state = stopped ? "控制已停 · 点击档位重试" : wake.Sleeping ? "控制已暂停" :
                wake.Attempts > 0 ? "正在重试 · " + Name(requested) + " " + wake.Attempts + "/3" :
                wake.Recovering || Releasing ? "正在恢复 · " + Name(requested) : "正在检查 · " + Name(requested);
            if (tray != null)
            {
                var icon = icons.For(confirmed);
                if (tray.Icon != icon) tray.Icon = icon;
                if (!confirmed) tray.Text = "Fan Control · " + state;
            }
            heading.Text = !confirmed ? state : worker.Demo ? "Fan Control  ·  模拟" : "Fan Control";
            heading.Foreground = stopped ? Warning : Light;
            if (!stopped) heading.ToolTip = null;
            for (int i = 0; i < Modes.Length; ++i)
            {
                bool selected = !stopped && requested == Modes[i];
                bool active = selected && confirmed;
                buttons[i].Background = active ? Accent : Normal;
                buttons[i].Foreground = active ? Dark : Light;
                buttons[i].BorderBrush = selected && !active ? Accent : Brushes.Transparent;
                buttons[i].IsEnabled = !wake.Sleeping && !Releasing;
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
            if (!confirmed) return;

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
            if (closing || e.Mode == PowerModes.StatusChange) return;
            if (!Window.Dispatcher.CheckAccess())
            {
                Dispatch(delegate { OnPower(sender, e); });
                return;
            }
            long now = clock.ElapsedMilliseconds;
            if (e.Mode == PowerModes.Suspend)
            {
                if (wake.Sleeping) return;
                Diagnostics.Record(Name(requested) + " 收到挂起通知");
                wake.Suspend(now);
                RetireSession();
            }
            else if (e.Mode == PowerModes.Resume) BeginWake(now);
        }

        private bool BeginWake(long now)
        {
            bool paired = wake.Sleeping;
            if (stopped && !paired) return false;
            if (!wake.Resume(now)) return false;
            Diagnostics.Record(Name(requested) + (paired ? " 收到恢复通知" : " 恢复通知或采样超时，重新检查"));
            if (!paired) RetireSession();
            else
            {
                if (!Releasing) worker.Resume();
                Render();
            }
            return true;
        }

        // Invalidate immediately, but never block the Windows power broadcast waiting for a helper.
        private async void RetireSession()
        {
            ClearReading();
            change++;
            if (Releasing) { Render(); return; }
            releasing = worker.PauseAsync();
            Exception failure = null;
            try { Render(); } catch (Exception error) { failure = error; }
            try { await releasing; } catch (Exception error) { failure = error; }
            releasing = null;
            if (closing) return;
            if (!wake.Sleeping) worker.Resume();
            if (failure != null) Fail(failure);
            else Render();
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
            timer.Stop();
            if (powerEvents != null) powerEvents.Dispose();
            try { if (Releasing) releasing.GetAwaiter().GetResult(); }
            catch (Exception error) { failure = error; }
            try { worker.Pause(); } catch (Exception error) { failure = error; }
            SystemEvents.DisplaySettingsChanged -= OnDisplay;
            var app = Application.Current;
            if (app != null) app.SessionEnding -= OnEnding;
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (menu != null) menu.Dispose();
            if (icons != null) icons.Dispose();
            if (failure != null)
            {
                MessageBox.Show("无法确认恢复状态，请检查风扇和 Windows 电源方案。\n" + failure.Message, "Fan Control",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
