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

        Assert.Equal(2, CountOccurrences(workbench, "<ListView.ItemContainerTransitions>"));
        Assert.Equal(1, CountOccurrences(setup, "<ListView.ItemContainerTransitions>"));
        Assert.Equal(3, CountOccurrences(workbench, "<TransitionCollection />")
            + CountOccurrences(setup, "<TransitionCollection />"));
        Assert.DoesNotContain("RepositionThemeTransition", workbench + setup);
    }

    [Fact]
    public void PageTransitions_UseCompositorPropertyTransitions()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        Assert.Contains("OpacityTransition = new ScalarTransition", settings);
        Assert.Contains("TranslationTransition = new Vector3Transition", settings);
        Assert.Contains("Duration = PageEnterDuration", settings);
        Assert.Contains("Duration = PageExitDuration", settings);
        Assert.Contains("OpacityTransition = new ScalarTransition", shell);
        Assert.DoesNotContain("EnableDependentAnimation", settings);
        Assert.DoesNotContain("EnableDependentAnimation", shell);
        Assert.DoesNotContain("Storyboard", settings);
        Assert.DoesNotContain("Storyboard", shell);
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
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var row = ReadSource("desktop/EDetection.Desktop/Controls/InlineStatusRow.xaml");

        foreach (var id in new[]
        {
            "LlmConnectionStatus",
            "NtfyTestStatus",
            "BarkTestStatus",
            "UpdateCheckStatus",
            "UpdateDownloadStatus",
        })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{id}\"", settings);
        }

        Assert.Contains("AutomationProperties.AutomationId=\"DetailExplanationStatus\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"PoetryRefreshStatus\"", shell);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", row);
        var progressRingStart = row.IndexOf("<ProgressRing", StringComparison.Ordinal);
        var progressRingEnd = row.IndexOf("/>", progressRingStart, StringComparison.Ordinal);
        Assert.True(progressRingStart >= 0 && progressRingEnd > progressRingStart);
        Assert.DoesNotContain("LiveSetting", row[progressRingStart..progressRingEnd]);
    }

    [Fact]
    public void SearchInputs_UseAShortDebounce()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Motion.cs");

        Assert.Contains("SettingsSearchDebounceMilliseconds = 175", settings);
        Assert.Contains("DetailSearchDebounce = TimeSpan.FromMilliseconds(175)", viewModel);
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
