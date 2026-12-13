using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class SettingsRedesignContractTests
{
    [Fact]
    public void FeedbackUsesAZeroMeasureOverlayBelowTheHeader()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var feedback = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Feedback.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");

        var header = Regex.Match(
            xaml,
            @"<Border x:Name=""SettingsHeaderBand""[\s\S]*?</Border>").Value;
        var layer = Regex.Match(
            xaml,
            @"<Canvas x:Name=""SettingsFeedbackLayer""[\s\S]*?</Canvas>").Value;
        var infoBar = Regex.Match(
            xaml,
            @"<InfoBar x:Name=""SettingsFeedbackBar""[\s\S]*?/>").Value;

        Assert.NotEmpty(header);
        Assert.NotEmpty(layer);
        Assert.NotEmpty(infoBar);
        Assert.DoesNotContain("SettingsFeedbackBar", header);
        Assert.Contains(infoBar, layer, StringComparison.Ordinal);
        Assert.Contains("Grid.Row=\"1\"", layer);
        Assert.Contains("HorizontalAlignment=\"Left\"", infoBar);
        Assert.Contains("VerticalAlignment=\"Top\"", infoBar);
        Assert.DoesNotContain("Grid.Row=\"1\"", infoBar);
        Assert.DoesNotContain("Grid.ColumnSpan=\"3\"", infoBar);

        // The overlay must never become a measured header row, and the code
        // must position it with Canvas attached properties at runtime.
        Assert.Contains("SizeChanged=\"SettingsPageBody_SizeChanged\"", xaml);
        Assert.Contains("UpdateFeedbackOverlayPlacement", feedback);
        Assert.Contains("Canvas.SetLeft(", feedback);
        Assert.Contains("Canvas.SetTop(", feedback);
        Assert.Contains("SettingsPageBody.ActualWidth", feedback);
        Assert.Contains("DismissSettingsFeedback();", behind);

        Assert.Contains("TimeSpan.FromSeconds(8)", feedback);
        Assert.Contains("TimeSpan.FromSeconds(12)", feedback);
        Assert.Contains("DispatcherQueue.CreateTimer()", feedback);
        Assert.Contains("IsSettingsFeedbackOpen", feedback);
        Assert.Contains("SettingsFeedbackVersion", feedback);
        Assert.Contains("PointerEntered", feedback);
        Assert.Contains("PointerExited", feedback);
        Assert.Contains("GotFocus", feedback);
        Assert.Contains("LostFocus", feedback);
        Assert.Contains("DisposeSettingsFeedback", feedback);
        Assert.Contains("public partial int SettingsFeedbackVersion", properties);
    }

    [Fact]
    public void DesktopNotificationsUseOneCompactFourColumnCard()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var status = ReadSource("desktop/EDetection.Desktop/Controls/InlineStatusRow.xaml.cs");

        var card = Regex.Match(
            xaml,
            @"<controls:SettingsCard x:Name=""DesktopNotificationCard""[\s\S]*?</controls:SettingsCard>").Value;

        Assert.NotEmpty(card);
        Assert.Single(Regex.Matches(xaml, "x:Name=\"DesktopNotificationCard\"").Cast<System.Text.RegularExpressions.Match>());
        Assert.DoesNotContain("Header=\"桌面通知测试\"", xaml);
        Assert.Contains("x:Name=\"DesktopNotificationActionGrid\"", card);
        Assert.Equal(4, Regex.Matches(card, "<ColumnDefinition ").Count);
        Assert.Contains("CollapseWhenIdle=\"True\"", card);
        Assert.Contains("AutomationProperties.AutomationId=\"DesktopNotificationTestStatus\"", card);
        Assert.Contains("AutomationProperties.Name=\"桌面通知\"", card);

        Assert.Contains("ApplyDesktopNotificationLayout(", responsive);
        Assert.Contains("effectiveWidth < NotificationCompactBreakpoint", responsive);
        Assert.Contains("Grid.SetRow(child, stack ? index : 0);", responsive);
        Assert.DoesNotContain("ApplyActionGridLayout", responsive);

        Assert.Contains("CollapseWhenIdleProperty", status);
        Assert.Contains("Visibility.Collapsed", status);
        Assert.Contains("new PropertyMetadata(false", status);
    }

    [Fact]
    public void PushChannelsHaveUniqueNamesAndDirectPriorityAndGroupFields()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var model = ReadSource("desktop/EDetection.Desktop.Core/Models/PushChannelSettings.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.PushChannels.cs");
        var item = ReadSource("desktop/EDetection.Desktop/ViewModels/PushChannelItemViewModel.cs");

        Assert.DoesNotContain("<Expander", xaml);
        Assert.DoesNotContain("NtfyAdvancedExpander", xaml);
        Assert.DoesNotContain("BarkAdvancedExpander", xaml);
        Assert.DoesNotContain("IsAdvancedExpanded", xaml);
        Assert.DoesNotContain("NtfyAdvancedHeader", xaml);
        Assert.DoesNotContain("BarkAdvancedHeader", xaml);
        Assert.Contains("Text=\"优先级设置\"", xaml);
        Assert.Contains("Text=\"分组设置\"", xaml);
        Assert.Contains("SelectedIndex=\"{Binding PriorityIndex, Mode=TwoWay}\"", xaml);
        Assert.Contains("Text=\"{Binding Group, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"ntfy 优先级\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"Bark 分组\"", xaml);
        Assert.Contains("MaxLength=\"128\"", xaml);
        Assert.Contains("PlaceholderText=\"E-Detection\"", xaml);
        Assert.Contains("Visibility=\"{Binding NtfyVisibility}\"", xaml);
        Assert.Contains("Visibility=\"{Binding BarkVisibility}\"", xaml);
        Assert.DoesNotContain("Header=\"高级设置\"", xaml);
        Assert.DoesNotContain("PushPolicyDescription", xaml);
        Assert.DoesNotContain("可添加多个 ntfy 或 Bark 渠道", xaml);
        Assert.DoesNotContain("添加 ntfy 或 Bark 渠道后", xaml);

        Assert.Contains("GetUniqueName(", model);
        Assert.Contains("EnsureUniqueNames(result)", model);
        Assert.Contains("OrdinalIgnoreCase", model);
        Assert.Contains("MaxNameLength", model);
        Assert.Contains("GetUniqueName(", viewModel);
        Assert.Contains("_normalizingPushChannelName", viewModel);
        Assert.Contains("已添加推送渠道", viewModel);
        Assert.Contains("已删除推送渠道", viewModel);
        Assert.Contains("已自动改为", viewModel);
        Assert.DoesNotContain("IsAdvancedExpanded", item);
        Assert.DoesNotContain("NtfyAdvancedHeader", item);
        Assert.DoesNotContain("BarkAdvancedHeader", item);
        Assert.DoesNotContain("TryGetAdvancedValidationError", item);
        Assert.Contains("PriorityIndex", item);
        Assert.Contains("Group", item);
    }

    [Fact]
    public void AboutTechnicalInfoMovesBesideTheIdentityAndActionsAreEqualPeers()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var code = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml.cs");
        var appInfo = Regex.Match(
            xaml,
            @"<TextBlock Text=""应用信息""[\s\S]*?<TextBlock Text=""系统与硬件""").Value;
        var actions = Regex.Match(
            xaml,
            @"<Grid x:Name=""AboutProjectActions""[\s\S]*?</Grid>").Value;

        Assert.NotEmpty(appInfo);
        Assert.NotEmpty(actions);
        Assert.Contains("x:Name=\"AboutTechnicalInfoSection\"", appInfo);
        Assert.DoesNotContain("状态与诊断", xaml);
        Assert.DoesNotContain("AboutDiagnosticsCard", xaml);
        Assert.DoesNotContain("AboutHealthGrid", xaml);
        Assert.Contains("Grid.SetColumnSpan(AboutRuntimeCell, 2);", code);

        Assert.Contains("x:Key=\"AboutActionButtonStyle\"", xaml);
        Assert.Equal(2, Regex.Matches(actions, "Style=\"{StaticResource AboutActionButtonStyle}\"").Count);
        Assert.Contains("Click=\"OpenProjectAddress_Click\"", actions);
        Assert.Contains("Command=\"{Binding CheckForUpdatesCommand}\"", actions);
        Assert.DoesNotContain("Orientation=\"Vertical\"", xaml);
        Assert.DoesNotContain("NavigateUri=", xaml);

        Assert.Contains("Launcher.LaunchUriAsync(uri)", code);
        Assert.Contains("AboutViewModel.RepositoryUrl", code);
        Assert.Contains("Grid.SetRow(AboutTechnicalInfoSection, singleColumn ? 1 : 0);", code);
        Assert.Contains("Grid.SetRow(AboutProjectPanel, singleColumn ? 2 : 1);", code);
    }

    [Fact]
    public void SearchTargetsThePushFieldsAndAboutActions()
    {
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");

        foreach (var entry in new[]
                 {
                     "new(\"推送渠道名称\"",
                     "new(\"ntfy 优先级\"",
                     "new(\"Bark 分组\"",
                     "new(\"项目地址\"",
                     "new(\"技术信息\"",
                 })
        {
            Assert.Contains(entry, search);
        }

        Assert.DoesNotContain("new(\"高级设置\"", search);
        Assert.DoesNotContain("NtfyAdvanced", search);
        Assert.DoesNotContain("BarkAdvanced", search);
        Assert.Contains(
            "TargetName: \"AboutTechnicalInfoSection\"",
            search);
        Assert.Contains("ExpandAllForSearch: true", search);
        Assert.Contains("channel.IsExpanded = true;", navigation);
        Assert.DoesNotContain("IsAdvancedExpanded", navigation);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(
                    directory.FullName,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
