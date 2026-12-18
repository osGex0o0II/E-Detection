using EDetection.Domain;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private bool _editingDevice;

    private string? _profileInput;
    private int _profileRequest;

    private async void BatchProfiles_Click(object sender, RoutedEventArgs args)
    {
        await EditProfilesBatchAsync();
        await LoadProfilesAsync();
    }

    private async void ProfileEditor_Loaded(object sender, RoutedEventArgs args)
    {
        if (_profileInput != ViewModel?.InputDirectory || ProfileEditor.Children.Count == 0)
            await LoadProfilesAsync();
    }

    private async Task LoadProfilesAsync()
    {
        if (ViewModel is not { } vm) return;
        var request = ++_profileRequest;
        var input = vm.InputDirectory;
        _profileInput = input;
        ProfileEditor.Children.Clear();
        DeviceProfilesButton.IsEnabled = false;
        ProfileStatus.Text = "正在识别设备…";
        try
        {
            var keys = Directory.Exists(input) ? await Task.Run(() => DeviceProfileStore.Discover(input)) : [];
            if (request != _profileRequest || input != vm.InputDirectory) return;
            if (keys.Length == 0)
            {
                ProfileStatus.Text = "在工作台选择日报目录后，可直接设置变压器和高压回路。";
                return;
            }
            var count = keys.Count(k => k.Contains('|'));
            ProfileStatus.Text = $"变压器 {keys.Length - count} 台 · 高压回路 {count} 条";
            DeviceProfilesButton.IsEnabled = true;
            var commit = new Button { Content = "保存档案" };
            var reset = new Button { Content = "还原" };
            var profiles = DeviceProfiles.Load(DeviceProfileStore.PathFor(input));
            var types = keys.Select(k => k.Contains('|') ? "高压回路" : "变压器").Distinct().ToArray();
            var kind = Choice("管理范围", types.Contains("高压回路") ? ["高压默认阈值", .. types] : types);
            var search = new TextBox { Header = "查找设备", PlaceholderText = "搜索设备、回路或所在目录" };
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
            var ratings = Pair(unit, voltage);
            var high = new StackPanel
            {
                Spacing = 10,
                Children = { ratings, Pair(fields[0].Box, fields[1].Box),
                fields[2].Box, Pair(fields[3].Box, fields[4].Box) }
            };
            var low = new StackPanel { Spacing = 10, Children = { Pair(source, export), upstream } };
            var info = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var templates = Choice("阈值模板", []);
            var name = new TextBox { PlaceholderText = "新模板名称", MaxLength = 48 };
            var save = new Button { Content = "另存模板" };
            var apply = new Button { Content = "填入阈值" };
            var library = new Expander
            {
                Header = "复用阈值模板",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new StackPanel { Spacing = 8, Children = { templates, apply, name, save } }
            };
            high.Children.Add(library);
            DeviceProfile ReadLimits()
            {
                var result = new DeviceProfile();
                foreach (var field in fields)
                    result = new ProfileChange(field.Field, field.Box.Text).Apply(result);
                return result;
            }
            void Fill(FeederLimits? limits, bool placeholders = false)
            {
                decimal?[] values = [limits?.MinimumKv, limits?.MaximumKv, limits?.MaximumA,
                    limits?.VoltageDeviationPercent, limits?.CurrentDeviationPercent];
                for (var i = 0; i < fields.Length; i++)
                {
                    var text = values[i]?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
                    if (placeholders) fields[i].Box.PlaceholderText = text == "" ? "未启用" : $"继承 {text}";
                    else fields[i].Box.Text = text;
                }
            }
            void RefreshTemplates()
            {
                try
                {
                    var items = DeviceProfiles.Load(DeviceProfileStore.TemplatesPath);
                    templates.ItemsSource = items.Keys.Order().ToArray();
                    templates.SelectedIndex = items.Count > 0 ? 0 : -1;
                    apply.IsEnabled = items.Count > 0;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    library.Header = "无法读取模板，请检查文件";
                    library.IsEnabled = false;
                }
            }
            RefreshTemplates();
            save.Click += (_, _) =>
            {
                try
                {
                    DeviceProfileStore.SaveTemplate(DeviceProfileStore.TemplatesPath, name.Text, ReadLimits().Limits);
                    RefreshTemplates();
                    templates.SelectedItem = name.Text.Trim();
                    name.Text = "";
                    info.Text = "模板已保存。设备更改仍需点击保存。";
                }
                catch (ArgumentException ex) { info.Text = ex.Message; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { info.Text = "模板保存失败。"; }
            };
            apply.Click += (_, _) =>
            {
                try
                {
                    if (templates.SelectedItem is string selected &&
                        DeviceProfiles.Load(DeviceProfileStore.TemplatesPath).TryGetValue(selected, out var item))
                    {
                        Fill(item.Limits);
                        info.Text = "已填入模板中的五项阈值，请检查后保存。";
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                { info.Text = "模板读取失败。"; }
            };
            var filling = false;
            void LoadSelection()
            {
                filling = true;
                kind.IsEnabled = device.IsEnabled = search.IsEnabled = DeviceProfilesButton.IsEnabled = true;
                reset.IsEnabled = false;
                if (SelectedKey() is not string key)
                {
                    commit.IsEnabled = false;
                    high.Visibility = low.Visibility = Visibility.Collapsed;
                    info.Text = "没有匹配的设备。";
                    return;
                }
                commit.IsEnabled = true;
                info.Text = key.Contains('|') ? "留空继承目录阈值，电压限值统一使用 kV。" : "按已确认的接入情况填写，未知项可留空。";
                profiles.TryGetValue(key, out var profile);
                var defaults = key == DeviceProfiles.Defaults;
                var feeder = defaults || key.Contains('|');
                ratings.Visibility = defaults ? Visibility.Collapsed : Visibility.Visible;
                if (defaults) info.Text = "当前目录通用阈值，留空不检测。单独设置的回路优先。";
                low.Visibility = feeder ? Visibility.Collapsed : Visibility.Visible;
                high.Visibility = feeder ? Visibility.Visible : Visibility.Collapsed;
                voltage.Text = profile?.RatedVoltageKv?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
                var limits = profile?.Limits;
                unit.SelectedIndex = limits?.InputInVolts == true ? 1 : 0;
                Fill(limits);
                Fill(defaults ? null : profiles.GetValueOrDefault(DeviceProfiles.Defaults)?.Limits, true);
                source.SelectedIndex = Index(profile?.Photovoltaic);
                export.SelectedIndex = Index(profile?.ExportAllowed);
                upstream.Text = profile?.VerifiedUpstream ?? "";
                filling = false;
            }
            void Filter()
            {
                var defaults = kind.SelectedItem as string == "高压默认阈值";
                search.Visibility = device.Visibility = defaults ? Visibility.Collapsed : Visibility.Visible;
                visible = defaults ? [DeviceProfiles.Defaults] : keys.Where(k => k.Contains('|') == (kind.SelectedItem as string == "高压回路")
                    && k.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
                device.ItemsSource = visible.Select(k => k.Replace("|", "  ›  ") + (profiles.ContainsKey(k) ? " · 已设置" : "")).ToArray();
                device.SelectedIndex = visible.Length == 0 ? -1 : 0;
                LoadSelection();
            }
            device.SelectionChanged += (_, _) => LoadSelection();
            kind.SelectionChanged += (_, _) => Filter();
            search.TextChanged += (_, _) => Filter();
            Filter();
            void Changed()
            {
                if (filling) return;
                kind.IsEnabled = device.IsEnabled = search.IsEnabled = DeviceProfilesButton.IsEnabled = false;
                reset.IsEnabled = true;
                info.Text = "更改尚未保存。保存或还原后可切换设备。";
            }
            foreach (var item in fields) item.Box.TextChanging += (_, _) => Changed();
            voltage.TextChanging += (_, _) => Changed();
            upstream.TextChanging += (_, _) => Changed();
            foreach (var item in new[] { unit, source, export }) item.SelectionChanged += (_, _) => Changed();
            reset.Click += (_, _) => LoadSelection();
            ProfileEditor.Children.Add(kind);
            ProfileEditor.Children.Add(search);
            ProfileEditor.Children.Add(device);
            ProfileEditor.Children.Add(low);
            ProfileEditor.Children.Add(high);
            ProfileEditor.Children.Add(info);
            ProfileEditor.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Children = { commit, reset }
            });
            commit.Click += (_, e) =>
            {
                if (!vm.CanEditRunConfiguration || vm.InputDirectory != input || SelectedKey() is not string key)
                {

                    info.Text = "检测状态或输入目录已改变，请重新进入检测设置。";
                    return;
                }
                try
                {
                    DeviceProfile profile;
                    if (key == DeviceProfiles.Defaults) profile = ReadLimits();
                    else if (key.Contains('|'))
                    {
                        profile = ReadLimits() with { RatedVoltageKv = ProfileChange.ParseVoltage(voltage.Text) };
                        profile = new ProfileChange(ProfileField.Unit, (string)unit.SelectedItem).Apply(profile);

                    }
                    else
                    {
                        profile = new DeviceProfile(Flag(source.SelectedIndex), Flag(export.SelectedIndex),
                            string.IsNullOrWhiteSpace(upstream.Text) ? null : upstream.Text.Trim());
                    }
                    DeviceProfileStore.Save(input, key, profile);
                    profiles[key] = profile;
                    LoadSelection();
                    info.Text = "设备档案已保存。";
                }
                catch (ArgumentException ex)
                {

                    info.Text = ex.Message;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {

                    info.Text = "设备档案保存失败，请核对文件格式及写入权限。";
                }
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
        {
            if (request != _profileRequest) return;
            DeviceProfilesButton.IsEnabled = false;
            ProfileStatus.Text = "无法读取设备档案，请检查目录和文件格式。";
        }
    }

    private static Grid Pair(FrameworkElement first, FrameworkElement second)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.Children.Add(first);
        grid.Children.Add(second);
        Grid.SetColumn(second, 1);
        grid.SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < 410;
            grid.RowSpacing = narrow ? 8 : 0;
            Grid.SetColumnSpan(first, narrow ? 2 : 1);
            Grid.SetColumnSpan(second, narrow ? 2 : 1);
            Grid.SetColumn(second, narrow ? 0 : 1);
            Grid.SetRow(second, narrow ? 1 : 0);
        };
        return grid;
    }

    private static ComboBox Choice(string label, string[] choices) =>
        new() { Header = label, ItemsSource = choices, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };

    private static int Index(bool? value) => value switch { true => 1, false => 2, _ => 0 };
    private static bool? Flag(int index) => index switch { 1 => true, 2 => false, _ => null };
}
