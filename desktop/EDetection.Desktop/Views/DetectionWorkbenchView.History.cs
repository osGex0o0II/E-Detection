using EDetection.Desktop.Services;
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
                Title = "设备历史",
                CloseButtonText = "关闭",
                XamlRoot = XamlRoot,
                RequestedTheme = ActualTheme,
            };
            try
            {
                var browser = string.IsNullOrWhiteSpace(input) ? null :
                    await Task.Run(() => new DeviceHistoryBrowser(SqliteDeviceHistory.ForInput(input).Recent()));
                if (XamlRoot is null || vm.InputDirectory != input) return;
                dialog.Content = browser is null || browser.Count == 0
                    ? "此输入目录暂无设备历史。完成含日期的变压器日报检测后可查看。"
                    : HistoryContent(browser);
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

    private FrameworkElement HistoryContent(DeviceHistoryBrowser browser)
    {
        var search = new TextBox { PlaceholderText = "设备、日期或异常" };
        AutomationProperties.SetName(search, "搜索设备历史");
        AutomationProperties.SetAutomationId(search, "DeviceHistorySearchBox");
        var filter = new ComboBox
        {
            ItemsSource = new[] { "全部状态", "有异常", "采样不完整", "已恢复", "正常" },
            SelectedIndex = 0,
            MinWidth = 108,
        };
        AutomationProperties.SetName(filter, "筛选设备状态");
        AutomationProperties.SetAutomationId(filter, "DeviceHistoryFilter");
        var tools = new Grid { ColumnSpacing = 8 };
        tools.ColumnDefinitions.Add(new ColumnDefinition());
        tools.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(filter, 1);
        tools.Children.Add(search);
        tools.Children.Add(filter);

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 };
        AutomationProperties.SetAutomationId(status, "DeviceHistoryCount");
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            ItemTemplate = (DataTemplate)Resources["DeviceHistoryItemTemplate"],
        };
        AutomationProperties.SetAutomationId(list, "DeviceHistoryList");
        var empty = new TextBlock
        {
            Text = "没有匹配记录，请调整筛选条件。",
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var body = new Grid { Height = Math.Clamp(XamlRoot.Size.Height - 310, 140, 340), Children = { list, empty } };
        var previous = new Button { Content = new FontIcon { Glyph = "\uE76B", FontSize = 12 } };
        var next = new Button { Content = new FontIcon { Glyph = "\uE76C", FontSize = 12 } };
        AutomationProperties.SetName(previous, "上一页");
        AutomationProperties.SetName(next, "下一页");
        AutomationProperties.SetAutomationId(previous, "DeviceHistoryPrevious");
        AutomationProperties.SetAutomationId(next, "DeviceHistoryNext");
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { previous, next } };
        var footer = new Grid { ColumnSpacing = 6 };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(navigation, 1);
        footer.Children.Add(status);
        footer.Children.Add(navigation);
        var current = 1;
        void Refresh(int page)
        {
            var result = browser.Search(search.Text, (HistoryFilter)filter.SelectedIndex, page);
            current = result.Number;
            status.Text = $"匹配 {result.Matches} / {browser.Count} 条" +
                (result.Pages > 1 ? $" · 第 {current} / {result.Pages} 页" : "");
            previous.IsEnabled = current > 1;
            next.IsEnabled = current < result.Pages;
            navigation.Visibility = result.Pages > 1 ? Visibility.Visible : Visibility.Collapsed;
            empty.Visibility = result.Matches == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.ItemsSource = result.Items;
            if (result.Items.Count > 0) list.ScrollIntoView(result.Items[0], ScrollIntoViewAlignment.Leading);
        }
        search.TextChanged += (_, _) => Refresh(1);
        filter.SelectionChanged += (_, _) => Refresh(1);
        previous.Click += (_, _) => Refresh(current - 1);
        next.Click += (_, _) => Refresh(current + 1);
        Refresh(1);
        var legend = new TextBlock
        {
            Text = "截至当日 7 天   ● 异常   ○ 正常   △ 不完整   ◇ 变化   – 无记录",
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        var panel = new StackPanel { Spacing = 10, Children = { tools, legend, body, footer } };
        panel.Width = Math.Clamp(XamlRoot.Size.Width - 110, 240, 460);
        return panel;
    }
}
