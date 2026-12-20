using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DynabookFan
{
    // Only the UI thread owns this rolling window. Sample times are normalized to UTC.
    internal sealed class History
    {
        private const double WindowSeconds = 120;
        private const double BreakSeconds = 5;
        private readonly LinkedList<Sample> samples = new LinkedList<Sample>();
        private Canvas bound;

        private sealed class Sample
        {
            public DateTime At;
            public Mode Mode;
            public int Target0, Target1, CapMHz;
            public bool Gap;
            public double? Cpu, Watts, Temp;
            public int? Rpm0, Rpm1, Pwm0, Pwm1, Demand0, Demand1, ThermalMode;
        }

        private static SolidColorBrush Ink(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static readonly Brush Grid = Ink(0x33, 0x41, 0x4D);
        private static readonly Brush Fan0 = Ink(0x38, 0xDE, 0xBD);
        private static readonly Brush Fan1 = Ink(0x91, 0xA6, 0xFF);
        private static readonly Brush Power = Ink(0xFB, 0xC3, 0x6F);
        private static readonly Brush Thermal = Ink(0xFB, 0x87, 0x9A);

        public void Add(DateTime at, Mode mode, Metrics metric, Fans fans, int target0, int target1, int capMHz)
        {
            var row = new Sample { At = at.ToUniversalTime(), Mode = mode, Target0 = target0, Target1 = target1, CapMHz = capMHz };
            // Copy values now. The caller can reuse the input objects on the next tick.
            if (metric != null && metric.Valid())
            {
                row.Cpu = metric.Cpu;
                row.Temp = metric.Temp;
                row.Watts = metric.Watts;
            }
            if (fans != null)
            {
                if (fans.HasRpm)
                {
                    row.Rpm0 = fans.Rpm0;
                    row.Rpm1 = fans.Rpm1;
                }
                row.Pwm0 = fans.Pwm0;
                row.Pwm1 = fans.Pwm1;
                row.Demand0 = fans.Demand0;
                row.Demand1 = fans.Demand1;
                row.ThermalMode = fans.ThermalMode;
            }

            // A clock adjustment should never connect a sample to a future timestamp.
            while (samples.Last != null && samples.Last.Value.At >= row.At)
            {
                row.Gap = true;
                samples.RemoveLast();
            }
            while (samples.First != null && (row.At - samples.First.Value.At).TotalHours >= 1)
                samples.RemoveFirst();
            if (samples.Last != null && (row.At - samples.Last.Value.At).TotalSeconds > BreakSeconds)
                row.Gap = true;
            samples.AddLast(row);
        }

        private void Resized(object sender, SizeChangedEventArgs e) { Draw((Canvas)sender); }

        public void Draw(Canvas chart)
        {
            if (chart == null) throw new ArgumentNullException("chart");
            if (chart != bound)
            {
                if (bound != null) bound.SizeChanged -= Resized;
                bound = chart;
                bound.SizeChanged += Resized;
            }
            chart.Children.Clear();
            double w = chart.ActualWidth, h = chart.ActualHeight;
            if (w < 5 || h < 5) return;
            for (int i = 0; i <= 4; i++)
            {
                double y = 2 + (h - 4) * i / 4.0;
                chart.Children.Add(new Line
                {
                    X1 = 0, X2 = w, Y1 = y, Y2 = y, Stroke = Grid, StrokeThickness = 1,
                    Opacity = 0.7, IsHitTestVisible = false
                });
            }
            if (samples.Last == null) return;
            Plot(chart, w, h, x => x.Watts, 45, Power);
            Plot(chart, w, h, x => x.Temp, 100, Thermal);
            Plot(chart, w, h, x => x.Rpm0, 9000, Fan0);
            Plot(chart, w, h, x => x.Rpm1, 9000, Fan1);
        }

        private void Plot(Canvas chart, double width, double height, Func<Sample, double?> read,
                          double maximum, Brush ink)
        {
            var end = samples.Last.Value.At;
            Polyline segment = null;
            for (var node = samples.Last; node != null; node = node.Previous)
            {
                var sample = node.Value;
                double age = (end - sample.At).TotalSeconds;
                if (age > WindowSeconds) break;
                double? value = read(sample);
                if (!value.HasValue) { segment = null; continue; }
                double x = 2 + (width - 4) * (1 - age / WindowSeconds);
                double y = 2 + (height - 4) * (1 - Math.Max(0, Math.Min(1, value.Value / maximum)));
                if (segment == null)
                {
                    segment = new Polyline
                    {
                        Stroke = ink, StrokeThickness = 1.8, StrokeLineJoin = PenLineJoin.Round,
                        IsHitTestVisible = false
                    };
                    chart.Children.Add(segment);
                    var dot = new Ellipse { Width = 4, Height = 4, Fill = ink, IsHitTestVisible = false };
                    Canvas.SetLeft(dot, x - 2);
                    Canvas.SetTop(dot, y - 2);
                    chart.Children.Add(dot);
                }
                segment.Points.Add(new Point(x, y));
                // Walking backwards, a gap separates this sample from the preceding one.
                if (sample.Gap) segment = null;
            }
        }

        public void Export(string path)
        {
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(true)))
            {
                writer.WriteLine("time_utc,mode,cpu_percent,package_w,tz02_c,fan0_target_percent,fan1_target_percent," +
                    "fan0_demand,fan1_demand,fan0_rpm,fan1_rpm,fan0_pwm_raw,fan1_pwm_raw,thermal_mode,silent_cap_mhz");
                foreach (var row in samples)
                    writer.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "{0:O},{1},{2:F2},{3:F3},{4:F2},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14}",
                        row.At, row.Mode, row.Cpu, row.Watts, row.Temp, row.Target0, row.Target1,
                        row.Demand0, row.Demand1, row.Rpm0, row.Rpm1, row.Pwm0, row.Pwm1, row.ThermalMode,
                        row.CapMHz == 0 ? "" : row.CapMHz.ToString(CultureInfo.InvariantCulture)));
            }
        }
    }
}
