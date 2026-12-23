using System.Text.RegularExpressions;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class ShellCloseStateContractTests
{
    [Fact]
    public void ConfirmedCloseArmsExitBeforeTheSecondClosingRuns()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var prompt = MethodBody(window, "PromptCloseWithUnsavedWorkAsync");

        var confirmed = prompt.IndexOf("_closeConfirmed = true;", StringComparison.Ordinal);
        var exit = prompt.IndexOf("_isExitRequested = true;", StringComparison.Ordinal);
        var prepare = prompt.IndexOf("PrepareShellShutdown();", StringComparison.Ordinal);
        var close = prompt.LastIndexOf("Close();", StringComparison.Ordinal);

        Assert.True(confirmed >= 0, "The confirmed-close branch must set _closeConfirmed.");
        Assert.True(exit > confirmed, "The confirmed-close branch must set _isExitRequested after confirming.");
        Assert.True(prepare > exit, "PrepareForShellShutdown must run after the exit flag is armed.");
        Assert.True(close > prepare, "Close must be the last step of a confirmed close.");
    }

    [Fact]
    public void SecondClosingExitsInsteadOfFallingBackToTrayHiding()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var closing = MethodBody(window, "AppWindow_Closing");

        Assert.Contains("ShellClosePolicy.Resolve(", closing);
        Assert.Contains("closeConfirmed: _closeConfirmed,", closing);
        Assert.Contains("exitRequested: _isExitRequested,", closing);
        Assert.Contains("if (action == ShellCloseAction.Exit)", closing);
        Assert.Contains("if (action == ShellCloseAction.PromptForUnsavedWork)", closing);
        Assert.Contains("args.Cancel = HideToTray();", closing);
        Assert.True(
            closing.IndexOf("ShellCloseAction.Exit", StringComparison.Ordinal)
            < closing.IndexOf("args.Cancel = HideToTray();", StringComparison.Ordinal),
            "The exit check must precede the tray-hide fallback.");
    }

    [Theory]
    [InlineData(false, false, true, false, true, ShellCloseAction.PromptForUnsavedWork)]
    [InlineData(false, true, true, false, true, ShellCloseAction.PromptForUnsavedWork)]
    [InlineData(false, false, false, true, true, ShellCloseAction.PromptForUnsavedWork)]
    [InlineData(true, true, false, false, true, ShellCloseAction.Exit)]
    [InlineData(true, true, true, true, true, ShellCloseAction.Exit)]
    [InlineData(false, true, false, false, true, ShellCloseAction.Exit)]
    [InlineData(false, false, false, false, false, ShellCloseAction.Exit)]
    [InlineData(false, false, false, false, true, ShellCloseAction.HideToTray)]
    public void ClosePolicyResolvesPromptExitAndHide(
        bool closeConfirmed,
        bool exitRequested,
        bool isRunning,
        bool isDetectionConfigDirty,
        bool closeToTrayOnClose,
        ShellCloseAction expected)
    {
        var actual = ShellClosePolicy.Resolve(
            closeConfirmed,
            exitRequested,
            isRunning,
            isDetectionConfigDirty,
            closeToTrayOnClose);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CancelAndHideClearStaleCloseState()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var prompt = MethodBody(window, "PromptCloseWithUnsavedWorkAsync");
        var hide = MethodBody(window, "HideToTray");
        var show = MethodBody(window, "ShowFromTray");

        var canceled = prompt.IndexOf("_isExitRequested = false;", StringComparison.Ordinal);
        Assert.True(canceled >= 0, "A cancelled prompt must clear the exit flag.");
        Assert.True(
            prompt.IndexOf("_closeConfirmed = false;", StringComparison.Ordinal) > canceled,
            "A cancelled prompt must clear the confirmed flag.");
        Assert.Contains("ViewModel.ResumeAfterCancelledShellShutdown();", prompt);
        Assert.Contains("_isExitRequested = false;", hide);
        Assert.Contains("_closeConfirmed = false;", hide);
        Assert.Contains("ViewModel.ResumeAfterCancelledShellShutdown();", hide);
        Assert.Contains("_closeConfirmed = false;", show);
    }

    [Fact]
    public void TrayExitShowsAHiddenWindowBeforeClosing()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var exitFromTray = MethodBody(window, "ExitFromTray");

        var hiddenCheck = exitFromTray.IndexOf("if (_isHiddenToTray && (ViewModel.IsRunning || ViewModel.IsDetectionConfigDirty || Shell.HasPendingProfile))", StringComparison.Ordinal);
        var show = exitFromTray.IndexOf("ShowFromTray();", StringComparison.Ordinal);
        var arm = exitFromTray.IndexOf("_isExitRequested = true;", StringComparison.Ordinal);
        var close = exitFromTray.IndexOf("Close();", StringComparison.Ordinal);

        Assert.True(hiddenCheck >= 0, "ExitFromTray must detect a hidden window.");
        Assert.True(show > hiddenCheck, "A hidden window must be shown before the prompt/close.");
        Assert.True(arm > show, "The exit request is armed after the window is visible.");
        Assert.True(close > arm, "Close must run after the exit request is armed.");
    }

    [Fact]
    public void WindowAndTrayBoundariesCommitBothEditorFamilies()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var helper = MethodBody(window, "CommitPendingEdits");

        Assert.Contains("Shell.CommitPendingTextEdits();", helper);
        Assert.Contains("Shell.CommitPendingDetectionEdits();", helper);
        foreach (var boundary in new[]
                 {
                     "AppWindow_Closing",
                     "BeginShellShutdown",
                     "HideToTray",
                     "ExitFromTray",
                 })
        {
            Assert.Contains("CommitPendingEdits();", MethodBody(window, boundary));
        }
    }

    [Fact]
    public void ShellShutdownFlagIsRestoredWhenAHideContinuesTheSession()
    {
        var lifecycle = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.ShellLifecycle.cs");
        var resume = MethodBody(lifecycle, "ResumeAfterCancelledShellShutdown");

        Assert.Contains("_isShellShutdownRequested = false;", resume);
        Assert.Contains("InitializeDetectionAutoSave();", resume);
    }

    [Fact]
    public void WindowIconInitializesEvenWhenTheFirstStatusIsIdle()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var update = MethodBody(window, "UpdateWindowIcon");

        Assert.Contains("private bool _windowIconInitialized;", window);
        Assert.Contains("if (_windowIconInitialized && _windowShowsRunningIcon == isRunning)", update);
        Assert.Contains("AppWindow.SetIcon(iconPath);", update);
        Assert.Contains("_windowIconInitialized = true;", update);
    }

    private static string MethodBody(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            $@"(?:private|public|internal|protected)\s+(?:static\s+)?(?:async\s+)?(?:bool|void|Task|string)[^(]*\b{methodName}\b[\s\S]*?\n    }}\n",
            RegexOptions.Singleline);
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
