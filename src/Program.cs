using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Reflection;

[assembly: AssemblyTitle("Dynabook Fan Control")]
[assembly: AssemblyDescription("Experimental X30W-J fan controller written by AI (OpenAI Codex)")]
[assembly: AssemblyVersion("0.3.4.0")]
[assembly: AssemblyInformationalVersion("0.3.4-alpha")]

namespace DynabookFan
{
    internal static class Program
    {
        private static int Probe()
        {
            string message;
            int result;
            try
            {
                var h = new Hardware();
                h.Verify();
                Fans f = h.Read();
                using (var counters = new Sensors())
                {
                    Metrics m = counters.Read();
                    message = string.Format("X30W-J | {0}/{1} RPM | requests {2}/{3} | thermal mode {4}\n" +
                        "TZ02 {5:F1} C | package {6:F2} W | CPU {7:F1}% | read only",
                        f.Rpm0, f.Rpm1, f.Demand0, f.Demand1, f.ThermalMode, m.Temp, m.Watts, m.Cpu);
                    result = f.Demand0 == 0 && f.Demand1 == 0 && f.ThermalMode == 0 ? 0 : 3;
                }
            }
            catch (Exception ex) { message = ex.Message; result = 1; }
            if (Console.OpenStandardOutput() != Stream.Null) Console.WriteLine(message);
            else MessageBox.Show(message, "Dynabook Fan Control  /  Read-only");
            return result;
        }

        internal static RegisteredWaitHandle Listen(EventWaitHandle reveal, PanelWindow ui)
        {
            return ThreadPool.RegisterWaitForSingleObject(reveal,
                delegate { ui.Dispatch(ui.Reveal); }, null, Timeout.Infinite, false);
        }

        [STAThread]
        internal static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--watch") return Watchdog.Run(args);
            if (args.Length > 0 && args[0] == "--silent-watch") return SilentGuard.Run(args);
            if (args.Length == 1 && args[0] == "--probe") return Probe();
            bool demo = args.Length == 1 && args[0] == "--demo";
            bool tray = args.Length == 1 && args[0] == "--tray";
            if (args.Length != 0 && !demo && !tray) return 2;
            string suffix = demo ? ".Demo" : "";
            bool acquired;
            using (var reveal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\DynabookFan.X30WJ.Reveal" + suffix))
            using (var single = new Mutex(true, @"Global\DynabookFan.X30WJ.750" + suffix, out acquired))
            {
                if (!acquired)
                {
                    if (!tray) reveal.Set();
                    return 0;
                }
                if (!demo) Diagnostics.Enable();
                var worker = new Session(demo);
                AppDomain.CurrentDomain.UnhandledException += delegate { try { worker.Pause(); } catch { } };
                PanelWindow ui = null;
                RegisteredWaitHandle wake = null;
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    ui = new PanelWindow(worker);
                    app.MainWindow = ui.Window;
                    app.Startup += delegate
                    {
                        ui.Start(tray);
                        wake = Listen(reveal, ui);
                    };
                    return app.Run();
                }
                catch (Exception ex)
                {
                    try { worker.Pause(); } catch { }
                    MessageBox.Show(ex.GetBaseException().Message, "Dynabook Fan Control");
                    return 1;
                }
                finally
                {
                    try
                    {
                        if (wake != null) wake.Unregister(null);
                        if (ui != null) ui.Finish();
                    }
                    finally
                    {
                        try { worker.Pause(); } catch { }
                        single.ReleaseMutex();
                    }
                }
            }
        }
    }
}
