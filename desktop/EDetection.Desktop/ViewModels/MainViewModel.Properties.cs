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
        INtfyNotificationSettings,
        ILlmAssistantSettings
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShellStatus))]
    public partial TaskbarProgressKind TaskbarProgressKind { get; set; } = TaskbarProgressKind.None;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShellStatus))]
    public partial double TaskbarProgressPercent { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    public partial string InputDirectory { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    public partial string OutputDirectory { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    [NotifyPropertyChangedFor(nameof(DetectionConfigStatusText))]
    public partial string ConfigPath { get; set; } = "config.json";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingConfigPathChange))]
    [NotifyPropertyChangedFor(nameof(DetectionConfigStatusText))]
    [NotifyPropertyChangedFor(nameof(PendingConfigPathDisplay))]
    public partial string PendingConfigPath { get; set; } = "config.json";

    // The editable field shows only the file name; the full path stays in the
    // tooltip so a directory wall never dominates the settings page.
    public string PendingConfigPathDisplay
    {
        get => FormatPathLeaf(PendingConfigPath, "");
        set
        {
            var trimmed = value?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                PendingConfigPath = "";
                return;
            }

            try
            {
                if (!Path.IsPathRooted(trimmed)
                    && !trimmed.Contains(Path.DirectorySeparatorChar)
                    && !trimmed.Contains(Path.AltDirectorySeparatorChar))
                {
                    var directory = Path.GetDirectoryName(_activeDetectionConfigPath);
                    if (string.IsNullOrWhiteSpace(directory))
                    {
                        directory = Path.GetDirectoryName(PendingConfigPath);
                    }

                    if (!string.IsNullOrWhiteSpace(directory))
                    {
                        PendingConfigPath = Path.Combine(directory, trimmed);
                        return;
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
            {
                // Keep what the user typed; validation reports the bad path
                // instead of the binding setter throwing.
            }

            PendingConfigPath = trimmed;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetectionConfigStatusText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDetectionSettingsCommand)), NotifyPropertyChangedFor(nameof(CanApplyDetectionSettings))]
    public partial bool IsDetectionConfigDirty { get; set; }

    public bool HasPendingConfigPathChange =>
        !string.Equals(ConfigPath, PendingConfigPath, StringComparison.OrdinalIgnoreCase);

    public string DetectionConfigStatusText =>
        string.IsNullOrWhiteSpace(_activeDetectionConfigPath)
            ? $"检测设置尚未载入，请载入有效文件或另存为。待选择：{FormatPathLeaf(PendingConfigPath, "未选择")}"
            : IsDetectionConfigDirty
            ? $"检测设置有未保存的修改。当前文件：{FormatPathLeaf(ConfigPath, "检测设置文件")}"
            : HasPendingConfigPathChange
                ? $"待载入文件尚未生效。当前文件：{FormatPathLeaf(ConfigPath, "检测设置文件")}"
                : $"当前生效文件：{FormatPathLeaf(ConfigPath, "检测设置文件")}";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool WriteReport { get; set; } = true;

    [ObservableProperty]
    public partial bool CloseToTrayOnClose { get; set; }

    [ObservableProperty]
    public partial bool StartMinimizedToTray { get; set; }

    [ObservableProperty]
    public partial bool AutoStartOnSignIn { get; set; }

    [ObservableProperty]
    public partial string StartupIntegrationStatusText { get; set; } = "登录后自动启动未启用";

    [ObservableProperty]
    public partial bool EnableDesktopNotifications { get; set; } = true;

    [ObservableProperty]
    public partial bool EnableLlmAssistant { get; set; }

    [ObservableProperty]
    public partial string LlmEndpoint { get; set; } = "";

    [ObservableProperty]
    public partial string LlmModel { get; set; } = "";

    [ObservableProperty]
    public partial string PendingLlmApiKey { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearLlmApiKeyCommand))]
    public partial string LlmApiKeyStatusText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearLlmApiKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearAllSavedSecretsCommand))]
    public partial bool HasLlmApiKey { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestLlmConnectionCommand))]
    public partial bool IsTestingLlmConnection { get; set; }

    [ObservableProperty]
    public partial bool EnableNtfyNotifications { get; set; }

    [ObservableProperty]
    public partial string NtfyServerUrl { get; set; } = "https://ntfy.sh";

    [ObservableProperty]
    public partial string NtfyTopic { get; set; } = "";

    [ObservableProperty]
    public partial int SelectedNtfyPriorityIndex { get; set; } = 2;

    [ObservableProperty]
    public partial string PendingNtfyToken { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearNtfyTokenCommand))]
    public partial string NtfyTokenStatusText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearNtfyTokenCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearAllSavedSecretsCommand))]
    public partial bool HasNtfyToken { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendTestNtfyNotificationCommand))]
    public partial bool IsSendingTestNtfyNotification { get; set; }

    [ObservableProperty]
    public partial bool EnableBarkNotifications { get; set; }

    [ObservableProperty]
    public partial string BarkServerUrl { get; set; } = "https://api.day.app";

    [ObservableProperty]
    public partial string BarkGroup { get; set; } = "E-Detection";

    [ObservableProperty]
    public partial string PendingBarkDeviceKey { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearBarkDeviceKeyCommand))]
    public partial string BarkDeviceKeyStatusText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearBarkDeviceKeyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearAllSavedSecretsCommand))]
    public partial bool HasBarkDeviceKey { get; set; }

    /// <summary>
    /// Drives the single cleanup entry for secrets kept outside settings.json.
    /// </summary>
    public bool HasAnySavedSecret => HasLlmApiKey || HasNtfyToken || HasBarkDeviceKey;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendTestBarkNotificationCommand))]
    public partial bool IsSendingTestBarkNotification { get; set; }

    // One observable drives the startup check.  A separate "自动检查更新"
    // switch duplicated this dropdown and could contradict it.
    [ObservableProperty]
    public partial int SelectedUpdateChannelIndex { get; set; }

    [ObservableProperty]
    public partial string UpdateFeedUrl { get; set; } = "https://github.com/osGex0o0II/E-Detection/releases/latest";

    [ObservableProperty]
    public partial string UpdateStatusText { get; set; } = "尚未检查更新";

    [ObservableProperty]
    public partial string UpdateStatusToolTipText { get; set; } = "尚未检查更新";

    partial void OnUpdateStatusTextChanged(string value) =>
        UpdateStatusToolTipText = value;

    [ObservableProperty]
    public partial string LatestReleaseUrl { get; set; } = "";

    [ObservableProperty]
    public partial string LatestInstallerName { get; set; } = "";

    [ObservableProperty]
    public partial string LatestInstallerDownloadUrl { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenUpdateFeedCommand))]
    public partial bool IsCheckingForUpdates { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckForUpdatesCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenUpdateFeedCommand))]
    public partial bool IsDownloadingUpdateInstaller { get; set; }

    public bool ShouldCheckForUpdatesOnStartup => SelectedUpdateChannelIndex == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShellStatus))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyPropertyChangedFor(nameof(CanEditRunConfiguration))]
    [NotifyPropertyChangedFor(nameof(CancelCommandVisibility))]
    [NotifyPropertyChangedFor(nameof(StatusProgressVisibility))]
    [NotifyPropertyChangedFor(nameof(RunTelemetryVisibility))]
    [NotifyPropertyChangedFor(nameof(CompletionActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(FailureActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchContextText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeVisibility))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    [NotifyPropertyChangedFor(nameof(SettingsRunningBannerVisibility))]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveSettingsFromPageCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDetectionSettingsCommand)), NotifyPropertyChangedFor(nameof(CanApplyDetectionSettings))]
    [NotifyCanExecuteChangedFor(nameof(ResetSettingsToDefaultsCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseSelectedReportDirectoriesCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyCompletionSummaryCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShellStatus))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(FailureActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityVisibility))]
    [NotifyPropertyChangedFor(nameof(FailureActionTitleText))]
    [NotifyPropertyChangedFor(nameof(FailureActionBodyText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    [NotifyCanExecuteChangedFor(nameof(CopyCompletionSummaryCommand))]
    public partial string StatusText { get; set; } = "就绪";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProcessedSummary))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProcessedSummary))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressPercent))]
    [NotifyPropertyChangedFor(nameof(RunTelemetryVisibility))]
    public partial int TotalFiles { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProcessedSummary))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProcessedSummary))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    [NotifyPropertyChangedFor(nameof(RunTelemetryVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressIsIndeterminate))]
    public partial int ProcessedFiles { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchAnomalyFiles))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    public partial int AnomalyFiles { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchAnomalyRecords))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    public partial int AnomalyRecords { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchSkippedFiles))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    public partial int SkippedFiles { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressPercent))]
    public partial double ProgressPercent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportPath))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportPathText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportPathToolTip))]
    [NotifyPropertyChangedFor(nameof(ReportActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityTitleText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchContextText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeVisibility))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessText))]
    [NotifyPropertyChangedFor(nameof(RunSetupReadinessDetailText))]
    [NotifyCanExecuteChangedFor(nameof(OpenCurrentReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenCurrentReportFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyCurrentReportPathCommand))]
    public partial string ReportPath { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopySelectedDetailCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedDetailSourceCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopySelectedDetailSourcePathCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExplainSelectedDetailCommand))]
    public partial ReportDetailPreview? SelectedDetail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShowingReportSnapshot))]
    [NotifyPropertyChangedFor(nameof(WorkbenchModeText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProgressPercent))]
    [NotifyPropertyChangedFor(nameof(WorkbenchProcessedSummary))]
    [NotifyPropertyChangedFor(nameof(WorkbenchAnomalyFiles))]
    [NotifyPropertyChangedFor(nameof(WorkbenchAnomalyRecords))]
    [NotifyPropertyChangedFor(nameof(WorkbenchSkippedFiles))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportPath))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportPathText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportPathToolTip))]
    [NotifyPropertyChangedFor(nameof(ReportActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchActivityTitleText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportButtonText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportFolderButtonText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchContextText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchStatusBadgeVisibility))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportDeviceCount))]
    [NotifyPropertyChangedFor(nameof(WorkbenchHighRiskDevices))]
    [NotifyPropertyChangedFor(nameof(WorkbenchTopIssueTypes))]
    [NotifyPropertyChangedFor(nameof(WorkbenchSensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewTotalCount))]
    [NotifyPropertyChangedFor(nameof(WorkbenchFilteredDetailPreview))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportDeviceCountText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateHint))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    [NotifyPropertyChangedFor(nameof(SnapshotActionsVisibility))]
    [NotifyPropertyChangedFor(nameof(RunTelemetryVisibility))]
    [NotifyPropertyChangedFor(nameof(CompletionActionsVisibility))]
    [NotifyCanExecuteChangedFor(nameof(OpenCurrentReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenCurrentReportFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyCurrentReportPathCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowCurrentRunCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyCompletionSummaryCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenFirstAnomalySourceCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedReportCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedReportFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseSelectedReportDirectoriesCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveSelectedReportCommand))]
    [NotifyPropertyChangedFor(nameof(HasSelectedReport))]
    public partial RecentReport? SelectedReport { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportDeviceCount))]
    [NotifyPropertyChangedFor(nameof(WorkbenchReportDeviceCountText))]
    public partial int ReportDeviceCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchSensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    public partial int SensorOfflineDevices { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchSensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    public partial int SensorFaultRows { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchSensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionTitleText))]
    [NotifyPropertyChangedFor(nameof(CompletionActionBodyText))]
    public partial int SensorMissingRows { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SensorOverviewText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchSensorOverviewText))]
    public partial int SensorSkippedRows { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchFilteredDetailPreview))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateHint))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    public partial string DetailSearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchFilteredDetailPreview))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateHint))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    public partial int SelectedSeverityFilterIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchFilteredDetailPreview))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateHint))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    public partial int SelectedIssueTypeFilterIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailSortStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailSeverityHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailDeviceHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailIssueHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailValueHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailRecommendationHeaderText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchFilteredDetailPreview))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateHint))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    public partial string SelectedDetailSortKey { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailSortStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailSeverityHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailDeviceHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailIssueHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailValueHeaderText))]
    [NotifyPropertyChangedFor(nameof(DetailRecommendationHeaderText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchFilteredDetailPreview))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    public partial bool DetailSortDescending { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewTotalCount))]
    [NotifyPropertyChangedFor(nameof(WorkbenchDetailPreviewStatusText))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateTitle))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateHint))]
    [NotifyPropertyChangedFor(nameof(DetailTableEmptyStateVisibility))]
    public partial int DetailPreviewTotalCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LlmDetailExplanationVisibility))]
    public partial string LlmDetailExplanationText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExplainSelectedDetailCommand))]
    public partial bool IsExplainingSelectedDetail { get; set; }

    public Visibility LlmDetailExplanationVisibility =>
        string.IsNullOrWhiteSpace(LlmDetailExplanationText) ? Visibility.Collapsed : Visibility.Visible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeMode))]
    public partial int SelectedThemeIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackdropMode))]
    public partial int SelectedBackdropIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PoetryStatusVisibility))]
    public partial bool EnablePoetryStatus { get; set; }

    [ObservableProperty]
    public partial string PoetryServiceUrl { get; set; } = "https://poetry.palemoky.com/";

    [ObservableProperty]
    public partial int SelectedPoetryLanguageIndex { get; set; }

    // Empty means "random"; the stored value is one of the exact names from
    // the service's /api/types response.
    [ObservableProperty]
    public partial string SelectedPoetryGenre { get; set; } = "";

    // The ComboBox works on list indices so the first item can be a friendly
    // "random" label while the persisted value stays an empty string.
    [ObservableProperty]
    public partial int SelectedPoetryGenreIndex { get; set; }

    public IReadOnlyList<string> PoetryGenreOptions => PoetryGenreCatalog.DisplayOptions;

    [ObservableProperty]
    public partial string PoetryStatusText { get; set; } = "山重水复疑无路，柳暗花明又一村。";

    [ObservableProperty]
    public partial string PoetryStatusSourceText { get; set; } = "陆游 · 游山西村";

    public Visibility PoetryStatusVisibility =>
        EnablePoetryStatus ? Visibility.Visible : Visibility.Collapsed;

    [ObservableProperty]
    public partial bool IsSettingsFeedbackOpen { get; set; }

    [ObservableProperty]
    public partial string SettingsFeedbackText { get; set; } = "";

    [ObservableProperty]
    public partial InfoBarSeverity SettingsFeedbackSeverity { get; set; } = InfoBarSeverity.Informational;

    // Picker failures on the run-setup pane cannot use the settings footer,
    // which is not visible on that page, so they get their own surface.
    [ObservableProperty]
    public partial bool IsRunSetupFeedbackOpen { get; set; }
    [ObservableProperty]
    public partial string RunSetupFeedbackText { get; set; } = "";
    [ObservableProperty]
    public partial InfoBarSeverity RunSetupFeedbackSeverity { get; set; } = InfoBarSeverity.Warning;

    [ObservableProperty]
    public partial double VoltageMinThreshold { get; set; } = 353.0;

    [ObservableProperty]
    public partial double VoltageMaxThreshold { get; set; } = 430.0;

    [ObservableProperty]
    public partial double CurrentMaxThreshold { get; set; } = 1000.0;

    [ObservableProperty]
    public partial double CurrentUnbalanceMaxThreshold { get; set; } = 0.15;

    [ObservableProperty]
    public partial double ActivePowerMinThreshold { get; set; }

    [ObservableProperty]
    public partial double PowerFactorMinThreshold { get; set; } = 0.9;

    [ObservableProperty]
    public partial double TemperatureMinThreshold { get; set; }

    [ObservableProperty]
    public partial double TemperatureMaxThreshold { get; set; } = 70.0;

    [ObservableProperty]
    public partial double CurrentActiveMinThreshold { get; set; } = 1.0;

    [ObservableProperty]
    public partial double FreezeCountThreshold { get; set; } = 3;

    [ObservableProperty]
    public partial double FreezeStdThreshold { get; set; } = 0.01;

    [ObservableProperty]
    public partial double VoltageImbalanceThreshold { get; set; } = 0.02;

    [ObservableProperty]
    public partial bool CurrentOverloadEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool CurrentUnbalanceEnabled { get; set; }

    [ObservableProperty]
    public partial bool PowerFactorEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailValueColumnVisibility))]
    [NotifyPropertyChangedFor(nameof(DetailValueColumnWidth))]
    public partial bool DetailOutputEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkbenchContextText))]
    public partial string ActiveRunSummaryText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CancelConfirmationVisibility))]
    [NotifyPropertyChangedFor(nameof(CancelButtonText))]
    public partial bool IsCancelConfirmationPending { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailureActionBodyText))]
    [NotifyPropertyChangedFor(nameof(FailureActionsVisibility))]
    public partial string LastFailureText { get; set; } = "暂无失败";

    partial void OnSelectedThemeIndexChanged(int value) => SaveAppearanceSettings();

    partial void OnSelectedBackdropIndexChanged(int value) => SaveAppearanceSettings();

    partial void OnCloseToTrayOnCloseChanged(bool value) => SavePreferenceSettings();

    partial void OnStartMinimizedToTrayChanged(bool value) => SavePreferenceSettings();

    partial void OnAutoStartOnSignInChanged(bool value)
    {
        if (!_settingsLoaded || _syncingStartupPreference)
        {
            UpdateStartupIntegrationStatus(_startup.GetStatus());
            return;
        }

        try
        {
            _startup.SetEnabled(value);
            UpdateStartupIntegrationStatus(_startup.GetStatus());
            RefreshDesktopHealth();
            SavePreferenceSettings();
        }
        catch (Exception ex)
        {
            StartupIntegrationStatusText = value
                ? $"启用登录自启动失败: {ex.Message}"
                : $"关闭登录自启动失败: {ex.Message}";
            _syncingStartupPreference = true;
            var startupStatus = _startup.GetStatus();
            AutoStartOnSignIn = startupStatus.IsEnabled;
            _syncingStartupPreference = false;
            RefreshDesktopHealth();
            SavePreferenceSettings();
        }
    }

    partial void OnEnableDesktopNotificationsChanged(bool value)
    {
        RefreshDesktopHealth();
        SavePreferenceSettings();
    }

    partial void OnEnableLlmAssistantChanged(bool value) => SavePreferenceSettings();

    partial void OnLlmEndpointChanged(string value) => SavePreferenceSettings();

    partial void OnLlmModelChanged(string value) => SavePreferenceSettings();

    partial void OnEnableNtfyNotificationsChanged(bool value) => SavePreferenceSettings();

    partial void OnNtfyServerUrlChanged(string value) => SavePreferenceSettings();

    partial void OnNtfyTopicChanged(string value) => SavePreferenceSettings();

    partial void OnEnableBarkNotificationsChanged(bool value) => SavePreferenceSettings();

    partial void OnBarkServerUrlChanged(string value) => SavePreferenceSettings();

    partial void OnBarkGroupChanged(string value) => SavePreferenceSettings();

    partial void OnSelectedNtfyPriorityIndexChanged(int value)
    {
        var normalized = Math.Clamp(value, 0, 4);
        if (normalized != value)
        {
            SelectedNtfyPriorityIndex = normalized;
            return;
        }

        SavePreferenceSettings();
    }

    partial void OnSelectedUpdateChannelIndexChanged(int value)
    {
        var normalized = Math.Clamp(value, 0, 1);
        if (normalized != value)
        {
            SelectedUpdateChannelIndex = normalized;
            return;
        }

        OnPropertyChanged(nameof(ShouldCheckForUpdatesOnStartup));
        SavePreferenceSettings();
    }

    partial void OnUpdateFeedUrlChanged(string value) => SavePreferenceSettings();

    partial void OnWriteReportChanged(bool value)
    {
        RefreshLocalDiagnostics();
        SavePreferenceSettings();
    }

    partial void OnInputDirectoryChanged(string value)
    {
        RefreshLocalDiagnostics();
        SavePreferenceSettings();
    }

    partial void OnOutputDirectoryChanged(string value)
    {
        RefreshLocalDiagnostics();
        SavePreferenceSettings();
    }

    partial void OnConfigPathChanged(string value)
    {
        PendingConfigPath = value;
        OnPropertyChanged(nameof(HasPendingConfigPathChange));
        OnPropertyChanged(nameof(DetectionConfigStatusText));
        RefreshLocalDiagnostics();
        SavePreferenceSettings();
    }

    partial void OnVoltageMinThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnVoltageMaxThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnCurrentMaxThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnCurrentUnbalanceMaxThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnActivePowerMinThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnPowerFactorMinThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnTemperatureMinThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnTemperatureMaxThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnCurrentActiveMinThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnFreezeCountThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnFreezeStdThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnVoltageImbalanceThresholdChanged(double value) => RefreshDetectionConfigDirty();
    partial void OnCurrentOverloadEnabledChanged(bool value) => RefreshDetectionConfigDirty();
    partial void OnCurrentUnbalanceEnabledChanged(bool value) => RefreshDetectionConfigDirty();
    partial void OnPowerFactorEnabledChanged(bool value) => RefreshDetectionConfigDirty();
    partial void OnDetailOutputEnabledChanged(bool value) => RefreshDetectionConfigDirty();

    partial void OnSelectedReportChanged(RecentReport? value)
    {
        if (!ReferenceEquals(ReportHistory.SelectedReport, value))
        {
            ReportHistory.SelectedReport = value;
        }

        SelectedDetail = null;
        RefreshDetailPreview();
    }

    partial void OnDetailSearchTextChanged(string value) => QueueDetailSearchRefresh();

    partial void OnSelectedSeverityFilterIndexChanged(int value) => RefreshDetailPreviewForFilterChange();

    partial void OnSelectedIssueTypeFilterIndexChanged(int value) => RefreshDetailPreviewForFilterChange();

    partial void OnSelectedDetailSortKeyChanged(string value) => RefreshDetailPreviewForFilterChange();

    partial void OnDetailSortDescendingChanged(bool value) => RefreshDetailPreviewForFilterChange();

    partial void OnSelectedDetailChanged(ReportDetailPreview? value)
    {
        // Every selection change invalidates the previous explanation, even
        // mid-request: otherwise the panel keeps describing the old row and
        // can sit on "正在生成..." forever when the in-flight request is
        // discarded.
        LlmDetailExplanationText = "";
    }

}
