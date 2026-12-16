using EDetection.NativeCore.Detection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace EDetection.Desktop.Views;

public sealed partial class DetectionWorkbenchView
{
    private void AddPhaseChart(StackPanel parent, PhaseDay day, bool voltage)
    {
        int start = voltage ? 0 : 3;
        var hours = Enumerable.Range(0, 24).ToArray();
        var phases = Enumerable.Range(start, 3).ToArray();
        var samples = phases.SelectMany(p => hours.Select(h => day[p, h])).OfType<double>().ToArray();
        if (samples.Length == 0) return;
        double[] limits = voltage ? [day.VoltageLow, day.VoltageHigh] : day.CurrentHigh is double max ? [max] : [];
        var unit = voltage ? "V" : "A";
        string[] labels = voltage ? ["Uab", "Ubc", "Uca"] : ["Ia", "Ib", "Ic"];
        var title = voltage ? "线电压" : "相电流";
        var range = limits.Length == 0 ? "未启用过流判定" :
            (voltage ? "下限 / 上限 " : "上限 ") + string.Join(" / ", limits) + " " + unit;
        var header = new TextBlock { Text = $"{title} · {range}", TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(header, voltage ? "VoltageTrend" : "CurrentTrend");
        parent.Children.Add(header);
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        parent.Children.Add(legend);
        var canvas = new Canvas { Height = 122 };
        parent.Children.Add(canvas);
        var dark = ActualTheme == ElementTheme.Dark;
        Color[] colors = dark
            ? [Color.FromArgb(255, 108, 194, 255), Color.FromArgb(255, 255, 184, 95), Color.FromArgb(255, 88, 218, 172)]
            : [Color.FromArgb(255, 0, 99, 177), Color.FromArgb(255, 173, 80, 0), Color.FromArgb(255, 0, 119, 91)];
        var brushes = colors.Select(c => new SolidColorBrush(c)).ToArray();
        foreach (var p in phases)
            legend.Children.Add(new TextBlock { Text = "● " + labels[p - start], Foreground = brushes[p - start], FontSize = 12 });

        var low = samples.Min();
        var high = samples.Max();
        var margin = Math.Max(5, (high - low) * 0.6);
        var visibleLimits = limits.Where(limit => limit >= low - margin && limit <= high + margin).ToArray();
        if (visibleLimits.Length != limits.Length)
            header.Text += "（含图外阈值）";
        low = visibleLimits.Append(low).Min();
        high = visibleLimits.Append(high).Max();
        var pad = Math.Max(1, (high - low) * 0.08);
        low -= pad;
        high += pad;
        canvas.SizeChanged += (_, e) =>
        {
            canvas.Children.Clear();
            var width = e.NewSize.Width;
            if (width < 100) return;
            double X(int hour) => 50 + (width - 68) * hour / 23;
            double Y(double value) => 10 + (high - value) / (high - low) * 82;
            void Label(string value, double x, double y)
            {
                var label = new TextBlock { Text = value, FontSize = 11, Opacity = 0.85 };
                Canvas.SetLeft(label, x);
                Canvas.SetTop(label, y);
                canvas.Children.Add(label);
            }
            Label(high.ToString("0.#"), 0, 1);
            Label(low.ToString("0.#"), 0, 82);
            foreach (var h in new[] { 0, 6, 12, 18, 23 }) Label($"{h:00}", X(h) - 6, 100);
            foreach (var limit in visibleLimits)
                canvas.Children.Add(new Line
                {
                    X1 = X(0),
                    X2 = X(23),
                    Y1 = Y(limit),
                    Y2 = Y(limit),
                    Stroke = header.Foreground,
                    StrokeThickness = 1,
                    Opacity = 0.55,
                    StrokeDashArray = new DoubleCollection { 4, 4 }
                });
            foreach (var p in phases)
            {
                var brush = brushes[p - start];
                Polyline? line = null;
                foreach (var h in hours)
                {
                    if (day[p, h] is not double value) { line = null; continue; }
                    if (line == null)
                    {
                        line = new Polyline { Stroke = brush, StrokeThickness = 2 };
                        canvas.Children.Add(line);
                    }
                    line.Points.Add(new Point(X(h), Y(value)));
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = brush };
                    Canvas.SetLeft(dot, X(h) - 2.5);
                    Canvas.SetTop(dot, Y(value) - 2.5);
                    var readings = phases.Select(index =>
                        $"{labels[index - start]}  {day[index, h]?.ToString() ?? "缺测"}");
                    ToolTipService.SetToolTip(dot, $"{h:00}:00  ({unit})" + Environment.NewLine + string.Join(Environment.NewLine, readings));
                    canvas.Children.Add(dot);
                }
            }
        };
    }
}
