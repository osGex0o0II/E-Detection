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
            var device = Choice("设备", keys);
            var source = Choice("接入光伏", ["未知", "是", "否"]);
            var export = Choice("允许反送", ["未知", "允许", "禁止"]);
            var upstream = new TextBox { Header = "已确认的上游回路（可选）", PlaceholderText = "填写高压表头中 -Uab 之前的完整名称" };
            var voltage = new TextBox { Header = "额定电压（kV）", PlaceholderText = "按已确认的电压等级填写，未知请留空" };
            var low = new StackPanel { Spacing = 12, Children = { source, export, upstream } };
            var info = new TextBlock { Text = "每次保存一台。切换设备会重新载入已保存的值，全部留空或选未知可清除档案。", TextWrapping = TextWrapping.Wrap };
            void LoadSelection()
            {
                if (device.SelectedItem is not string key) return;
                profiles.TryGetValue(key, out var profile);
                var feeder = key.Contains('|');
                low.Visibility = feeder ? Visibility.Collapsed : Visibility.Visible;
                voltage.Visibility = feeder ? Visibility.Visible : Visibility.Collapsed;
                voltage.Text = profile?.RatedVoltageKv?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
                source.SelectedIndex = Index(profile?.Photovoltaic);
                export.SelectedIndex = Index(profile?.ExportAllowed);
                upstream.Text = profile?.VerifiedUpstream ?? "";
            }
            device.SelectionChanged += (_, _) => LoadSelection();
            LoadSelection();
            dialog.Content = new ScrollViewer
            {
                Content = new StackPanel { Spacing = 12, Children = { device, low, voltage, info } },
            };
            dialog.PrimaryButtonText = "保存";
            dialog.PrimaryButtonClick += (_, e) =>
            {
                if (!vm.CanEditRunConfiguration || vm.InputDirectory != input || device.SelectedItem is not string key)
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
                        var text = voltage.Text.Trim();
                        decimal? rated = null;
                        if (text.Length > 0)
                        {
                            if (!decimal.TryParse(text, System.Globalization.NumberStyles.AllowDecimalPoint,
                                System.Globalization.CultureInfo.InvariantCulture, out var value) || value <= 0)
                            {
                                e.Cancel = true;
                                info.Text = "请输入大于零的电压等级（kV），小数点用 . 表示。未知请留空。";
                                return;
                            }
                            rated = value;
                        }
                        profile = new DeviceProfile(RatedVoltageKv: rated);
                    }
                    else
                    {
                        profile = new DeviceProfile(Flag(source.SelectedIndex), Flag(export.SelectedIndex),
                            string.IsNullOrWhiteSpace(upstream.Text) ? null : upstream.Text.Trim());
                    }
                    DeviceProfileStore.Save(input, key, profile);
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
