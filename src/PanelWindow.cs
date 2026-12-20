using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        private readonly History history = new History();
        private readonly Button[] modes = new Button[5];
        private readonly Slider left, right;
        private readonly CheckBox link;
        private readonly Canvas graph;
        private static readonly string[] Chinese = { "原厂", "静音", "增强", "Boost", "手动" };
        private static readonly string[] English = { "Original", "Silent", "Enhanced", "Boost", "Manual" };
        private Forms.NotifyIcon tray;
        private System.Drawing.Icon icon;
        private Mode selected, requested;
        private int manual0 = 70, manual1 = 70, change;
        private bool english, busy, ready, stopped, closing, suspended;
        private string problem;
        private Reading last;

        private T Item<T>(string name) where T : class { return (T)Window.FindName(name); }
        private Button Btn(string name) { return Item<Button>(name); }
        private void Text(string name, string value) { Item<TextBlock>(name).Text = value; }
        private string L(string zh, string en) { return english ? en : zh; }
        private string Name(Mode mode) { return (english ? English : Chinese)[(int)mode]; }
        private static Brush Ink(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }

        internal PanelWindow(Session session)
        {
            worker = session;
            using (Stream source = typeof(PanelWindow).Assembly.GetManifestResourceStream("Main.xaml"))
                Window = (Window)XamlReader.Load(source);
            Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height - 12);
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width - 12);
            left = Item<Slider>("Slider0");
            right = Item<Slider>("Slider1");
            link = Item<CheckBox>("Link");
            graph = Item<Canvas>("Graph");
            for (int i = 0; i < modes.Length; ++i)
            {
                var mode = (Mode)i;
                modes[i] = Btn("M" + i);
                modes[i].Click += delegate
                {
                    if (mode == Mode.Manual) { selected = mode; Describe(); }
                    else Request(mode);
                };
            }
            left.ValueChanged += delegate { Sliders(); };
            right.ValueChanged += delegate { Sliders(); };
            link.Checked += delegate { Sliders(); };
            link.Unchecked += delegate { Sliders(); };
            Btn("Apply").Click += delegate
            {
                manual0 = (int)left.Value;
                manual1 = (int)right.Value;
                Request(Mode.Manual);
            };
            Btn("Reset").Click += delegate { Request(Mode.Original); };
            Btn("Lang").Click += delegate { english = !english; Labels(); };
            Btn("Csv").Click += delegate { Export(); };
            Btn("About").Click += delegate
            {
                MessageBox.Show(Window, "Dynabook Fan Control    0.2.0-alpha\n\n" +
                    L("代码与文档由 AI（OpenAI Codex）编写。第三方实验项目，未经 Dynabook 认证。\n\n仅静音模式会临时关闭睿频并限制 CPU 频率，优先降低噪声。15 W 是调节目标，原厂温控仍然有效。退出时尝试恢复电源方案和原厂风扇控制。",
                      "Written by AI (OpenAI Codex). Unofficial experimental project.\n\nOnly Silent temporarily disables boost and limits CPU frequency. 15 W is a target. Firmware can raise fan speeds. Closing attempts to restore the power plan and firmware control.") +
                    "\n\nMIT    ·    github.com/hmgdfcjh/Dynabook-Fan-Control", L("关于", "About"));
            };
            timer.Tick += delegate { Poll(); };
            Window.Loaded += delegate { Start(); };
            Window.StateChanged += delegate
            {
                if (Window.WindowState == WindowState.Minimized && tray != null)
                {
                    tray.Visible = true;
                    Window.Hide();
                }
            };
            Window.Closing += delegate { Close(); };
            Sliders();
            Labels();
            history.Draw(graph);
        }

        private void Sliders()
        {
            right.IsEnabled = link.IsChecked != true;
            if (!right.IsEnabled && right.Value != left.Value) right.Value = left.Value;
            Text("Pct0", ((int)left.Value) + "%");
            Text("Pct1", ((int)right.Value) + "%");
        }

        private void Labels()
        {
            Window.Title = "Dynabook Fan Control" + (worker.Demo ? L("   ·   模拟预览", "   ·   Demo") : "");
            Btn("Lang").Content = L("EN", "中文");
            Btn("About").Content = L("关于", "About");
            Btn("Apply").Content = L("应用", "Apply");
            Btn("Csv").Content = L("导出 CSV", "Export CSV");
            link.Content = L("双扇联动", "Link fans");
            Text("ModeLabel", L("风扇模式", "Fan profile"));
            Text("ChartLabel", L("实时曲线", "Live history"));
            Text("Now", L("现在", "Now"));
            Text("PowerLabel", L("CPU 封装功耗", "CPU package"));
            Text("TempLabel", L("系统温区  TZ02", "Thermal zone  TZ02"));
            Text("CpuLabel", L("CPU 占用率", "CPU usage"));
            Text("Info", L("最小化到托盘，退出时恢复风扇和电源方案", "Minimize to tray. Close to restore fans and power plan.") + "    ·    AI / OpenAI Codex");
            for (int i = 0; i < 5; i++) modes[i].Content = Name((Mode)i);
            Describe();
            ShowState();
        }

        private void Describe()
        {
            for (int i = 0; i < 5; i++)
            {
                bool on = i == (int)selected;
                modes[i].Background = Ink(on ? "#38DEBD" : "#283440");
                modes[i].Foreground = Ink(on ? "#102C28" : "#ECF3FA");
            }
            Item<Grid>("Manual").Visibility = selected == Mode.Manual ? Visibility.Visible : Visibility.Collapsed;
            graph.Height = selected == Mode.Manual ? 48 : 104;
            string hint;
            switch (selected)
            {
                case Mode.Silent:
                    hint = L("图书馆静音。关闭睿频，按功耗、温度和风扇转速自动限频。目标约 15 W，过热时仍会提速。",
                             "Quiet priority. Turbo off. CPU speed adapts to watts, heat and fan RPM. 15 W target. Thermal protection stays active.");
                    break;
                case Mode.Enhanced:
                    hint = L("面向约 28 W 持续负载。高负载时双扇满速，功耗短暂回落时保持转速，不修改功耗限制。",
                             "Targets cooling for ~28 W. Holds maximum airflow through short power dips. CPU limits remain unchanged.");
                    break;
                case Mode.Boost:
                    hint = L("持续请求双风扇最高档。实际转速需要数十秒才能稳定。切换模式或退出可解除。",
                             "Continuously requests both maximum levels. Allow time to spin up. Change profile or exit to release.");
                    break;
                case Mode.Manual:
                    hint = L("点击应用才生效。0% 交还原厂，正值就近取档，最低约 49% / 52%。高温时自动提速。",
                             "Select Apply to activate. 0% releases a fan. Positive targets round to available levels (min. 49% / 52%).");
                    break;
                default:
                    hint = L("由原厂自动调速。切换到其他模式可增加散热请求，原厂温控始终可以提高转速。",
                             "Firmware controls both fans. Other profiles can request additional cooling. Firmware may always increase airflow.");
                    break;
            }
            Text("Hint", hint);
        }

        private void Start()
        {
            icon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
            tray = new Forms.NotifyIcon { Icon = icon, Text = "Dynabook Fan Control" };
            tray.MouseClick += delegate
            {
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (closing) return;
                    Window.Show();
                    Window.WindowState = WindowState.Normal;
                    Window.Activate();
                    tray.Visible = false;
                }));
            };
            SystemEvents.PowerModeChanged += OnPower;
            Application.Current.SessionEnding += OnEnding;
            if (worker.Demo)
            {
                PrimeDemo();
            }
            timer.Start();
            Poll();
        }

        internal void PrimeDemo()
        {
            var start = DateTime.UtcNow.AddSeconds(-120);
            for (int i = 0; i < 120; i++)
            {
                var data = worker.Simulate(i, Mode.Original, 0, 0);
                data.Time = start.AddSeconds(i);
                Store(data);
            }
            ready = true;
            ShowState();
        }

        private void Request(Mode mode)
        {
            if (closing || suspended || (!ready && mode != Mode.Original)) return;
            requested = selected = mode;
            change++;
            problem = null;
            stopped = false;
            Describe();
            ShowState();
            Poll();
        }

        private async void Poll()
        {
            if (busy || closing || suspended || stopped) return;
            busy = true;
            int version = change, generation = worker.Generation;
            Mode mode = requested;
            int a = manual0, b = manual1;
            try
            {
                Reading data = await Task.Run(() => worker.Poll(generation, mode, a, b));
                if (data != null && generation == worker.Generation && !closing)
                {
                    Store(data);
                    ready = true;
                    ShowState();
                }
            }
            catch (Exception ex)
            {
                if (!closing && generation == worker.Generation) Fail(ex);
            }
            finally
            {
                busy = false;
                if (!closing && version != change && !stopped)
                    Poll();
            }
        }

        private void Store(Reading data)
        {
            last = data;
            history.Add(data.Time, data.Mode, data.Metrics, data.Fans, data.Target0, data.Target1, data.CapMHz);
        }

        private void Fail(Exception ex)
        {
            stopped = true;
            ready = false;
            last = null;
            problem = ex.Message;
            selected = requested = Mode.Original;
            Describe();
            ShowState();
            if (tray != null && tray.Visible)
            {
                tray.ShowBalloonTip(6000, "Dynabook Fan Control", L("控制中止，请核查风扇和电源方案。", "Control stopped. Check fans and power plan."), Forms.ToolTipIcon.Error);
            }
        }

        private void ShowState()
        {
            Item<UniformGrid>("Modes").IsEnabled = ready && !stopped;
            Btn("Apply").IsEnabled = ready && !stopped;
            Btn("Reset").Content = stopped ? L("重新检查", "Recheck") : L("恢复原厂", "Restore original");
            Btn("Csv").IsEnabled = last != null || stopped;
            string prefix = worker.Demo ? L("模拟数据  ·  不操作硬件    ", "Simulation  ·  No hardware    ") : "";
            Text("Active", last == null ? "" : L("当前运行   ", "Active   ") + Name(last.Mode));
            string status = problem != null ? L("控制已停，请检查风扇和电源方案。", "Stopped. Check fans and power plan. ") + problem
                : last == null ? L("正在检查设备与传感器…", "Checking hardware and sensors…")
                : requested != last.Mode ? L("正在切换模式…", "Switching profile…")
                : last.Mode == Mode.Silent ? L("睿频已关闭    ·    CPU 上限 ", "Turbo off    ·    CPU limit ") +
                    last.CapMHz + " MHz    ·    " + (last.Fans.Demand0 == 0 && last.Fans.Demand1 == 0
                        ? L("原厂自动散热", "Automatic cooling") : L("高温保护", "Thermal protection"))
                : last.Fans.Demand0 == 0 && last.Fans.Demand1 == 0 ? L("两路均由原厂自动控制", "Both fans under firmware control")
                : L("已核对风扇请求    ·    退出保护已启用", "Requests verified    ·    Watchdog active");
            Text("Status", prefix + status);
            Item<TextBlock>("Status").ToolTip = status;
            Item<TextBlock>("Status").Foreground = Ink(problem != null ? "#FB879A" : worker.Demo ? "#FBC36F" : "#38DEBD");
            Text("Watts", last == null ? "—" : last.Metrics.Watts.ToString("F1") + " W");
            Text("Temp", last == null ? "—" : last.Metrics.Temp.ToString("F1") + " °C");
            Text("Cpu", last == null ? "—" : last.Metrics.Cpu.ToString("F0") + " %");
            bool hasRpm = last != null && last.Fans.HasRpm;
            for (int i = 0; i < 2; i++)
            {
                int rpm = !hasRpm ? 0 : (i == 0 ? last.Fans.Rpm0 : last.Fans.Rpm1);
                int demand = last == null ? 0 : (i == 0 ? last.Fans.Demand0 : last.Fans.Demand1);
                Text("Rpm" + i, !hasRpm ? "—" : rpm.ToString("N0"));
                Text("Demand" + i, last == null ? "" : demand == 0 ? L("原厂自动", "Automatic")
                     : L("请求  ", "Request  ") + (100.0 * demand / 81).ToString("F0") + "%");
                var bar = Item<Border>("Bar" + i);
                bar.Width = ((Grid)bar.Parent).ActualWidth * Math.Min(1.0, rpm / 8100.0);
            }
            history.Draw(graph);
            if (tray != null && last != null)
                tray.Text = (worker.Demo ? "Demo  " : "") + Name(last.Mode) + "   " +
                    (hasRpm ? last.Fans.Rpm0 + " / " + last.Fans.Rpm1 : "— / —") + " RPM";
        }

        private void Export()
        {
            var dialog = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", DefaultExt = ".csv",
                FileName = (worker.Demo ? "Demo-" : "") + "Dynabook-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv" };
            if (dialog.ShowDialog(Window) == true)
            {
                try { history.Export(dialog.FileName); }
                catch (Exception ex) { MessageBox.Show(Window, ex.Message, "CSV"); }
            }
        }

        private void OnPower(object sender, PowerModeChangedEventArgs ev)
        {
            if (ev.Mode == PowerModes.StatusChange) return;
            if (ev.Mode == PowerModes.Suspend)
            {
                Exception failure = null;
                try { worker.Pause(); } catch (Exception error) { failure = error; }
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    suspended = true;
                    if (failure != null) Fail(failure);
                }));
            }
            else if (ev.Mode == PowerModes.Resume)
            {
                Window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (closing) return;
                    try { worker.Pause(); } catch (Exception error) { Fail(error); }
                    worker.Resume();
                    ready = false;
                    suspended = false;
                    selected = requested = Mode.Original;
                    last = null;
                    Describe();
                    ShowState();
                    Poll();
                }));
            }
        }

        private void OnEnding(object sender, SessionEndingCancelEventArgs e) { Close(); }

        private void Close()
        {
            if (closing) return;
            closing = true;
            timer.Stop();
            SystemEvents.PowerModeChanged -= OnPower;
            Application.Current.SessionEnding -= OnEnding;
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            if (icon != null) icon.Dispose();
            try { worker.Pause(); }
            catch (Exception ex)
            {
                MessageBox.Show(L("无法确认恢复状态。请检查风扇和 Windows 电源方案。\n", "Recovery unverified. Check fans and Windows power plan.\n") + ex.Message, "Dynabook Fan Control");
            }
        }
    }
}
