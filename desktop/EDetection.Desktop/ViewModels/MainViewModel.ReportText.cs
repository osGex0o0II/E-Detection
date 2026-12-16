using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
    : ObservableObject
{
    private DetectionBackendEvent? _summaryEvidence;
    private string? _completedSummary;

    private string BuildCompletionSummaryText() =>
        _reportSummaryComposer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = InputDirectory,
            DetailPreview = _summaryEvidence?.FullDetails ?? DetailPreview.ToList(),
            EvidenceNotes = _summaryEvidence?.EvidenceNotes ?? [],
            HighRiskDevices = HighRiskDevices.ToList(),
            TopIssueTypes = TopIssueTypes.ToList(),
            TotalFiles = TotalFiles,
            AnomalyFiles = AnomalyFiles,
            AnomalyRecords = AnomalyRecords,
            SkippedFiles = SkippedFiles,
            ReportDeviceCount = ReportDeviceCount,
            SensorOfflineDevices = SensorOfflineDevices,
            SensorFaultRows = SensorFaultRows,
            SensorMissingRows = SensorMissingRows,
            SensorSkippedRows = SensorSkippedRows,
            ProcessedSummary = ProcessedSummary,
            RunElapsedText = RunElapsedText,
            ReportPath = ReportPath,
        });
}
