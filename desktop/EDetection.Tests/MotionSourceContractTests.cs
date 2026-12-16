using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class MotionSourceContractTests
{
    [Fact]
    public void BackdropTint_IsTransparentSoMicaRemainsVisible()
    {
        var common = ReadSource("desktop/EDetection.Desktop/Styles/Common.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        Assert.Contains("<SolidColorBrush x:Key=\"AppPageBackdropTintBrush\" Color=\"Transparent\" />", common);
        Assert.DoesNotContain("#D9F3F3F3", common);
        Assert.DoesNotContain("#D9202020", common);
        Assert.Contains("SettingsGroupStyle\" TargetType=\"Border\">", common);
        Assert.Contains("LayerFillColorDefaultBrush", common);
        Assert.Contains("x:Name=\"Root\"", workbench);
        Assert.Contains("Background=\"Transparent\"", workbench);
        Assert.DoesNotContain("Background=\"{ThemeResource AppPageBackdropTintBrush}\"", settings);
        Assert.DoesNotContain("Opacity=\"0\"", settings);
        Assert.DoesNotContain("CompositeTransform", settings);
    }

    [Fact]
    public void DenseLists_DisableItemContainerTransitions()
    {
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var setup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");

        // Detail, runtime log and report history lists all live in the
        // workbench now; the setup rail no longer hosts a dense list.
        Assert.Equal(3, CountOccurrences(workbench, "<ListView.ItemContainerTransitions>"));
        Assert.Equal(0, CountOccurrences(setup, "<ListView.ItemContainerTransitions>"));
        Assert.Equal(3, CountOccurrences(workbench, "<TransitionCollection />")
            + CountOccurrences(setup, "<TransitionCollection />"));
        Assert.DoesNotContain("RepositionThemeTransition", workbench + setup);
    }

    [Fact]
    public void PageTransitions_KeepTheSharedHeaderStillAndMoveOnlyTheBody()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var settingsXaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        // Both pages cross-fade their surfaces over each other, so the switch
        // never collapses to an empty frame.
        Assert.Contains("OpacityTransition = new ScalarTransition", settings);
        Assert.Contains("Duration = PageEnterDuration", settings);
        Assert.Contains("Duration = PageExitDuration", settings);
        Assert.Contains("OpacityTransition = new ScalarTransition", shell);

        // The shared title/poem header never translates; only the body gets a
        // short vertical entrance/exit.  There is no horizontal slide.
        Assert.Contains("x:Name=\"SettingsPageBody\"", settingsXaml);
        Assert.Contains("private const double PageBodyEnterTranslationDistance = 10;", settings);
        Assert.Contains("private const double PageBodyExitTranslationDistance = 6;", settings);
        Assert.Contains("SettingsPageBody.TranslationTransition = new Vector3Transition", settings);
        Assert.Contains("SettingsPageBody.Translation = new Vector3(0, (float)PageBodyEnterTranslationDistance, 0);", settings);
        Assert.Contains("SettingsPageBody.Translation = new Vector3(0, -(float)PageBodyExitTranslationDistance, 0);", settings);
        Assert.DoesNotContain("SettingsRoot.Translation", settings);
        Assert.Contains("WorkbenchLayout.TranslationTransition = new Vector3Transition", shell);
        Assert.Contains("WorkbenchLayout.Translation = new Vector3(0, (float)PageBodyEnterTranslationDistance, 0);", shell);
        Assert.DoesNotContain("StatusBand.TranslationTransition", shell);
        Assert.DoesNotContain("Translation.X", settings + shell);
        Assert.DoesNotContain("PageTranslationDistance", settings + shell);
        Assert.DoesNotContain("EnableDependentAnimation", settings + shell);
        Assert.DoesNotContain("Storyboard", settings + shell);
        Assert.DoesNotContain("SettingsRootTransform", settings);
    }

    [Fact]
    public void ReducedMotion_ProbesAndUnsubscribesTheWindowsEvent()
    {
        var motion = ReadSource("desktop/EDetection.Desktop/Infrastructure/MotionSettings.cs");

        Assert.Contains("ApiInformation.IsEventPresent", motion);
        Assert.Contains("AnimationsEnabledChanged -=", motion);
        Assert.Contains("void Dispose()", motion);
        Assert.Contains("OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)", motion);
    }

    [Fact]
    public void InlineNetworkStatuses_HaveStableAutomationIds()
    {
        var pushChannels = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var row = ReadSource("desktop/EDetection.Desktop/Controls/InlineStatusRow.xaml");

        Assert.Contains("AutomationProperties.AutomationId=\"{Binding TestStatusAutomationId}\"", pushChannels);
        Assert.Contains("x:Name=\"PushChannelList\"", pushChannels);

        Assert.Contains("AutomationProperties.AutomationId=\"UpdateCheckStatus\"", about);
        Assert.DoesNotContain("AutomationProperties.AutomationId=\"UpdateDownloadStatus\"", settings + about);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryProgressDetailText\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryElapsedText\"", workbench);
        Assert.DoesNotContain("AutomationProperties.AutomationId=\"CompletionActionTitle\"", workbench);
        Assert.DoesNotContain("AutomationProperties.AutomationId=\"CompletionActionBody\"", workbench);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", row);
        var progressRingStart = row.IndexOf("<ProgressRing", StringComparison.Ordinal);
        var progressRingEnd = row.IndexOf("/>", progressRingStart, StringComparison.Ordinal);
        Assert.True(progressRingStart >= 0 && progressRingEnd > progressRingStart);
        Assert.DoesNotContain("LiveSetting", row[progressRingStart..progressRingEnd]);
    }

    [Fact]
    public void PageSwitchPoetryRotationRequiresStartupSettlementAndEffectiveVisibility()
    {
        var poetry = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Poetry.cs")
            .Replace("\r\n", "\n");
        var start = poetry.IndexOf("internal void RotatePoetryForPageChange()", StringComparison.Ordinal);
        var end = poetry.IndexOf("internal event EventHandler? PoetryCrossFadeRequested", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var rotate = poetry[start..end];

        Assert.Contains("_poetryStartupSettled", rotate);
        Assert.Contains("IsPoetryPanelEffectivelyVisible", rotate);
        Assert.Contains("_poetryStartupSettled = true;", poetry);
        Assert.Contains("TryBeginCacheRefill", poetry);
        Assert.Contains("RecordCacheRefill", poetry);
    }

    [Fact]
    public void PoetryRefresh_IsSilentAndHasNoVisibleEntryPoint()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var settingsCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var statuses = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Statuses.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var silentRefresh = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Poetry.cs");
        var combined = shell + settings + settingsCommands + statuses + properties;

        // The strip must stay decorative: no manual refresh command, no
        // "refreshed" toast and no accessibility live region that would
        // announce a silent background change.
        Assert.DoesNotContain("PoetryRefreshStatus", combined);
        Assert.DoesNotContain("RefreshPoetryStatus", combined);
        Assert.DoesNotContain("刷新诗词", combined);
        Assert.DoesNotContain("诗词已刷新", combined);
        Assert.DoesNotContain("诗词刷新状态", combined);
        Assert.DoesNotContain("已刷新", shell + settings);

        var poetryStart = shell.IndexOf("x:Name=\"PoetryPanel\"", StringComparison.Ordinal);
        var poetryEnd = shell.IndexOf("/>", poetryStart, StringComparison.Ordinal);
        Assert.True(poetryStart >= 0 && poetryEnd > poetryStart);
        Assert.DoesNotContain("LiveSetting", shell[poetryStart..poetryEnd]);
        var poetryControl = ReadSource("desktop/EDetection.Desktop/Controls/PoetryStatusView.xaml");
        Assert.Contains("AutomationProperties.LiveSetting=\"Off\"", poetryControl);

        // Keep the capability, but make it explicit that it lives off-screen.
        Assert.Contains("PrefetchPoetryStatusAsync", silentRefresh);
        Assert.Contains("IsPoetryPanelEffectivelyVisible", silentRefresh);
        Assert.Contains("ApplyPendingPoetryStatusWhileHidden", silentRefresh);
        Assert.Contains("PoetryVisibleUpdateTracker", silentRefresh);
    }

    [Fact]
    public void PoetryRefresh_AppliesPendingOffScreenBeforeRestoringTheWindow()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var mainWindow = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");

        var trayStart = mainWindow.IndexOf("private void ShowFromTray()", StringComparison.Ordinal);
        var capture = mainWindow.IndexOf(
            "var wasHidden = PoetryPanelRestorePolicy.IsWindowHidden(",
            trayStart,
            StringComparison.Ordinal);
        var clearFlag = mainWindow.IndexOf(
            "_isHiddenToTray = false;",
            capture,
            StringComparison.Ordinal);
        var apply = mainWindow.IndexOf(
            "ApplyPendingPoetryStatusWhileHidden(isHidden: true)",
            trayStart,
            StringComparison.Ordinal);
        var show = mainWindow.IndexOf(
            "AppWindow.Show();",
            trayStart,
            StringComparison.Ordinal);
        Assert.True(trayStart >= 0 && capture > trayStart && clearFlag > capture);
        Assert.True(apply > clearFlag && show > apply);
        Assert.Contains("if (wasHidden)", mainWindow);

        // A notification click, second-instance activation or tray double-click
        // can call ShowFromTray while the workbench is already visible.  The
        // view model must also refuse to apply pending unless the strip is
        // actually hidden.
        Assert.Contains(
            "PoetryPanelRestorePolicy.CanApplyPendingWhileHidden(isHidden, _isPoetryPanelVisible)",
            ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Poetry.cs"));

        Assert.Contains("AppWindow.Changed += AppWindow_Changed", mainWindow);

        // Only real window states rotate the queue.  Opening/closing Settings
        // is a page switch, so the shell must not report a hidden period.
        Assert.Contains("ViewModel.SetPoetryPanelVisibility(false);", mainWindow);
        Assert.DoesNotContain("SetPoetryPanelVisibility", shell);
        Assert.DoesNotContain("ApplyPendingPoetryStatusWhileHidden", shell);
        Assert.Contains(
            "AppWindow.IsVisible && !IsWindowMinimized());",
            mainWindow);
        Assert.DoesNotContain("Shell.IsWorkbenchVisible", mainWindow);
    }

    [Fact]
    public void PageSwitchesRotateThePoetryQueueWithoutHiddenPeriodSemantics()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var mainWindow = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");

        var showSettingsStart = shell.IndexOf("public void ShowSettingsPage", StringComparison.Ordinal);
        var openSectionStart = shell.IndexOf("public void OpenSettingsSection", showSettingsStart, StringComparison.Ordinal);
        var showWorkbenchStart = shell.IndexOf("public void ShowWorkbench", openSectionStart, StringComparison.Ordinal);
        var prepareExitStart = shell.IndexOf("private void PrepareWorkbenchExitAnimation", showWorkbenchStart, StringComparison.Ordinal);
        Assert.True(showSettingsStart >= 0 && openSectionStart > showSettingsStart);
        Assert.True(showWorkbenchStart > openSectionStart && prepareExitStart > showWorkbenchStart);

        // Real page switches show a fresh line, but they still must not be
        // treated as hidden-period rotations that consume the tray path.
        Assert.Contains("RotatePoetryForPageChange", shell[showSettingsStart..openSectionStart]);
        Assert.Contains("RotatePoetryForPageChange", shell[showWorkbenchStart..prepareExitStart]);
        Assert.DoesNotContain("SetPoetryPanelVisibility", shell[showSettingsStart..openSectionStart]);
        Assert.DoesNotContain("ApplyPendingPoetryStatusWhileHidden", shell[showSettingsStart..openSectionStart]);
        Assert.DoesNotContain("SetPoetryPanelVisibility", shell[showWorkbenchStart..prepareExitStart]);
        Assert.DoesNotContain("ApplyPendingPoetryStatusWhileHidden", shell[showWorkbenchStart..prepareExitStart]);

        // Settings-driven changes fade the surface that is actually visible,
        // including the Settings header's own control instance.
        Assert.Contains("ShellSettings.IsPoetryStatusVisible", shell);
        Assert.Contains("ShellSettings.CrossFadePoetry", shell);
        Assert.Contains("ShellSettings.CancelPoetryCrossFade", shell);

        // The tray/minimize path stays the only hidden-period rotation.
        Assert.Contains("ViewModel.SetPoetryPanelVisibility(false);", mainWindow);
        Assert.Contains("ViewModel.ApplyPendingPoetryStatusWhileHidden(isHidden: true);", mainWindow);
    }

    [Fact]
    public void SearchInputs_UseAShortDebounce()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Motion.cs");

        Assert.Contains("SettingsSearchDebounceMilliseconds = 175", settings);
        Assert.Contains("DetailSearchDebounce = TimeSpan.FromMilliseconds(175)", viewModel);
    }

    [Fact]
    public void SecondaryMotion_UsesEntranceTransitionsAndShortFades()
    {
        var settingsView = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var settingsNavigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var settingsXaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var workbenchView = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");
        var workbenchXaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        // Category switching swaps a cached panel into one ContentControl.  The
        // platform EntranceThemeTransition supplies a short vertical entrance;
        // there is no hand-rolled opacity fade and no per-section Visibility
        // toggle.
        Assert.Contains("x:Name=\"SettingsCategoryHost\"", settingsXaml);
        Assert.Equal(1, CountOccurrences(settingsXaml, "<EntranceThemeTransition"));
        Assert.Contains("FromVerticalOffset=\"10\"", settingsXaml);
        Assert.Contains("IsStaggeringEnabled=\"False\"", settingsXaml);
        Assert.Contains("SettingsCategoryHost.Content = panel", settingsNavigation);
        Assert.Contains("SettingsCategoryHost.ContentTransitions = categoryChanged", settingsNavigation);
        Assert.Contains("&& _motionSettings.AnimationsEnabled", settingsNavigation);
        Assert.Contains("SettingsCategoryHost.ContentTransitions = _categoryTransitions;", settingsView);
        Assert.Contains("SettingsCategoryHost.ContentTransitions = null;", settingsView);
        Assert.DoesNotContain("CategoryFadeDuration", settingsView + settingsNavigation);
        Assert.DoesNotContain("BeginCategoryFadeIn", settingsView + settingsNavigation);
        Assert.DoesNotContain("PlayCategoryFadeIn", settingsView + settingsNavigation);
        Assert.DoesNotContain("section.Visibility", settingsView + settingsNavigation);

        Assert.Contains("x:Name=\"WorkbenchTabs\"", workbenchXaml);
        Assert.Contains("WorkbenchTabs_SelectionChanged", workbenchXaml);
        Assert.Contains("WorkbenchTabs_SelectionChanged", workbenchView);
        Assert.Contains("OpacityTransition = new ScalarTransition", workbenchView);
        Assert.Contains("TranslationTransition = new Vector3Transition", workbenchView);
        Assert.Contains("TabContentTranslationDistance = 8", workbenchView);

        Assert.Contains("SetEntranceTransition(RunTelemetryPanel", workbenchView);
        Assert.DoesNotContain("ApplyEntranceTransition", shell);
        Assert.DoesNotContain("StatusPanelEntranceOffset", shell);
        Assert.Contains("PoetryPanel.SetPresent", shell);

        var combined = settingsView + settingsNavigation + workbenchView + workbenchXaml + shell;
        foreach (var forbidden in new[]
        {
            "RepositionThemeTransition",
            "ContentThemeTransition",
            "ConnectedAnimation",
            "ParallaxView",
            "RevealBrush",
            "shimmer",
        })
        {
            Assert.DoesNotContain(forbidden, combined, StringComparison.OrdinalIgnoreCase);
        }

        // Frame/Page navigation and connected animations are explicitly out of
        // scope for the settings category spike.
        Assert.DoesNotContain("<Frame", settingsXaml);
        Assert.DoesNotContain("<Page", settingsXaml);
    }

    [Fact]
    public void SettingsCategories_UseFiveCachedPanelsWithAllSections()
    {
        var settingsXaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var settingsNavigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");

        Assert.Contains("x:Name=\"SettingsCategoryPanelCache\"", settingsXaml);
        Assert.Contains("SettingsCategoryPanelCache.Children.Remove(panel)", settingsNavigation);
        Assert.Contains("GetCategoryPanel(categorySectionName)", settingsNavigation);
        Assert.Contains("SettingsCategoryHost.Content = panel", settingsNavigation);

        foreach (var panel in new[]
        {
            "DetectionCategoryPanel",
            "ReportsCategoryPanel",
            "GeneralCategoryPanel",
            "NotificationsCategoryPanel",
            "AboutCategoryPanel",
        })
        {
            Assert.Equal(1, CountOccurrences(settingsXaml, $"x:Name=\"{panel}\""));
        }

        Assert.DoesNotContain("MaintenanceCategoryPanel", settingsXaml);

        // Every section stays one persistent instance; only its category panel
        // moves between the cache and the host.
        foreach (var section in new[]
        {
            "ThresholdsSection",
            "DetectionRulesSection",
            "ReportsSection",
            "LogsSection",
            "DataCleanupSection",
            "WindowSection",
            "NotificationsSection",
            "AppearanceSection",
        })
        {
            Assert.Equal(1, CountOccurrences(settingsXaml, $"x:Name=\"{section}\""));
        }

        Assert.DoesNotContain("UpdatesSection", settingsXaml);
    }

    [Fact]
    public void AnimatedIconPointerOver_RespectsReducedMotion()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");

        var enteredStart = shell.IndexOf("private void SettingsButton_PointerEntered", StringComparison.Ordinal);
        var exitedStart = shell.IndexOf("private void SettingsButton_PointerExited", enteredStart, StringComparison.Ordinal);
        Assert.True(enteredStart >= 0 && exitedStart > enteredStart);
        var pointerEntered = shell[enteredStart..exitedStart];
        Assert.Contains("if (_motionSettings.AnimationsEnabled)", pointerEntered);
        Assert.Contains("AnimatedIcon.SetState(SettingsAnimatedIcon, \"PointerOver\");", pointerEntered);

        var changeStart = shell.IndexOf("private void MotionSettings_AnimationsEnabledChanged", StringComparison.Ordinal);
        var changeEnd = shell.IndexOf("private void ViewModel_PoetryCrossFadeRequested", changeStart, StringComparison.Ordinal);
        Assert.True(changeStart >= 0 && changeEnd > changeStart);
        Assert.Contains(
            "AnimatedIcon.SetState(SettingsAnimatedIcon, \"Normal\");",
            shell[changeStart..changeEnd]);

        // The Settings page no longer owns a back AnimatedIcon or pointer
        // animation; the shell title-bar back action is a plain glyph.
        Assert.DoesNotContain("SettingsBackAnimatedIcon", settings);
        Assert.DoesNotContain("SettingsBackButton_PointerEntered", settings);
        Assert.DoesNotContain("AnimatedBackVisualSource", settings);
    }

    [Fact]
    public void StatusBandFoldsPoetryBeforeItSqueezesStatusOrProgress()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var shellXaml = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var poetryViewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Poetry.cs");

        Assert.Contains("private readonly UISettings _uiSettings = new();", shell);
        Assert.Contains("width / GetTextScaleFactor()", shell);
        Assert.Contains("CompactShellWidth - PoetryVisibilityHysteresisDip", shell);
        Assert.Contains("ViewModel is not { EnablePoetryStatus: true }", shell);
        Assert.DoesNotContain("|| viewModel.IsRunning", shell);
        Assert.Contains("var showPoetry = ShouldShowPoetry(width);", shell);
        Assert.Contains("if (_lastShowPoetry == showPoetry)", shell);
        Assert.Contains("ViewModel?.SetPoetrySurfaceVisible(showPoetry);", shell);
        Assert.Contains("PoetryPanel.SetPresent(showPoetry, animationsEnabled);", shell);
        Assert.Contains("ShellSettings.SetPoetryStatusVisibility(showPoetry, animationsEnabled);", shell);
        Assert.Contains("Visibility=\"Collapsed\"", shellXaml);
        Assert.DoesNotContain("Visibility=\"{Binding PoetryStatusVisibility}\"", shellXaml);
        Assert.Contains("StatusPoetryColumn.Width = showPoetry", shell);
        Assert.Contains("StatusBalanceColumn.Width = showPoetry", shell);
        Assert.Contains("Grid.SetColumn(PoetryPanel, 1);", shell);
        Assert.Contains("StatusTextPanel.Visibility = showPoetry && ViewModel?.IsRunning == true", shell);
        Assert.Contains("ViewModel?.RotatePoetryForPageChange();", shell);
        Assert.Contains("StatusTextPanel.Visibility = Visibility.Visible;", shell);
        Assert.DoesNotContain("StatusProgressColumn", shellXaml + shell);
        Assert.DoesNotContain("Grid.SetColumn(ProgressPanel, 2);", shell);
        Assert.DoesNotContain("StatusPoetryColumn.Width = new GridLength(1.4, GridUnitType.Star);", shell);

        // Surface-visible is presentation only and must never advance the
        // poem queue; the tray/window flag stays the sole rotating signal.
        Assert.Contains("internal void SetPoetrySurfaceVisible(bool visible)", poetryViewModel);
        Assert.Contains("_isPoetrySurfaceVisible", poetryViewModel);
        Assert.Contains("&& _isPoetrySurfaceVisible", poetryViewModel);
        Assert.Contains("internal bool ApplyPendingPoetryStatusForCrossFade() =>", poetryViewModel);
        Assert.Contains("IsPoetryPanelEffectivelyVisible", poetryViewModel);
        Assert.Contains("&& ApplyNextQueuedPoetry(allowFallback: false);", poetryViewModel);
    }

    [Fact]
    public void StatusBandBalanceColumnOnlyConsumesSpaceWhileThePoemIsShown()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        // Compact width: both the poem and its counterweight are zero.
        Assert.Contains("StatusPoetryColumn.Width = new GridLength(0);", shell);
        Assert.Contains("StatusBalanceColumn.Width = new GridLength(0);", shell);

        // Wide/idle: the auto poem column is centered by an equal star column.
        Assert.Contains("StatusBalanceColumn.Width = showPoetry", shell);
        Assert.Contains("? new GridLength(1, GridUnitType.Star)", shell);

        // Wide/running: the poem replaces the transient status text/counters
        // while keeping the same centered balance; compact/narrow keeps the
        // status text because there is no poem column.
        Assert.DoesNotContain("|| viewModel.IsRunning", shell);
        Assert.Contains("|| width < CompactShellWidth", shell);
        Assert.Contains("ViewModel is not { EnablePoetryStatus: true }", shell);
        Assert.Contains("StatusTextPanel.Visibility = showPoetry && ViewModel?.IsRunning == true", shell);
    }

    [Fact]
    public void CompactWorkbenchRows_CanShrinkBelowTheClampedWorkArea()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var mainWindow = ReadSource("desktop/EDetection.Desktop/Services/WindowPlacementController.cs");

        // A 1920x1080 display at 200% leaves ~516 DIP of work area, so the
        // 580 DIP minimum is clamped to the work area.  Fixed row minimums made
        // the compact workbench exceed that clamp and put the bottom of both
        // inner scroll viewports outside the window.
        Assert.Contains("WorkbenchLayout.RowDefinitions[0].MinHeight = 0;", shell);
        Assert.Contains("WorkbenchLayout.RowDefinitions[1].MinHeight = 0;", shell);
        Assert.DoesNotContain("CompactSetupRowMinHeight", shell);
        Assert.DoesNotContain("CompactWorkbenchRowMinHeight", shell);

        // The window manager advertises the 580 DIP minimum, but never larger
        // than the available work area floor, so the window stays creatable.
        Assert.Contains("Math.Min(height, Math.Max(520, workArea.Height))", mainWindow);
    }

    [Fact]
    public void CompactHeightLayout_KeepsTheMinimumWorkAreaScrollable()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var settingsXaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var settingsResponsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");

        // 920x580 DIP must remain a usable client area; the old 700 DIP
        // minimum made the requested minimum reachable only by clamping.
        Assert.Contains(
            "public const int MinWindowHeightDip = WindowPlacementPolicy.MinHeightDip;",
            viewModel);
        Assert.Contains("MinWidthDip = 920", ReadSource("desktop/EDetection.Desktop.Core/Services/WindowPlacementPolicy.cs"));
        Assert.Contains("MinHeightDip = 580", ReadSource("desktop/EDetection.Desktop.Core/Services/WindowPlacementPolicy.cs"));
        Assert.Contains("CompactHeightThreshold = 620", shell);
        Assert.Contains("CompactContentHeightThreshold = 560", shell);
        Assert.Contains("CompactSetupRowWeight = 0.45", shell);
        Assert.Contains("CompactWorkbenchRowWeight = 0.55", shell);

        // The workbench and setup rows keep scrolling, never a global scale.
        Assert.Contains("ReportHistoryList.MaxHeight = compact ? 280 : 420", workbench);
        Assert.Contains("DetailTable.MaxHeight = compact ? 280 : 420", workbench);
        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", settingsXaml);

        // The status band is a single row; the poem's auto column is balanced
        // by an empty star column so it stays at the window center, and the
        // compact layout keeps both non-text columns at zero.
        Assert.DoesNotContain("StatusLayout.RowDefinitions[2]", shell);
        Assert.DoesNotContain("StatusLayout.RowDefinitions", shell);
        Assert.Contains("StatusPoetryColumn.Width = new GridLength(0);", shell);
        Assert.Contains("StatusBalanceColumn.Width = new GridLength(0);", shell);
        Assert.Contains("PoetryPanel.ShowSource = true;", shell);
        Assert.Contains("SettingsHeaderPoetryPanel.ShowSource = true;", settingsResponsive);

        // Page actions live in the shell title bar, not a page footer: the
        // Settings page keeps its title/poem header and no Apply action.
        Assert.Contains("x:Name=\"SettingsHeaderLayout\"", settingsXaml);
        Assert.Contains("x:Name=\"SettingsHeaderPoetryPanel\"", settingsXaml);
        Assert.DoesNotContain("ApplyDetectionSettingsButton", settingsXaml);
        Assert.DoesNotContain("SettingsApplyHint", settingsXaml);
        Assert.DoesNotContain("SettingsFooter", settingsXaml);
        Assert.DoesNotContain("ApplyFooterButtonLayout", settingsResponsive);
        Assert.DoesNotContain("FooterStackedBreakpoint", settingsResponsive);
        Assert.DoesNotContain("FooterHintMinimumWidth", settingsResponsive);
        // The old 720-DIP header reflow and its viewport-width compensation
        // must not return; both pages now share the shell's window-width rule.
        Assert.DoesNotContain("ApplyHeaderPoetryLayout", settingsResponsive);
        Assert.DoesNotContain("GetHeaderEffectiveWidth", settingsResponsive);
        Assert.DoesNotContain("CompactHorizontalChromeDelta", settingsResponsive);
        Assert.DoesNotContain("SettingsHeaderPoetryRow", settingsXaml);
        Assert.Contains("public void SetPoetryStatusVisibility(bool visible, bool animationsEnabled)", settingsResponsive);
        Assert.Contains("SettingsHeaderPoetryPanel.SetPresent(visible, animationsEnabled);", settingsResponsive);

        // Fixed content widths cannot squeeze the primary controls.
        foreach (var fixedWidth in new[] { " Width=\"520\"", " Width=\"420\"", " Width=\"320\"" })
        {
            Assert.DoesNotContain(fixedWidth, settingsXaml);
        }

        Assert.Contains("x:Name=\"SettingsContentStack\"", settingsXaml);
        Assert.Contains("MaxWidth=\"560\"", settingsXaml);
        Assert.Contains("MaxWidth=\"420\"", settingsXaml);
    }

    [Fact]
    public void PoetryGenreSelection_IsWiredToTheSettingsAndRequest()
    {
        var settingsXaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var poetry = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Poetry.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");

        foreach (var genre in PoetryGenreCatalog.Genres)
        {
            Assert.Contains(genre, PoetryGenreCatalog.DisplayOptions);
        }

        Assert.Contains("ItemsSource=\"{Binding PoetryGenreOptions}\"", settingsXaml);
        Assert.Contains("SelectedIndex=\"{Binding SelectedPoetryGenreIndex, Mode=TwoWay}\"", settingsXaml);
        Assert.Contains("AutomationProperties.AutomationId=\"PoetryGenreComboBox\"", settingsXaml);
        Assert.Contains("AutomationProperties.Name=\"诗词体裁\"", settingsXaml);
        Assert.Contains("new(\"诗词体裁\"", search);
        Assert.Contains("SelectedPoetryGenre", poetry);
        Assert.Contains("SelectedPoetryGenre);", poetry);
        Assert.Contains("SelectedPoetryGenre = SelectedPoetryGenre", persistence);
        Assert.DoesNotContain("励志", string.Join('\n', PoetryGenreCatalog.DisplayOptions));
        Assert.DoesNotContain("遗憾", string.Join('\n', PoetryGenreCatalog.DisplayOptions));
        Assert.DoesNotContain("经典", string.Join('\n', PoetryGenreCatalog.DisplayOptions));
    }

    private static int CountOccurrences(string source, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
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
