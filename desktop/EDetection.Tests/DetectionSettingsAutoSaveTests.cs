using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class DetectionSettingsAutoSaveTests
{
    [Fact]
    public void FirstEditWaitsForTheDebounce()
    {
        var policy = new DetectionSettingsAutoSavePolicy();

        var delay = policy.MarkDirty(nowMilliseconds: 10_000);

        Assert.Equal(DetectionSettingsAutoSavePolicy.DebounceMilliseconds, delay);
        Assert.Equal(450, delay);
    }

    [Fact]
    public void ContinuousTypingIsCappedAtTheMaximumWait()
    {
        var policy = new DetectionSettingsAutoSavePolicy();

        Assert.Equal(450, policy.MarkDirty(0));
        Assert.Equal(450, policy.MarkDirty(900));
        Assert.Equal(450, policy.MarkDirty(1_500));
        Assert.Equal(400, policy.MarkDirty(1_600));
        Assert.Equal(1, policy.MarkDirty(2_500));
    }

    [Fact]
    public void LateSaveDoesNotClearANewerGeneration()
    {
        var policy = new DetectionSettingsAutoSavePolicy();
        policy.MarkDirty(0);
        var generation = policy.BeginSave();
        policy.MarkDirty(10);

        Assert.False(policy.CompleteSave(generation));
        Assert.True(policy.IsDirty);
        Assert.Equal(2, policy.Generation);
    }

    [Fact]
    public void SuccessfulSaveResetsTheDebounceState()
    {
        var policy = new DetectionSettingsAutoSavePolicy();
        policy.MarkDirty(0);
        var generation = policy.BeginSave();

        Assert.True(policy.CompleteSave(generation));
        Assert.False(policy.IsDirty);
        Assert.Equal(2, policy.Generation);
        Assert.Equal(450, policy.MarkDirty(5_000));
        Assert.Equal(3, policy.Generation);
    }

    [Fact]
    public void CancelWhileSavingInvalidatesTheInFlightGeneration()
    {
        var policy = new DetectionSettingsAutoSavePolicy();
        policy.MarkDirty(0);
        var generation = policy.BeginSave();

        // The user reverted, imported, started a run or closed the page while
        // the write was in flight.  The completed write must not be accepted as
        // the latest value.
        policy.Reset();

        Assert.False(policy.CompleteSave(generation));
        Assert.False(policy.IsDirty);
    }

    [Fact]
    public void AutoSaveBoundariesFlushBeforeLeaving()
    {
        var autoSave = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.DetectionAutoSave.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var runCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunCommands.cs");
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var settingsCode = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");

        Assert.Contains("FlushDetectionConfig", autoSave);
        Assert.Contains("_detectionSaveInFlight", autoSave);
        Assert.Contains("_detectionAutoSavePolicy.CompleteSave(generation)", autoSave);
        Assert.Contains("DetectionSettingsAutoSavePolicy.DebounceMilliseconds", autoSave);
        Assert.Contains("ViewModel?.FlushDetectionConfig()", shell);
        Assert.Contains("ViewModel?.FlushDetectionConfig()", navigation);
        Assert.Contains("FlushDetectionConfig()", commands);
        Assert.Contains("if (!FlushDetectionConfig())", runCommands);
        Assert.Contains("ViewModel.FlushDetectionConfig();", window);
        Assert.Contains("DetectionNumberBox_LostFocus", settingsCode);
        Assert.Contains("VirtualKey.Enter", settingsCode);
        Assert.Contains("CommitPendingDetectionEdits", settingsCode);
        Assert.Contains("CommitPendingDetectionEdits();", navigation);
        Assert.Contains("ShellSettings.CommitPendingDetectionEdits();", shell);
        Assert.Contains("Shell.CommitPendingDetectionEdits();", window);
        Assert.Contains("StopDetectionAutoSaveForShutdown", autoSave);
        Assert.Contains("StopDetectionAutoSaveForShutdown();", ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.ShellLifecycle.cs"));
        Assert.Contains("CancelDetectionAutoSave();", commands);
        Assert.Contains("OnIsRunningChanged", autoSave);
        Assert.Contains("CancelDetectionAutoSave();", autoSave);
    }

    [Fact]
    public void ImportAppliesImmediatelyAndExportFlushesFirst()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var import = MethodBody(commands, "TryImportDetectionConfig");
        var export = MethodBody(commands, "TryExportDetectionConfig");

        Assert.Contains("ApplyDetectionConfig(config);", import);
        Assert.Contains("if (!FlushDetectionConfig())", import);
        Assert.Contains("检测设置已导入并自动保存。", import);
        Assert.Contains("if (!FlushDetectionConfig())", export);
        Assert.Contains("_detectionConfig.Save(path, CaptureDetectionConfig());", export);
    }

    private static string MethodBody(string source, string methodName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            source,
            $@"(?:private|public|internal)\s+(?:async\s+)?(?:bool|void|Task)[^(]*\b{methodName}\b[\s\S]*?\n    }}\n",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.True(match.Success, $"{methodName} was not found.");
        return match.Value;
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
