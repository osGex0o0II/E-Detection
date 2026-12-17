using EDetection.Domain;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private bool _editingDevice;

    private async void EditDeviceProfile_Click(object sender, RoutedEventArgs args)
    {
        if (_editingDevice || ViewModel is not { CanEditRunConfiguration: true } vm)
        {
            return;
        }
        var input = vm.InputDirectory;
        var dialog = new ContentDialog
        {
            Title = "设备档案",
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            CloseButtonText = "关闭",
        };
        _editingDevice = true;
        try
        {
            var keys = Directory.Exists(input) ? await Task.Run(() => DeviceProfileStore.Discover(input)) : [];
            if (keys.Length == 0)
            {
                dialog.Content = "请先在工作台选择包含变压器或高压日报的输入目录。";
                await dialog.ShowAsync();
                return;
            }
            var profiles = DeviceProfiles.Load(DeviceProfileStore.PathFor(input));
            var types = keys.Select(k => k.Contains('|') ? "高压回路" : "变压器").Distinct().ToArray();
            var kind = Choice("设备类型", types);
            var search = new TextBox { PlaceholderText = "搜索设备、回路或所在目录" };
            var device = Choice("选择设备", []);
            var visible = Array.Empty<string>();
            string? SelectedKey() => device.SelectedIndex >= 0 && device.SelectedIndex < visible.Length
                ? visible[device.SelectedIndex] : null;
            var source = Choice("接入光伏", ["未知", "是", "否"]);
            var export = Choice("允许反送", ["未知", "允许", "禁止"]);
            var upstream = new TextBox { Header = "已确认的上游回路（可选）", PlaceholderText = "填写高压表头中 -Uab 之前的完整名称" };
            var voltage = new TextBox { Header = "额定电压（kV）", PlaceholderText = "按已确认的电压等级填写，未知请留空" };
            var unit = Choice("日报电压单位", ["kV", "V"]);
            var fields = new (ProfileField Field, TextBox Box)[]
            {
                (ProfileField.MinimumKv, new() { Header = "线电压下限（kV）" }),
                (ProfileField.MaximumKv, new() { Header = "线电压上限（kV）" }),
                (ProfileField.MaximumA, new() { Header = "每相电流上限（A）" }),
                (ProfileField.VoltageDeviation, new() { Header = "电压不平衡率上限（%）" }),
                (ProfileField.CurrentDeviation, new() { Header = "电流不平衡率上限（%）" }),
            };
            var high = new StackPanel
            {
                Spacing = 8,
                Children = { unit, voltage,
                new TextBlock { Text = "阈值留空时不检测该项。电压阈值始终按 kV 填写。不平衡率按三相最大偏差除以均值计算。", TextWrapping = TextWrapping.Wrap } }
            };
            foreach (var field in fields) high.Children.Add(field.Box);
            var low = new StackPanel { Spacing = 12, Children = { source, export, upstream } };
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap };
            void LoadSelection()
            {
                if (SelectedKey() is not string key)
                {
                    dialog.IsPrimaryButtonEnabled = false;
                    high.Visibility = low.Visibility = Visibility.Collapsed;
                    info.Text = "没有匹配的设备。";
                    return;
                }
                dialog.IsPrimaryButtonEnabled = true;
                info.Text = "只保存当前设备。请先保存再切换设备。";
                profiles.TryGetValue(key, out var profile);
                var feeder = key.Contains('|');
                low.Visibility = feeder ? Visibility.Collapsed : Visibility.Visible;
                high.Visibility = feeder ? Visibility.Visible : Visibility.Collapsed;
                voltage.Text = profile?.RatedVoltageKv?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
                var limits = profile?.Limits;
                unit.SelectedIndex = limits?.InputInVolts == true ? 1 : 0;
                decimal?[] values = [limits?.MinimumKv, limits?.MaximumKv, limits?.MaximumA,
                    limits?.VoltageDeviationPercent, limits?.CurrentDeviationPercent];
                for (var i = 0; i < fields.Length; i++)
                    fields[i].Box.Text = values[i]?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
                source.SelectedIndex = Index(profile?.Photovoltaic);
                export.SelectedIndex = Index(profile?.ExportAllowed);
                upstream.Text = profile?.VerifiedUpstream ?? "";
            }
            void Filter()
            {
                visible = keys.Where(k => k.Contains('|') == (kind.SelectedItem as string == "高压回路")
                    && k.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
                device.ItemsSource = visible.Select(k => k.Replace("|", "  ›  ") + (profiles.ContainsKey(k) ? " · 已设置" : "")).ToArray();
                device.SelectedIndex = visible.Length == 0 ? -1 : 0;
                LoadSelection();
            }
            device.SelectionChanged += (_, _) => LoadSelection();
            kind.SelectionChanged += (_, _) => Filter();
            search.TextChanged += (_, _) => Filter();
            Filter();
            dialog.Content = new ScrollViewer
            {
                Content = new StackPanel { Spacing = 12, Children = { kind, search, device, low, high, info } },
            };
            dialog.PrimaryButtonText = "保存";
            dialog.PrimaryButtonClick += (_, e) =>
            {
                if (!vm.CanEditRunConfiguration || vm.InputDirectory != input || SelectedKey() is not string key)
                {
                    e.Cancel = true;
                    info.Text = "检测状态或输入目录已改变，请关闭后重新打开。";
                    return;
                }
                try
                {
                    DeviceProfile profile;
                    if (key.Contains('|'))
                    {
                        profile = new DeviceProfile(RatedVoltageKv: ProfileChange.ParseVoltage(voltage.Text));
                        profile = new ProfileChange(ProfileField.Unit, (string)unit.SelectedItem).Apply(profile);
                        foreach (var field in fields)
                            profile = new ProfileChange(field.Field, field.Box.Text).Apply(profile);
                    }
                    else
                    {
                        profile = new DeviceProfile(Flag(source.SelectedIndex), Flag(export.SelectedIndex),
                            string.IsNullOrWhiteSpace(upstream.Text) ? null : upstream.Text.Trim());
                    }
                    DeviceProfileStore.Save(input, key, profile);
                }
                catch (ArgumentException ex)
                {
                    e.Cancel = true;
                    info.Text = ex.Message;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    e.Cancel = true;
                    info.Text = "设备档案保存失败，请核对文件格式及写入权限。";
                }
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        {
            dialog.Content = "无法读取输入目录或设备档案，请检查路径、权限和文件格式。";
            dialog.PrimaryButtonText = "";
            await dialog.ShowAsync();
        }
        finally
        {
            _editingDevice = false;
        }
    }

    private static ComboBox Choice(string label, string[] choices) =>
        new() { Header = label, ItemsSource = choices, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };

    private static int Index(bool? value) => value switch { true => 1, false => 2, _ => 0 };
    private static bool? Flag(int index) => index switch { 1 => true, 2 => false, _ => null };
}
