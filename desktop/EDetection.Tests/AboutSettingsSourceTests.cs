using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class AboutSettingsSourceTests
{
    [Fact]
    public void AboutSurfaceBindsVersionBuildSystemHardwareAndProjectActions()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        foreach (var binding in new[]
                 {
                     "About.ProductVersion",
                     "About.CommitText",
                     "About.BuildDateText",
                     "About.RuntimeText",
                     "About.OsName",
                     "About.OsVersionText",
                     "About.OsBuildText",
                     "About.CpuName",
                     "About.CpuCores",
                     "About.Memory",
                     "About.Architecture",
                     "About.InstallMode",
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", xaml);
        }

        // The visible layer no longer repeats build configuration or the
        // technical details paragraph; the copy command still keeps both.
        Assert.DoesNotContain("{Binding About.ConfigurationText}", xaml);
        Assert.DoesNotContain("{Binding About.TechnicalDetails}", xaml);
        Assert.DoesNotContain("AboutTechnicalDetailsText", xaml);

        foreach (var id in new[]
                 {
                     "AboutVersionText",
                     "AboutBuildText",
                     "AboutBuildDateText",
                     "AboutRuntimeText",
                     "AboutOsText",
                     "AboutCpuText",
                     "AboutMemoryText",
                     "AboutArchitectureText",
                     "AboutInstallModeText",
                 })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{id}\"", xaml);
        }

        Assert.DoesNotContain("NavigateUri=\"https://github.com/osGex0o0II/E-Detection\"", xaml);
        Assert.Contains("Click=\"OpenProjectAddress_Click\"", xaml);
        Assert.Contains("x:Name=\"AboutTopGrid\"", xaml);
        Assert.Contains("x:Name=\"AboutIdentityPanel\"", xaml);
        Assert.Contains("x:Name=\"AboutProjectPanel\"", xaml);
        Assert.Contains("x:Name=\"AboutRepositoryLink\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"打开项目地址\"", xaml);
        Assert.Contains("x:Name=\"AboutCheckForUpdatesButton\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"UpdateCheckStatus\"", xaml);

        // The Octocat keeps its official 24x24 geometry inside a 20 DIP
        // Viewbox.  A PathIcon used to clip it into a dark rounded square.
        Assert.Contains("<Viewbox Width=\"20\" Height=\"20\" Stretch=\"Uniform\">", xaml);
        Assert.Contains("<Path Width=\"24\"", xaml);
        Assert.Contains("Height=\"24\"", xaml);
        Assert.Contains("Data=\"F0 M12 .297c", xaml);
        Assert.DoesNotContain("<PathIcon", xaml);
        Assert.DoesNotContain("Foreground=\"{ThemeResource TextFillColorPrimaryBrush}\"", xaml.Substring(
            xaml.IndexOf("<Viewbox", StringComparison.Ordinal),
            240));

        // Project actions are two equal peers: side by side on a wide pane and
        // full-width rows when stacked.  Both use the same style.
        Assert.Contains("x:Name=\"AboutProjectActions\"", xaml);
        Assert.Contains("x:Key=\"AboutActionButtonStyle\"", xaml);
        Assert.Contains("Style=\"{StaticResource AboutActionButtonStyle}\"", xaml);
        Assert.DoesNotContain("Orientation=\"Vertical\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"检查更新\"", xaml);
        Assert.Contains("Text=\"检查更新\"", xaml);
        Assert.Contains("Text=\"项目地址\"", xaml);
        Assert.Contains("完成后只打开所在文件夹，不会自动运行安装器", xaml);
        Assert.DoesNotContain("检查并下载更新", xaml);

        // The standalone links/update card and its extra actions are gone.
        Assert.DoesNotContain("AboutIssuesLink", xaml);
        Assert.DoesNotContain("AboutReleasesLink", xaml);
        Assert.DoesNotContain("AboutLinksGrid", xaml);
        Assert.DoesNotContain("AboutLinksCell", xaml);
        Assert.DoesNotContain("AboutLinksUpdateCell", xaml);
        Assert.DoesNotContain("AboutLinksActionsPanel", xaml);
        Assert.DoesNotContain("https://github.com/osGex0o0II/E-Detection/issues", xaml);
        Assert.DoesNotContain("https://github.com/osGex0o0II/E-Detection/releases", xaml);
        Assert.DoesNotContain("链接与更新", xaml);
        Assert.DoesNotContain("问题反馈", xaml);
        Assert.DoesNotContain("打开发布页面", xaml);
    }

    [Fact]
    public void AboutDiagnosticsCardKeepsTheExpectedAutomationNames()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");

        Assert.Contains("x:Name=\"AboutDiagnosticsCard\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"AboutHealthSummary\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"AboutRefreshDiagnosticsButton\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"AboutCopyDiagnosticsButton\"", xaml);
        Assert.DoesNotContain("AboutDiagnosticsExpander", xaml);
        Assert.DoesNotContain("AboutTechnicalInfoExpander", xaml);
        Assert.Contains("Command=\"{Binding RefreshAboutDiagnosticsCommand}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"刷新诊断\"", xaml);
        Assert.Contains("Command=\"{Binding CopyAboutDiagnosticsCommand}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"复制诊断信息\"", xaml);
        Assert.Contains("Command=\"{Binding CheckConnectivityCommand}\"", xaml);
        Assert.Contains("x:Name=\"AboutConnectivityCheckButton\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"PoetryConnectivityStatus\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"诗词服务连接状态\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"GitHubConnectivityStatus\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"GitHub 连接状态\"", xaml);
        Assert.Contains("private void RefreshAboutDiagnostics()", commands);
        Assert.Contains("RefreshDesktopHealth();", commands);
        Assert.Contains("About.Refresh();", commands);
    }

    [Fact]
    public void AboutBuildMetadataLivesInTheVisibleTechnicalInfoSection()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var mainCard = Regex.Match(
            xaml,
            @"<Grid x:Name=""AboutBuildGrid""[\s\S]*?</Grid>").Value;
        var technical = Regex.Match(
            xaml,
            @"<Grid x:Name=""AboutTechnicalGrid""[\s\S]*?</Grid>").Value;

        Assert.NotEmpty(mainCard);
        Assert.NotEmpty(technical);
        Assert.Contains("About.ProductVersion", mainCard);
        Assert.Contains("About.InstallMode", mainCard);
        Assert.DoesNotContain("About.CommitText", mainCard);
        Assert.DoesNotContain("About.RuntimeText", mainCard);
        Assert.DoesNotContain("About.ProcessArchitectureText", mainCard);
        foreach (var binding in new[]
                 {
                     "About.CommitText",
                     "About.BuildDateText",
                     "About.RuntimeText",
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", technical);
        }

        Assert.DoesNotContain("About.ConfigurationText", technical);
        Assert.DoesNotContain("About.ProcessArchitectureText", technical);
        Assert.DoesNotContain("About.TechnicalDetails", technical);
        Assert.DoesNotContain("AboutConfigurationCell", technical);
        Assert.DoesNotContain("AboutProcessArchitectureCell", technical);
        Assert.DoesNotContain("Visibility=\"Collapsed\"", technical);
    }

    [Fact]
    public void AboutDiagnosticsShowOnlyTheFourImportantHealthRowsAndTheInfoBar()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var diagnostics = Regex.Match(
            xaml,
            @"<Border x:Name=""AboutDiagnosticsCard""[\s\S]*?</Border>").Value;

        Assert.NotEmpty(diagnostics);
        foreach (var binding in new[]
                 {
                     "DesktopHealth.SummaryText",
                     "DesktopHealth.NotificationText",
                     "DesktopHealth.StartupText",
                     "DesktopHealth.PackageText",
                     "DesktopHealth.InstallText",
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", diagnostics);
        }

        Assert.DoesNotContain("DesktopHealth.SettingsText", diagnostics);
        Assert.DoesNotContain("DesktopHealth.BackendText", diagnostics);
        Assert.DoesNotContain("DiagnosticActionText", diagnostics);
        Assert.Contains("x:Name=\"AboutHealthGrid\"", diagnostics);
        Assert.Contains("Title=\"应用状态\"", diagnostics);
        Assert.Contains("IsOpen=\"True\"", diagnostics);
        Assert.Contains("IsClosable=\"False\"", diagnostics);
        Assert.Contains("Severity=\"{Binding DesktopHealth.Severity}\"", diagnostics);
        Assert.Contains("Text=\"连接状态\"", xaml);
        Assert.Contains("Text=\"检测连接\"", xaml);
    }

    [Fact]
    public void AboutUpdateCopyKeepsOneConfirmedActionAndMovesTrustDetailsOutOfTheStatusLine()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");

        Assert.Contains("AutomationProperties.Name=\"检查更新\"", xaml);
        Assert.Contains("Text=\"检查更新\"", xaml);
        Assert.DoesNotContain("检查并下载更新", xaml);
        Assert.Contains("完成后只打开所在文件夹，不会自动运行安装器", xaml);
        Assert.DoesNotContain("当前安装包未签名", xaml);
        Assert.DoesNotContain("自动检查、下载并校验安装包", xaml);

        Assert.Contains("检查更新失败，请稍后重试或检查网络", commands);
        Assert.Contains("发布信息缺少完整性信息", commands);
        Assert.Contains("暂时无法下载更新，已打开发布页面", commands);
        Assert.Contains("更新下载失败，已打开发布页面", commands);
        Assert.Contains("ConfirmUpdateDownloadAsync", commands);
        Assert.DoesNotContain("UpdateCheckStatus.Fail($\"{download.Message}", commands);
        Assert.DoesNotContain("该资产未标记为不可变", commands);
    }

    [Fact]
    public void AboutDataIsLazyAndUsesRegistryMemoryCounterAndRuntimeInformation()
    {
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/AboutViewModel.cs");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml.cs");
        var service = ReadSource("desktop/EDetection.Desktop.Core/Services/SystemInfoService.cs");

        Assert.Contains("EnsureLoadedAsync", viewModel);
        Assert.Contains("Task.Run(() => _systemInfo.GetSnapshot", viewModel);
        Assert.DoesNotContain("GetSnapshot(", codeBehind);
        Assert.Contains("ApplyTopGrid(singleColumn);", codeBehind);
        Assert.Contains("ApplyProjectPanel(singleColumn);", codeBehind);
        Assert.Contains("Grid.SetRow(AboutTechnicalInfoSection, singleColumn ? 1 : 0);", codeBehind);
        Assert.Contains("Grid.SetRow(AboutProjectPanel, singleColumn ? 2 : 1);", codeBehind);
        Assert.Contains("AboutProjectActions.ColumnDefinitions[1].Width", codeBehind);
        Assert.DoesNotContain("Orientation.Vertical", codeBehind);
        Assert.Contains("ApplyGridColumns(", codeBehind);
        Assert.Contains("AboutHealthGrid,", codeBehind);
        Assert.DoesNotContain("ApplyLinksGrid", codeBehind);
        Assert.Contains("AboutSection.EnsureLoaded();", responsive);
        Assert.Contains("Registry.LocalMachine", service);
        Assert.Contains("GlobalMemoryStatusEx", service);
        Assert.Contains("RuntimeInformation.OSArchitecture", service);
        Assert.Contains("Unknown = \"未知\"", service);
    }

    [Fact]
    public void AboutDoesNotUseWmiOrExposePersonalIdentifiers()
    {
        var sources = string.Join(
            "\n",
            ReadSource("desktop/EDetection.Desktop.Core/Services/SystemInfoService.cs"),
            ReadSource("desktop/EDetection.Desktop/ViewModels/AboutViewModel.cs"),
            ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml"));

        foreach (var forbidden in new[]
                 {
                     "System.Management",
                     "ManagementObject",
                     "Win32_ComputerSystem",
                     "Environment.UserName",
                     "Environment.MachineName",
                     "NetworkInterface",
                     "GetPhysicalAddress",
                     "SerialNumber",
                 })
        {
            Assert.DoesNotContain(forbidden, sources);
        }
    }

    [Fact]
    public void AboutShowsLoadingPlaceholderBeforeContentAndHasNoDuplicateTitle()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/AboutViewModel.cs");

        Assert.Contains("x:Name=\"AboutLoadingPanel\"", xaml);
        Assert.Contains("Visibility=\"{Binding About.LoadingVisibility}\"", xaml);
        Assert.Contains("x:Name=\"AboutContentPanel\"", xaml);
        Assert.Contains("Visibility=\"{Binding About.ContentVisibility}\"", xaml);
        Assert.DoesNotContain("AboutSectionTitle", xaml);
        Assert.DoesNotContain("Text=\"关于\"", xaml);
        Assert.Contains("Text=\"应用信息\"", xaml);
        Assert.Contains("LoadingVisibility", viewModel);
        Assert.Contains("ContentVisibility", viewModel);
        Assert.Contains("_hasAppliedData = true;", viewModel);
    }

    [Fact]
    public void AboutMaintenanceOwnsResetAndSecretCleanup()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var maintenance = Regex.Match(
            settings,
            @"<StackPanel x:Name=""AboutMaintenanceSection""[\s\S]*?</StackPanel>\s*</StackPanel>").Value;

        Assert.NotEmpty(maintenance);
        Assert.Contains("x:Name=\"ResetSettingsCard\"", maintenance);
        Assert.Contains("x:Name=\"ClearSavedSecretsCard\"", maintenance);
        Assert.Contains("Click=\"ResetSettings_Click\"", maintenance);
        Assert.Contains("Click=\"ClearSavedSecrets_Click\"", maintenance);
        Assert.Contains("AutomationProperties.Name=\"重置设置\"", maintenance);
        Assert.Contains("AutomationProperties.Name=\"清除已保存的密钥\"", maintenance);
    }

    [Fact]
    public void AboutSurfaceWrapsAndDoesNotUseFixedSizeRows()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var content = Regex.Replace(
            xaml,
            @"<StackPanel x:Name=""AboutLoadingPanel""[\s\S]*?</StackPanel>",
            "");
        content = Regex.Replace(
            content,
            @"<Viewbox MaxWidth=""48""[\s\S]*?</Viewbox>",
            "");
        // The GitHub mark is the one deliberate 20 DIP square, rendered from
        // the official 24x24 Path inside a Viewbox.
        content = Regex.Replace(
            content,
            @"<Viewbox Width=""20""[\s\S]*?</Viewbox>",
            "");
        // A one-pixel divider is layout chrome, not a fixed-size text row.
        content = Regex.Replace(content, @"\bHeight=""1""", "");
        // The wide About grid deliberately parks its unused third row at zero.
        content = Regex.Replace(content, @"<RowDefinition Height=""0""\s*/>", "");

        Assert.DoesNotMatch(@"\bWidth=""\d+""", content);
        Assert.DoesNotMatch(@"\bHeight=""\d+""", content);
        Assert.True(
            Regex.Matches(xaml, "TextWrapping=\"WrapWholeWords\"").Count >= 18,
            "About text rows must wrap at 200% text scaling.");
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
