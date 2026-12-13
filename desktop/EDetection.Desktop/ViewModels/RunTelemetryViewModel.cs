using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public sealed partial class RunTelemetryViewModel(
    RunTelemetryService telemetry) : ObservableObject
{
    [ObservableProperty]
    public partial string CurrentFileText { get; set; } = "";

    [ObservableProperty]
    public partial string ElapsedText { get; set; } = RunDurationFormatter.Zero;

    [ObservableProperty]
    public partial string SpeedText { get; set; } = "—";

    [ObservableProperty]
    public partial string ProgressDetailText { get; set; } = "尚未开始";

    [ObservableProperty]
    public partial bool IsIndeterminate { get; set; }

    [ObservableProperty]
    public partial bool ShowError { get; set; }

    [ObservableProperty]
    public partial bool ShowPaused { get; set; }

    public void Start()
    {
        CurrentFileText = "准备中";
        Apply(telemetry.InitialSnapshot);
    }

    public void Stop(
        TimeSpan elapsed,
        bool isRunning,
        int processedFiles,
        int totalFiles,
        double progressPercent,
        RunTelemetryPhase phase)
    {
        Update(
            elapsed,
            isRunning,
            processedFiles,
            totalFiles,
            progressPercent,
            phase);
    }

    public void Update(
        TimeSpan elapsed,
        bool isRunning,
        int processedFiles,
        int totalFiles,
        double progressPercent,
        RunTelemetryPhase phase)
    {
        Apply(telemetry.Build(
            elapsed,
            isRunning,
            processedFiles,
            totalFiles,
            progressPercent,
            phase));
    }

    public void Reset()
    {
        CurrentFileText = "";
        Apply(telemetry.ResetSnapshot);
    }

    public void ApplyCurrentFile(string text) => CurrentFileText = text;

    private void Apply(RunTelemetrySnapshot snapshot)
    {
        ElapsedText = snapshot.ElapsedText;
        SpeedText = snapshot.SpeedText;
        ProgressDetailText = snapshot.ProgressDetailText;
        IsIndeterminate = snapshot.IsIndeterminate;
        ShowError = snapshot.ShowError;
        ShowPaused = snapshot.ShowPaused;
    }
}
