using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
    : ObservableObject,
        ILlmAssistantSettings
{
    /// <summary>
    /// Raised before an action that consumes visible editor values (start,
    /// import/export).  The shell subscribes and commits TextBox/PasswordBox
    /// text that has not reached its binding yet; without this a start or a
    /// picker opened from a focused field would use the previous value.
    /// </summary>
    public event EventHandler? CommitPendingEditsRequested;

    public void PrepareForShellShutdown()
    {
        _isShellShutdownRequested = true;
        _cancelPromptCts?.Cancel();
        _runCts?.Cancel();
        StopDetectionAutoSaveForShutdown();
        CancelPoetryRefresh();

        if (_runStopwatch.IsRunning)
        {
            StopRunTelemetry();
        }

        DisposeRunTelemetryTimers();
        IsRunCompleting = false;

        if (IsRunning)
        {
            StatusText = "正在退出...";
            SetTaskbarProgress(TaskbarProgressKind.Paused, ProgressPercent);
        }
        else
        {
            FlushDetectionConfig();
        }

        SaveSettings();
    }

    /// <summary>
    /// A close confirmation can be dismissed after the shell has already
    /// prepared for shutdown (for example a tray Exit while Settings was open).
    /// Re-arming auto-save is necessary because
    /// <see cref="StopDetectionAutoSaveForShutdown"/> detaches the debounce
    /// timer; leaving the shutdown flag set would silently disable later
    /// saves for the rest of the process lifetime.
    /// </summary>
    public void ResumeAfterCancelledShellShutdown()
    {
        if (!_isShellShutdownRequested)
        {
            return;
        }

        _isShellShutdownRequested = false;
        if (_detectionAutoSaveTimer is null)
        {
            InitializeDetectionAutoSave();
        }
    }

    public int WindowLeft { get; private set; } = -1;

    public int WindowTop { get; private set; } = -1;

    public int WindowWidth { get; private set; }

    public int WindowHeight { get; private set; }

    public int WindowPlacementVersion { get; private set; }

    public int WindowPlacementDpi { get; private set; }

    public bool IsWindowMaximized { get; private set; }
}
