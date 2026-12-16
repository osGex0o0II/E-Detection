using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private async void EditProfilesBatch_Click(object sender, RoutedEventArgs args)
    {
        if (_editingDevice || ViewModel is not { CanEditRunConfiguration: true } vm) return;
        _editingDevice = true;
        var input = vm.InputDirectory;
        var dialog = new ContentDialog
        {
            Title = "批量编辑设备档案",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CloseButtonText = "取消",
            PrimaryButtonText = "应用",
            IsPrimaryButtonEnabled = false,
        };
        try
        {
            var keys = Directory.Exists(input) ? await Task.Run(() => DeviceProfileStore.Discover(input)) : [];
            if (keys.Length == 0)
            {
                dialog.Content = "请先在工作台选择包含变压器或高压日报的输入目录。";
                dialog.PrimaryButtonText = "";
                await dialog.ShowAsync();
                return;
            }

            var field = Choice("修改字段", ["额定电压（kV）", "接入光伏", "允许反送", "已确认的上游回路"]);
            var value = new TextBox { Header = "新值" };
            var flag = Choice("新值", ["请选择", "是", "否"]);
            var clear = new CheckBox { Content = "清空所选设备的此字段" };
            var devices = new ListView { SelectionMode = ListViewSelectionMode.Multiple, Height = 190 };
            AutomationProperties.SetName(devices, "目标设备");
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            ProfileField Selected() => (ProfileField)field.SelectedIndex;
            bool IsFlag() => Selected() is ProfileField.Photovoltaic or ProfileField.ExportAllowed;
            void Refresh()
            {
                var count = devices.SelectedItems.Count;
                var remove = clear.IsChecked == true;
                value.IsEnabled = flag.IsEnabled = !remove;
                dialog.IsPrimaryButtonEnabled = count > 0 && (remove ||
                    (IsFlag() ? flag.SelectedIndex > 0 : !string.IsNullOrWhiteSpace(value.Text)));
                status.Text = $"已选 {count} 项。仅{(remove ? "清空" : "更新")}「{field.SelectedItem}」，其他字段保持不变。";
                dialog.PrimaryButtonText = remove ? $"清空 {count} 项" : $"应用到 {count} 项";
            }
            void SwitchField()
            {
                clear.IsChecked = false;
                value.Text = "";
                value.PlaceholderText = Selected() == ProfileField.Voltage ? "填写已确认的等级，例如 12" : "填写完整回路名";
                value.Visibility = IsFlag() ? Visibility.Collapsed : Visibility.Visible;
                flag.Visibility = IsFlag() ? Visibility.Visible : Visibility.Collapsed;
                flag.ItemsSource = Selected() == ProfileField.ExportAllowed
                    ? new[] { "请选择", "允许", "禁止" } : new[] { "请选择", "是", "否" };
                flag.SelectedIndex = 0;
                devices.SelectedItems.Clear();
                devices.ItemsSource = keys.Where(k => k.Contains('|') == (Selected() == ProfileField.Voltage)).ToArray();
                Refresh();
            }
            SwitchField();
            field.SelectionChanged += (_, _) => SwitchField();
            devices.SelectionChanged += (_, _) => Refresh();
            flag.SelectionChanged += (_, _) => Refresh();
            value.TextChanged += (_, _) => Refresh();
            clear.Click += (_, _) => Refresh();
            dialog.Content = new ScrollViewer
            {
                Content = new StackPanel { Spacing = 8, Children = { field, value, flag, clear, devices, status } },
            };
            dialog.PrimaryButtonClick += (_, e) =>
            {
                e.Cancel = true;
                if (!vm.CanEditRunConfiguration || vm.InputDirectory != input)
                {
                    status.Text = "检测状态或输入目录已改变，请重新打开。";
                    return;
                }
                try
                {
                    var next = clear.IsChecked == true ? "" : IsFlag() ? flag.SelectedItem as string : value.Text.Trim();
                    if (clear.IsChecked != true && string.IsNullOrWhiteSpace(next)) return;
                    DeviceProfileStore.ApplyBatch(input, devices.SelectedItems.Cast<string>().ToArray(),
                        new ProfileChange(Selected(), next ?? ""));
                    e.Cancel = false;
                }
                catch (ArgumentException ex) { status.Text = ex.Message; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    status.Text = "保存失败，未应用更改。请检查档案和目录权限。";
                }
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            dialog.Content = "无法读取输入目录，请检查路径和权限。";
            dialog.PrimaryButtonText = "";
            await dialog.ShowAsync();
        }
        finally { _editingDevice = false; }
    }
}
