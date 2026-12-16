using EDetection.Desktop.Services;
using EDetection.Domain;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class DetectionWorkbenchView
{
    private bool _readingDeviceHistory;

    private async void DeviceHistory_Click(object sender, RoutedEventArgs args)
    {
        if (_readingDeviceHistory || ViewModel is not { } vm) return;
        _readingDeviceHistory = true;
        try
        {
            var input = vm.InputDirectory;
            var dialog = new ContentDialog
            {
                Title = "设备历史", CloseButtonText = "关闭", XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            };
            try
            {
                IReadOnlyList<DeviceReview> rows = string.IsNullOrWhiteSpace(input) ? [] :
                    await Task.Run(() => SqliteDeviceHistory.ForInput(input).Recent());
                if (XamlRoot is null || vm.InputDirectory != input) return;
                dialog.Content = rows.Count == 0
                    ? "此输入目录暂无设备历史。完成含日期的变压器日报检测后可查看。"
                    : HistoryContent(rows);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                StartupDiagnostics.WriteException("Device history unavailable", ex);
                dialog.Content = "无法读取设备历史，请检查本地数据目录及访问权限。";
            }
            await dialog.ShowAsync();
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            StartupDiagnostics.WriteException("Device history dialog unavailable", ex);
        }
        finally { _readingDeviceHistory = false; }
    }

    private static FrameworkElement HistoryContent(IReadOnlyList<DeviceReview> rows)
    {
        var search = new TextBox { PlaceholderText = "搜索设备、日期或异常状态" };
        AutomationProperties.SetAutomationId(search, "DeviceHistorySearchBox");
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetAutomationId(status, "DeviceHistoryCount");
        var list = new ListView { Height = 300, SelectionMode = ListViewSelectionMode.None };
        AutomationProperties.SetAutomationId(list, "DeviceHistoryList");
        var entries = rows.Select(r =>
        {
            var day = r.Day;
            const string suffix = "变压器运行日报";
            var name = day.Device.EndsWith(suffix, StringComparison.Ordinal) && day.Device.Length > suffix.Length
                ? day.Device[..^suffix.Length] : day.Device;
            var title = $"{name}   {day.Date:yyyy-MM-dd}";
            var voltage = day.MeanVoltage is double mean ? $" · 日均 {mean:F1} V" : "";
            var baseline = r.VoltageBaseline is double reference ? $" · 基线 {reference:F1} V" : "";
            var coverage = !day.Complete && r.Changes.Length > 0 ? " · 采样不完整" : "";
            var detail = $"{r.Description}{coverage}{voltage}{baseline}";
            return (Title: title, Detail: detail, Search: $"{day.Device} {title} {detail}");
        }).ToList();
        void Filter()
        {
            var query = search.Text.Trim();
            var matches = entries.Where(e => e.Search.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            status.Text = $"最近一次检测配置 · 匹配 {matches.Count} / {entries.Count} 条" +
                (matches.Count > 100 ? "，显示前 100 条" : "");
            list.ItemsSource = matches.Take(100).Select(entry => new StackPanel
            {
                Spacing = 3,
                Margin = new Thickness(0, 7, 14, 7),
                Children =
                {
                    new TextBlock { Text = entry.Title, TextWrapping = TextWrapping.Wrap,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                    new TextBlock { Text = entry.Detail, TextWrapping = TextWrapping.Wrap, FontSize = 13 },
                },
            }).ToList();
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        return new StackPanel { Spacing = 8, Children = { search, status, list } };
    }
}
