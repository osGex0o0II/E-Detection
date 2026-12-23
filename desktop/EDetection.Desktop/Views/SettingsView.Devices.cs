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
    private bool _profileDirty;
    private bool _profileStale;
    internal bool HasPendingProfile => _profileDirty;

    internal void InvalidateProfiles(bool visible)
    {
        _profileStale = true;
        if (!visible || !ProfileEditor.IsLoaded || _profileDirty || _editingDevice) return;
        if (ProfileEditor.Children.Count == 0 || _profileInput != ViewModel?.InputDirectory)
            _ = LoadProfilesAsync();
    }

    private async void BatchProfiles_Click(object sender, RoutedEventArgs args)
    {
        if (await EditProfilesBatchAsync()) await LoadProfilesAsync();
    }

    private async void ProfileEditor_Loaded(object sender, RoutedEventArgs args)
    {
        if (!_profileDirty && (_profileStale || _profileInput != ViewModel?.InputDirectory || ProfileEditor.Children.Count == 0))
            await LoadProfilesAsync();
    }

    private async Task LoadProfilesAsync()
    {
        if (ViewModel is not { } vm) return;
        var request = ++_profileRequest;
        var input = vm.InputDirectory;
        _profileDirty = false;
        _profileStale = false;
        _profileInput = input;
        ProfileEditor.Children.Clear();
        DeviceProfilesButton.IsEnabled = false;
        ProfileStatus.Text = "正在识别设备…";
        try
        {
            var keys = await Task.Run(() => Directory.Exists(input) ? DeviceProfileStore.Discover(input) : Array.Empty<string>());
            if (request != _profileRequest || input != vm.InputDirectory) return;
            var profiles = string.IsNullOrWhiteSpace(input) ? new Dictionary<string, DeviceProfile>() :
                DeviceProfiles.Load(DeviceProfileStore.PathFor(input));
            if (keys.Length == 0 && profiles.Count == 0)
            {
                ProfileStatus.Text = "在工作台选择日报目录后，可直接设置变压器和高压回路。";
                return;
            }
            var count = keys.Count(k => k.Contains('|'));
            ProfileStatus.Text = $"变压器 {keys.Length - count} 台 · 高压回路 {count} 条";
            DeviceProfilesButton.IsEnabled = keys.Length > 0;
            var commit = new Button { Content = "保存档案" };
            var reset = new Button { Content = "还原" };

            var types = keys.Select(k => k.Contains('|') ? "高压回路" : "变压器").Distinct().ToArray();
            const string savedScope = "已保存档案";
            var scopes = new List<string>();
            if (types.Contains("变压器")) scopes.AddRange((string[])["变压器", "光伏与特殊设备"]);
            if (types.Contains("高压回路")) scopes.AddRange((string[])["高压回路", "高压默认阈值"]);
            var showSaved = keys.Length == 0;
            var kind = new RadioButtons { ItemsSource = scopes, MaxColumns = 2, SelectedIndex = showSaved ? -1 : 0 };
            var saved = new Button();
            void UpdateCount()
            {
                saved.Content = showSaved ? "返回设备" : $"已保存（{profiles.Count}）";
                if (keys.Length == 0) ProfileStatus.Text = $"已保存 {profiles.Count} 份档案 · 当前目录未发现日报";
            }
            UpdateCount();
            var directory = new TextBlock { Text = input, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.75 };
            ToolTipService.SetToolTip(directory, input);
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
            var filling = false;
            void LoadSelection()
            {
                filling = true;
                _profileDirty = false;
                kind.IsEnabled = device.IsEnabled = search.IsEnabled = saved.IsEnabled = true;
                DeviceProfilesButton.IsEnabled = keys.Length > 0;
                reset.IsEnabled = false;
                if (SelectedKey() is not string key)
                {
                    commit.IsEnabled = false;
                    high.Visibility = low.Visibility = Visibility.Collapsed;
                    info.Text = showSaved && profiles.Count == 0
                        ? "此目录尚无档案。选择设备并保存后，可在这里查看。" : "没有匹配的设备。";
                    filling = false;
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
            void Filter(string? preferred = null)
            {
                var scope = showSaved ? savedScope : kind.SelectedItem as string ?? scopes[0];
                UpdateCount();
                var defaults = scope == "高压默认阈值";
                device.Header = scope == savedScope ? "选择档案" : "选择设备";
                search.Visibility = device.Visibility = defaults ? Visibility.Collapsed : Visibility.Visible;
                IEnumerable<string> candidates = scope == savedScope
                    ? profiles.Keys.Order(StringComparer.OrdinalIgnoreCase)
                    : scope == "光伏与特殊设备" ? keys.Where(k => !k.Contains('|') &&
                        profiles.TryGetValue(k, out var profile) && (profile.Photovoltaic == true ||
                            profile.ExportAllowed != null || !string.IsNullOrWhiteSpace(profile.VerifiedUpstream)))
                    : keys.Where(k => k.Contains('|') == (scope == "高压回路"));
                var query = search.Text.Trim();
                visible = defaults ? [DeviceProfiles.Defaults] : candidates.Where(k =>
                    k.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    DeviceProfileStore.DisplayName(k).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
                var labels = DeviceProfileStore.Labels(visible);
                device.ItemsSource = labels.Select((label, i) => label +
                    (scope == savedScope && visible[i] != DeviceProfiles.Defaults && !keys.Contains(visible[i], StringComparer.OrdinalIgnoreCase)
                        ? " · 未在当前日报中找到" : scope != savedScope && profiles.ContainsKey(visible[i]) ? " · 已保存" : "")).ToArray();
                device.SelectedIndex = defaults || preferred == null ? (visible.Length == 0 ? -1 : 0) :
                    Array.FindIndex(visible, k => StringComparer.OrdinalIgnoreCase.Equals(k, preferred));
                LoadSelection();
                if (scope == "光伏与特殊设备" && visible.Length == 0 && query.Length == 0)
                    info.Text = "请先在变压器中设置光伏接入、反送或上游回路并保存。";
            }
            saved.Click += (_, _) =>
            {
                var key = SelectedKey();
                search.Text = "";
                showSaved = !showSaved;
                kind.Visibility = showSaved ? Visibility.Collapsed : Visibility.Visible;
                Filter(key);
                if (SelectedKey() == null && visible.Length > 0)
                    info.Text = "此范围不含原设备，请重新选择。";
            };
            device.SelectionChanged += (_, _) => LoadSelection();
            kind.SelectionChanged += (_, _) =>
            {
                search.Text = "";
                Filter();
            };
            search.TextChanging += (_, _) => Filter();
            Filter();
            void Changed()
            {
                if (filling) return;
                _profileDirty = true;
                kind.IsEnabled = device.IsEnabled = search.IsEnabled = saved.IsEnabled = DeviceProfilesButton.IsEnabled = false;
                reset.IsEnabled = true;
                info.Text = "更改尚未保存。保存或还原后可切换设备。";
            }
            foreach (var item in fields) item.Box.TextChanging += (_, _) => Changed();
            voltage.TextChanging += (_, _) => Changed();
            upstream.TextChanging += (_, _) => Changed();
            foreach (var item in new[] { unit, source, export }) item.SelectionChanged += (_, _) => Changed();
            reset.Click += (_, _) => LoadSelection();
            ProfileEditor.Children.Add(directory);
            saved.VerticalAlignment = VerticalAlignment.Bottom;
            if (keys.Length > 0)
            {
                ProfileEditor.Children.Add(kind);
                ProfileEditor.Children.Add(saved);
            }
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

                    info.Text = "检测状态或输入目录已改变，请重新进入设备档案。";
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
                    profiles = DeviceProfiles.Load(DeviceProfileStore.PathFor(input));
                    UpdateCount();
                    Filter(key);
                    info.Text = profiles.ContainsKey(key) ? "设备档案已保存。" :
                        visible.Length == 0 ? "已清除档案，当前列表为空。" :
                        SelectedKey() == null ? "已清除档案，请重新选择。" : "已清除当前档案。";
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
