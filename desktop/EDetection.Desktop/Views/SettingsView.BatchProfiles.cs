using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private sealed record DeviceOption(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    private async Task<bool> EditProfilesBatchAsync()
    {
        if (_editingDevice || ViewModel is not { CanEditRunConfiguration: true } vm) return false;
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
                return false;
            }

            var kind = Choice("设备类型", keys.Select(k => k.Contains('|') ? "高压回路" : "变压器").Distinct().ToArray());
            var options = new (ProfileField Field, string Label)[]
            {
                (ProfileField.Photovoltaic, "接入光伏"),
                (ProfileField.ExportAllowed, "允许反送"),
                (ProfileField.Upstream, "已确认的上游回路"),
                (ProfileField.Unit, "日报电压单位"),
                (ProfileField.Voltage, "额定电压（kV）"),
                (ProfileField.MinimumKv, "线电压下限（kV）"),
                (ProfileField.MaximumKv, "线电压上限（kV）"),
                (ProfileField.MaximumA, "每相电流上限（A）"),
                (ProfileField.VoltageDeviation, "电压不平衡率上限（%）"),
                (ProfileField.CurrentDeviation, "电流不平衡率上限（%）"),
            };
            var field = Choice("修改参数", []);
            var value = new TextBox { Header = "新值" };
            var flag = Choice("新值", ["请选择", "是", "否"]);
            var clear = new CheckBox { Content = "清空所选设备的此字段" };
            var search = new TextBox { PlaceholderText = "按目录、设备或回路筛选" };
            var selectAll = new Button { Content = "选择全部筛选结果" };
            var devices = new ListView { SelectionMode = ListViewSelectionMode.Multiple, Height = 190 };
            AutomationProperties.SetName(devices, "目标设备");
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
            ProfileField Selected() => options.FirstOrDefault(o => o.Label == field.SelectedItem as string).Field;
            void SwitchKind()
            {
                var feeder = kind.SelectedItem as string == "高压回路";
                field.ItemsSource = options.Where(o => new ProfileChange(o.Field, "").IsFeeder == feeder)
                    .Select(o => o.Label).ToArray();
                field.SelectedIndex = 0;
                SwitchField();
            }
            bool IsFlag() => Selected() is ProfileField.Photovoltaic or ProfileField.ExportAllowed or ProfileField.Unit;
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
            void Filter()
            {
                devices.SelectedItems.Clear();
                var feeder = new ProfileChange(Selected(), "").IsFeeder;
                var shown = keys.Where(k => k.Contains('|') == feeder &&
                    (k.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
                    DeviceProfileStore.DisplayName(k).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase))).ToArray();
                devices.ItemsSource = DeviceProfileStore.Labels(shown).Select((label, i) => new DeviceOption(shown[i], label)).ToArray();
                Refresh();
            }
            void SwitchField()
            {
                if (field.SelectedIndex < 0) return;
                clear.Visibility = Selected() == ProfileField.Unit ? Visibility.Collapsed : Visibility.Visible;
                clear.IsChecked = false;
                value.Text = "";
                value.PlaceholderText = Selected() == ProfileField.Upstream ? "填写完整回路名" : "填写大于零的数字";
                value.Visibility = IsFlag() ? Visibility.Collapsed : Visibility.Visible;
                flag.Visibility = IsFlag() ? Visibility.Visible : Visibility.Collapsed;
                flag.ItemsSource = Selected() == ProfileField.Unit ? new[] { "请选择", "kV", "V" } : Selected() == ProfileField.ExportAllowed
                    ? new[] { "请选择", "允许", "禁止" } : new[] { "请选择", "是", "否" };
                flag.SelectedIndex = 0;
                Filter();
            }
            search.TextChanged += (_, _) => Filter();
            selectAll.Click += (_, _) => devices.SelectAll();
            SwitchKind();
            kind.SelectionChanged += (_, _) => SwitchKind();
            field.SelectionChanged += (_, _) => SwitchField();
            devices.SelectionChanged += (_, _) => Refresh();
            flag.SelectionChanged += (_, _) => Refresh();
            value.TextChanged += (_, _) => Refresh();
            clear.Click += (_, _) => Refresh();
            dialog.Content = new ScrollViewer
            {
                Content = new StackPanel { Spacing = 8, Children = { kind, field, value, flag, clear, search, selectAll, devices, status } },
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
                    DeviceProfileStore.ApplyBatch(input, devices.SelectedItems.Cast<DeviceOption>().Select(item => item.Key).ToArray(),
                        new ProfileChange(Selected(), next ?? ""));
                    e.Cancel = false;
                }
                catch (ArgumentException ex) { status.Text = ex.Message; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    status.Text = "保存失败，未应用更改。请检查档案和目录权限。";
                }
            };
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            dialog.Content = "无法读取输入目录，请检查路径和权限。";
            dialog.PrimaryButtonText = "";
            await dialog.ShowAsync();
            return false;
        }
        finally { _editingDevice = false; }
    }
}
