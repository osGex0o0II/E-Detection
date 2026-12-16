using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class UpdateLifecycleSourceTests
{
    [Fact]
    public void NotificationFailureDoesNotReacquireTheUnavailableManager()
    {
        var service = ReadSource("desktop/EDetection.Desktop/Services/DesktopNotificationService.cs");
        var register = MethodBody(service, "Register");
        Assert.Contains("AppNotificationManager.Default", register);
        Assert.DoesNotContain("AppNotificationManager.Default", register[register.IndexOf("catch", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void ManualUpdateOperationsUseTheWindowCancellationToken()
    {
        var updates = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");

        Assert.Contains("UpdateCancellationTokenProvider", updates);
        Assert.Contains("IsUpdatePromptAvailable", updates);
        Assert.Contains("automatic: false,", updates);
        Assert.Contains("cancellationToken);", updates);
        Assert.Contains("cancellationToken: cancellationToken", updates);
        Assert.Contains("UpdateCheckAttemptOutcome.Canceled", updates);
        Assert.Contains("UpdateDownloadFailureKind.Canceled", updates);
        Assert.Contains("UpdateCheckStatus.Reset(\"更新已取消。\")", updates);
        Assert.Contains("请打开窗口后重新检查", updates);
        Assert.Contains("请稍后重试或检查网络", updates);
    }

    [Fact]
    public void CanceledDownloadDoesNotOpenTheReleasePage()
    {
        var updates = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");
        var download = MethodBody(updates, "DownloadUpdateAsync");

        var canceled = download.IndexOf(
            "download.FailureKind == UpdateDownloadFailureKind.Canceled",
            StringComparison.Ordinal);
        Assert.True(canceled >= 0, "A canceled download must be classified.");
        var branch = download[canceled..];
        var nextReturn = branch.IndexOf("return;", StringComparison.Ordinal);
        var nextOpen = branch.IndexOf("OpenUri(", StringComparison.Ordinal);
        Assert.True(nextReturn >= 0, "The canceled branch must return.");
        Assert.True(
            nextOpen < 0 || nextReturn < nextOpen,
            "The canceled branch must return before the release page is opened.");
        Assert.Contains(
            "UpdateCheckStatus.Reset(\"更新已取消。\")",
            branch[..nextReturn]);
        Assert.Contains("已取消下载", branch[..nextReturn]);
        Assert.DoesNotContain("UpdateCheckStatus.Fail(\"更新已取消。\")", download);
    }

    [Fact]
    public void HidingOrClosingCancelsUpdateWorkAndInvalidatesOldTicks()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var hide = MethodBody(window, "HideToTray");
        var exit = MethodBody(window, "ExitFromTray");
        var cleanup = MethodBody(window, "CleanupShellResources");

        Assert.Contains("CancelUpdateOperations();", hide);
        Assert.Contains("StopAutomaticUpdateChecks();", hide);
        Assert.Contains("CancelUpdateOperations();", exit);
        // Cleanup reaches CancelUpdateOperations through PrepareShellShutdown
        // and then disposes the token source.
        Assert.Contains("PrepareShellShutdown();", cleanup);
        Assert.Contains("StopAutomaticUpdateChecks();", cleanup);
        Assert.Contains("ViewModel.UpdateCancellationTokenProvider = null;", cleanup);
        Assert.Contains("ViewModel.IsUpdatePromptAvailable = null;", cleanup);
        Assert.Contains("_updateOperationCts.Dispose();", cleanup);

        Assert.Contains("_automaticUpdateCheckGeneration++", window);
        Assert.Contains("generation != _automaticUpdateCheckGeneration", window);
        Assert.Contains("UpdateCheckSchedulePolicy.ResolveAfterAutomaticAttempt(", window);
        Assert.Contains("_isHiddenToTray", MethodBody(window, "AutomaticUpdateCheckTimer_Tick"));
        Assert.Contains("CanShowUpdatePrompt()", MethodBody(window, "ShowUpdateConfirmationAsync"));
        Assert.Contains("UpdatePromptPolicy.CanShow(", window);
        Assert.Contains("CancelUpdateOperations();", MethodBody(window, "PrepareShellShutdown"));

        // A cancelled tray exit keeps the session alive, so the cancelled
        // update plan must be restarted instead of staying dead until the
        // next settings edit.
        var prompt = MethodBody(window, "PromptCloseWithUnsavedWorkAsync");
        Assert.Contains("ResumeUpdateOperationsAfterCancelledClose();", prompt);
        var resume = MethodBody(window, "ResumeUpdateOperationsAfterCancelledClose");
        Assert.Contains("ResetUpdateOperations();", resume);
        Assert.Contains("ReplanAutomaticUpdateChecks();", resume);
    }

    [Fact]
    public void ManualChecksAreSingleFlightAndDoNotStack()
    {
        var updates = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");
        var manual = MethodBody(updates, "CheckForUpdatesAsync");
        var metadata = MethodBody(updates, "CheckLatestMetadataAsync");

        Assert.Contains("CanCheckForUpdates", updates);
        Assert.Contains("if (IsCheckingForUpdates)", manual);
        Assert.Contains("_updateCheckGate.WaitAsync(0, cancellationToken)", metadata);
        Assert.Contains("MetadataCheckAttempt.CreateBusy()", metadata);
        // The manual path takes the window token; the automatic path gets its
        // own token from the timer and cannot borrow the manual one.
        Assert.Contains("UpdateCancellationTokenProvider?.Invoke()", manual);
    }

    [Fact]
    public void AutomaticChecksNeverShowTheManualConfirmation()
    {
        var updates = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");
        var automatic = MethodBody(updates, "RunAutomaticUpdateCheckAsync");

        Assert.DoesNotContain("ConfirmUpdateDownloadAsync", automatic);
        Assert.DoesNotContain("ShowAsync", automatic);
        Assert.DoesNotContain("DownloadUpdateAsync", automatic);
        Assert.Contains("UpdateCheckAttemptOutcome.Busy", automatic);
        Assert.Contains("UpdateCheckAttemptOutcome.Failure", automatic);
        Assert.Contains("UpdateCheckAttemptOutcome.Canceled", automatic);
    }

    [Fact]
    public void HiddenWindowKeepsTheUpdateResultWithoutFailureOrDownload()
    {
        var updates = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");
        var manual = MethodBody(updates, "CheckForUpdatesAsync");
        var prompt = manual.IndexOf("IsUpdatePromptAvailable", StringComparison.Ordinal);
        var confirm = manual.IndexOf("ConfirmUpdateDownloadAsync", StringComparison.Ordinal);
        var download = manual.IndexOf("DownloadUpdateAsync", StringComparison.Ordinal);

        Assert.True(prompt >= 0 && prompt < confirm, "Visibility must be checked before the modal.");
        Assert.True(confirm < download, "A download can only start after the confirmation.");
        var hiddenBranch = manual[prompt..confirm];
        Assert.Contains("请打开窗口后重新检查", hiddenBranch);
        Assert.DoesNotContain("UpdateCheckStatus.Fail(", hiddenBranch);
    }

    [Fact]
    public void WindowPlacementSavesPhysicalPositionDipSizeAndSourceDpi()
    {
        var window = ReadSource("desktop/EDetection.Desktop/Services/WindowPlacementController.cs");
        var restore = MethodBody(window, "RestoreWindowPlacement");

        Assert.Contains("WindowPlacementPolicy.FitToWorkArea(", window);
        Assert.Contains("ResolveRestoreBounds(", restore);
        Assert.Contains("FindTargetDisplayArea(", window);
        Assert.Contains("GetScaleForWorkArea(", window);
        Assert.Contains("DisplayArea.GetFromPoint(", window);
        Assert.Contains("DisplayAreaFallback.None", window);
        Assert.Contains("stored.Version < WindowPlacementPolicy.CurrentVersion", restore);
        Assert.Contains("AppWindow.Position.X", window);
        Assert.Contains("AppWindow.Size.Width", window);
        Assert.Contains("WindowPlacementPolicy.ToDip(bounds.Width, scale)", window);
        Assert.Contains("WindowPlacementPolicy.ToDip(bounds.Height, scale)", window);
        Assert.Contains("scale * 96", window);
        Assert.Contains("GetWindowScale()", window);
        Assert.Contains("ViewModel.WindowPlacementDpi", window);
    }

    private static string MethodBody(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            $@"(?:private|public|internal)\s+(?:static\s+)?(?:async\s+)?(?:bool|void|Task(?:<[^>]+>)?)[^(]*\b{methodName}\b[\s\S]*?\n    }}\n",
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
