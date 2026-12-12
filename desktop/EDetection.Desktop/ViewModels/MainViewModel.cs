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
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
    : ObservableObject,
        ILlmAssistantSettings
{
    public const int MinWindowWidthDip = WindowPlacementPolicy.MinWidthDip;
    public const int MinWindowHeightDip = WindowPlacementPolicy.MinHeightDip;
    public const int DefaultWindowWidthDip = WindowPlacementPolicy.DefaultWidthDip;
    public const int DefaultWindowHeightDip = WindowPlacementPolicy.DefaultHeightDip;
    private const string WindowsNotificationSettingsUri = "ms-settings:notifications";

    private readonly SettingsService _settings;
    private readonly DetectionConfigService _detectionConfig;
    private readonly DesktopDiagnosticsService _diagnostics;
    private readonly RunEventService _runEvents;
    private readonly ReportDetailPreviewService _detailPreview;
    private readonly RunStateService _runState;
    private readonly StartupService _startup;
    private readonly SecureCredentialService _credentials;
    private readonly NtfyNotificationService _ntfyNotifications;
    private readonly BarkNotificationService _barkNotifications;
    private readonly PushChannelDispatcher _pushDispatcher;
    private readonly LlmAssistantService _llmAssistant;
    private readonly UpdateCheckService _updateCheck;
    private readonly UpdateSourceSelector _updateSources;
    private readonly UpdateDownloadService _updateDownload;
    private readonly PoetryStatusService _poetryStatus;
    private readonly ReportSummaryComposer _reportSummaryComposer;
    private readonly Stopwatch _runStopwatch = new();
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _cancelPromptCts;
    private bool _settingsLoaded;
    private bool _desktopNotificationSent;
    private bool _syncingStartupPreference;
    private bool _isShellShutdownRequested;
    private bool _applyingDetectionConfig;
    private string _activeDetectionConfigPath = "";
    private DetectionConfigSettings _loadedDetectionConfig = new();

    public MainViewModel(
        SettingsService settings,
        DetectionConfigService detectionConfig,
        DesktopDiagnosticsService diagnostics,
        ReportHistoryService reportHistory,
        RuntimeLogService runtimeLogs,
        RunTelemetryService runTelemetry,
        RunEventService runEvents,
        ReportDetailPreviewService detailPreview,
        RunStateService runState,
        StartupService startup,
        SecureCredentialService? credentials = null,
        NtfyNotificationService? ntfyNotifications = null,
        BarkNotificationService? barkNotifications = null,
        PushChannelDispatcher? pushDispatcher = null,
        LlmAssistantService? llmAssistant = null,
        UpdateCheckService? updateCheck = null,
        UpdateSourceSelector? updateSources = null,
        UpdateDownloadService? updateDownload = null,
        PoetryStatusService? poetryStatus = null,
        DesktopHealthService? desktopHealth = null,
        ReportSummaryComposer? reportSummaryComposer = null)
    {
        _settings = settings;
        _detectionConfig = detectionConfig;
        _diagnostics = diagnostics;
        _runEvents = runEvents;
        _detailPreview = detailPreview;
        _runState = runState;
        _startup = startup;
        _credentials = credentials ?? new SecureCredentialService();
        _ntfyNotifications = ntfyNotifications ?? new NtfyNotificationService(_credentials);
        _barkNotifications = barkNotifications ?? new BarkNotificationService(_credentials);
        _pushDispatcher = pushDispatcher ?? new PushChannelDispatcher(
            _ntfyNotifications,
            _barkNotifications);
        _llmAssistant = llmAssistant ?? new LlmAssistantService(_credentials);
        _updateCheck = updateCheck ?? new UpdateCheckService();
        _updateSources = updateSources ?? new UpdateSourceSelector();
        _updateDownload = updateDownload ?? new UpdateDownloadService();
        _poetryStatus = poetryStatus ?? new PoetryStatusService();
        _poetryCache = new PoetryCacheService();
        _poetryPolicy = new PoetryRefreshPolicy(
            new PoetryStatusSnapshot(PoetryStatusText, PoetryStatusSourceText, true));
        _reportSummaryComposer = reportSummaryComposer ?? new ReportSummaryComposer();
        Diagnostics = new DiagnosticsViewModel();
        RunTelemetry = new RunTelemetryViewModel(runTelemetry);
        RuntimeLogs = new RuntimeLogViewModel(runtimeLogs);
        ReportHistory = new ReportHistoryViewModel(reportHistory);
        DesktopHealth = new DesktopHealthViewModel(
            desktopHealth ?? new DesktopHealthService(),
            _startup,
            _settings);
        var saved = _settings.Load();
        InputDirectory = saved.InputDirectory;
        OutputDirectory = saved.OutputDirectory;
        InitializeDetectionConfig(saved.ConfigPath);
        WriteReport = saved.WriteReport;
        CloseToTrayOnClose = saved.CloseToTrayOnClose;
        StartMinimizedToTray = saved.StartMinimizedToTray;
        var startupStatus = _startup.GetStatus();
        AutoStartOnSignIn = startupStatus.IsEnabled;
        EnableDesktopNotifications = saved.EnableDesktopNotifications;
        AutomaticUpdateChecksEnabled = saved.AutomaticUpdateChecksEnabled;
        SelectedUpdateCheckIntervalIndex = Math.Clamp(
            saved.SelectedUpdateCheckIntervalIndex,
            0,
            UpdateCheckSchedulePolicy.Intervals.Count - 1);
        LastUpdateCheckUtc = saved.LastUpdateCheckUtc;
        LastUpdateCheckVersion = saved.LastUpdateCheckVersion ?? "";
        _lastNotifiedUpdateVersion = saved.LastNotifiedUpdateVersion ?? "";
        _lastNotifiedUpdateUtc = saved.LastNotifiedUpdateUtc;
        EnableLlmAssistant = saved.EnableLlmAssistant;
        LlmEndpoint = saved.LlmEndpoint;
        LlmModel = saved.LlmModel;
        SyncLlmPresetSelectionFromSettings();
        MigrateLegacyLlmApiKeyForCurrentEndpoint();
        InitializePushChannels(saved);
        RefreshSecureCredentialStatus();
        RuntimeLogs.SelectedRetentionIndex = Math.Clamp(saved.SelectedLogRetentionIndex, 0, 3);
        SelectedThemeIndex = Math.Clamp(saved.SelectedThemeIndex, 0, 2);
        SelectedBackdropMaterial = BackdropSupportPolicy.NormalizeMaterial(saved.SelectedBackdropMaterial);
        EnablePoetryStatus = saved.EnablePoetryStatus;
        PoetryServiceUrl = string.IsNullOrWhiteSpace(saved.PoetryServiceUrl)
            ? "https://poetry.palemoky.com/"
            : saved.PoetryServiceUrl;
        SelectedPoetryLanguageIndex = Math.Clamp(saved.SelectedPoetryLanguageIndex, 0, 1);
        SelectedPoetryGenre = PoetryGenreCatalog.Normalize(saved.SelectedPoetryGenre);
        ApplyInitialPoetryFromCache();
        WindowLeft = saved.WindowLeft;
        WindowTop = saved.WindowTop;
        WindowWidth = saved.WindowWidth;
        WindowHeight = saved.WindowHeight;
        IsWindowMaximized = saved.IsWindowMaximized;
        WindowPlacementVersion = saved.WindowPlacementVersion;
        ReportHistory.Load(saved.RecentReports, saved.SelectedRecentReportLimitIndex);
        ReportHistory.PropertyChanged += ReportHistory_PropertyChanged;
        Diagnostics.PropertyChanged += Diagnostics_PropertyChanged;
        RunTelemetry.PropertyChanged += RunTelemetry_PropertyChanged;
        RuntimeLogs.PropertyChanged += RuntimeLogs_PropertyChanged;
        RefreshLocalDiagnostics();
        RefreshDesktopHealth();
        PoetryConnectivityStatus.Reset("尚未检测");
        GitHubConnectivityStatus.Reset("尚未检测");
        InitializeDetectionAutoSave();

        _settingsLoaded = true;
    }

    public ObservableCollection<DetectionLogItem> LogItems => RuntimeLogs.LogItems;

    public ObservableCollection<DetectionLogItem> FilteredLogItems => RuntimeLogs.FilteredLogItems;

    public ObservableCollection<string> LogKindFilters => RuntimeLogs.LogKindFilters;

    public ObservableCollection<RecentReport> RecentReports => ReportHistory.RecentReports;

    public ObservableCollection<RecentReport> FilteredRecentReports => ReportHistory.FilteredRecentReports;

    public ObservableCollection<ReportDeviceSummary> HighRiskDevices { get; } = [];

    public ObservableCollection<ReportIssueType> TopIssueTypes { get; } = [];

    public ObservableCollection<ReportDetailPreview> DetailPreview { get; } = [];

    public ObservableCollection<ReportDetailPreview> FilteredDetailPreview { get; } = [];

    public ObservableCollection<string> DetailIssueTypeFilters { get; } = ["全部类型"];

    public bool HasSelectedReport => SelectedReport is not null;

    public bool IsIdle => !IsRunning;

    public bool CanEditRunConfiguration => !IsRunning;

    // Settings stay reachable during a run, but several controls silently
    // grey out.  A banner explains why instead of leaving dead controls.
    public Visibility SettingsRunningBannerVisibility => IsRunning
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility CancelCommandVisibility => IsRunning
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility StatusProgressVisibility => IsRunning
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility RunTelemetryVisibility =>
        SelectedReport is null
        && (IsRunning
            || TotalFiles > 0
            || ProcessedFiles > 0
            || !string.IsNullOrWhiteSpace(CurrentFileText))
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility CancelConfirmationVisibility => IsCancelConfirmationPending
        ? Visibility.Visible
        : Visibility.Collapsed;

    public string CancelButtonText => IsCancelConfirmationPending ? "确认取消" : "取消";

    public string CancelConfirmationText =>
        "再次按 Esc 或点击“确认取消”即可停止检测，当前检测任务会被终止。";

    public string ProcessedSummary => TotalFiles > 0
        ? $"{ProcessedFiles}/{TotalFiles}"
        : ProcessedFiles.ToString();

    public string ProgressText => $"{ProgressPercent:0}%";

    public string SensorOverviewText =>
        $"离线 {SensorOfflineDevices} · 传感器故障 {SensorFaultRows} · 未配置 {SensorMissingRows} · 跳过 {SensorSkippedRows}";

    public string DetailPreviewStatusText => DetailPreviewTotalCount > 0
        ? BuildPreviewStatusText(FilteredDetailPreview.Count(), DetailPreviewTotalCount)
        : "暂无异常明细";

    public int WorkbenchReportDeviceCount => SelectedReport?.DeviceCount ?? ReportDeviceCount;

    public IEnumerable<ReportDeviceSummary> WorkbenchHighRiskDevices =>
        SelectedReport is { } report ? report.HighRiskDevices : HighRiskDevices;

    public IEnumerable<ReportIssueType> WorkbenchTopIssueTypes =>
        SelectedReport is { } report ? report.TopIssueTypes : TopIssueTypes;

    public string WorkbenchSensorOverviewText => SelectedReport is { } report
        ? SensorOverviewTextFrom(report.SensorOverview)
        : SensorOverviewText;

    public int WorkbenchDetailPreviewTotalCount =>
        SelectedReport?.DetailPreviewCount ?? DetailPreviewTotalCount;

    public IEnumerable<ReportDetailPreview> WorkbenchFilteredDetailPreview =>
        SelectedReport is { } report
            ? _detailPreview.Filter(
                report.DetailPreview,
                DetailIssueTypeFilters,
                BuildDetailFilterState())
            : FilteredDetailPreview;

    public string WorkbenchDetailPreviewStatusText => WorkbenchDetailPreviewTotalCount > 0
        ? BuildPreviewStatusText(WorkbenchFilteredDetailPreview.Count(), WorkbenchDetailPreviewTotalCount)
        : "暂无异常明细";

    public Visibility WorkbenchDetailPreviewStatusVisibility =>
        WorkbenchDetailPreviewTotalCount > 0
            ? Visibility.Visible
            : Visibility.Collapsed;

    public string ReportHistoryStatusText => ReportHistory.StatusText;

    public bool IsShowingReportSnapshot => SelectedReport is not null;

    public string WorkbenchModeText => IsShowingReportSnapshot ? "历史报告快照" : "当前检测状态";

    public string WorkbenchStatusText => SelectedReport is { } report
        ? report.FileName
        : StatusText;

    public string WorkbenchProgressText => SelectedReport is { TotalFiles: > 0 }
        ? "历史"
        : ProgressText;

    public double WorkbenchProgressPercent => SelectedReport is { TotalFiles: > 0 }
        ? 100
        : ProgressPercent;

    // Before the first file completes the bar has nothing to show, so a
    // determinate 0% looked like a stalled task.
    public bool WorkbenchProgressIsIndeterminate =>
        IsRunning && ProcessedFiles == 0 && SelectedReport is null;

    public string WorkbenchProcessedSummary => SelectedReport is { } report
        ? (report.TotalFiles > 0 ? $"{report.ProcessedFiles}/{report.TotalFiles}" : "-")
        : ProcessedSummary;

    public int WorkbenchAnomalyFiles => SelectedReport?.AnomalyFiles ?? AnomalyFiles;

    public int WorkbenchAnomalyRecords => SelectedReport?.AnomalyRecords ?? AnomalyRecords;

    public int WorkbenchSkippedFiles => SelectedReport?.SkippedFiles ?? SkippedFiles;

    public string WorkbenchReportPath => SelectedReport?.Path ?? ReportPath;

    public string WorkbenchReportPathText => string.IsNullOrWhiteSpace(WorkbenchReportPath)
        ? "尚未生成报告"
        : FormatPathLeaf(WorkbenchReportPath, "报告");

    public string WorkbenchReportPathToolTip => string.IsNullOrWhiteSpace(WorkbenchReportPath)
        ? "尚未生成报告"
        : WorkbenchReportPath;

    public string WorkbenchReportButtonText => IsShowingReportSnapshot ? "打开选中报告" : "打开最新报告";

    public string WorkbenchReportFolderButtonText => IsShowingReportSnapshot ? "选中报告目录" : "打开所在目录";

    public Visibility ReportActionsVisibility => string.IsNullOrWhiteSpace(WorkbenchReportPath) || ShouldShowCompletionActions
        ? Visibility.Collapsed
        : Visibility.Visible;

    public Visibility WorkbenchActivityVisibility =>
        IsRunning
        || IsCancelConfirmationPending
        || ShouldShowCompletionActions
        || HasActionableFailure
        || IsShowingReportSnapshot
        || !string.IsNullOrWhiteSpace(WorkbenchReportPath)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public string WorkbenchActivityTitleText => IsShowingReportSnapshot
        ? "报告快照"
        : IsRunning
            ? "运行详情"
                : HasActionableFailure
                    ? "处理建议"
                    : ShouldShowCompletionActions
                        ? "完成摘要"
                        : "报告操作";

    public string WorkbenchContextText => SelectedReport is { } report
        ? $"{report.SourceText} · {report.RunMetaText}"
        : IsRunning && !string.IsNullOrWhiteSpace(ActiveRunSummaryText)
            ? ActiveRunSummaryText
            : !string.IsNullOrWhiteSpace(ReportPath)
                ? $"最新运行结果 · {Path.GetFileName(ReportPath)}"
                : "等待检测任务";

    public string WorkbenchStatusBadgeText => SelectedReport is not null
        ? "历史报告"
        : IsRunning
            ? CurrentFileText
                : !string.IsNullOrWhiteSpace(ReportPath)
                    ? "报告已生成"
                    : "待开始";

    public Visibility WorkbenchStatusBadgeVisibility =>
        SelectedReport is not null
        || IsRunning
        || !string.IsNullOrWhiteSpace(ReportPath)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public Visibility RunSetupReadinessVisibility =>
        IsRunning
        || string.IsNullOrWhiteSpace(_activeDetectionConfigPath)
        || RunStatusText.IsFailure(StatusText)
        || StatusText == RunStatusText.Completed
        || !string.IsNullOrWhiteSpace(ReportPath)
            ? Visibility.Visible
            : Visibility.Collapsed;

    public string RunSetupReadinessText
    {
        get
        {
            if (IsRunning)
            {
                return "正在检测";
            }

            if (IsDetectionConfigDirty)
            {
                return "检测设置将自动保存";
            }

            if (string.IsNullOrWhiteSpace(_activeDetectionConfigPath))
            {
                return "需要确认检测设置";
            }

            if (StatusText == RunStatusText.Blocked)
            {
                return "需要处理后再开始";
            }

            if (StatusText == RunStatusText.Failed)
            {
                return "检测未完成";
            }

            if (!string.IsNullOrWhiteSpace(ReportPath))
            {
                return RunStatusText.Completed;
            }

            if (!IsLocalInputReady())
            {
                return "";
            }

            if (!IsConfigReady())
            {
                return "确认检测设置";
            }

            return "准备开始检测";
        }
    }

    public string RunSetupReadinessDetailText
    {
        get
        {
            if (IsRunning)
            {
                return string.IsNullOrWhiteSpace(CurrentFileText)
                    ? "检测正在运行，完成后可在右侧查看结果。"
                    : CurrentFileText;
            }

            if (IsDetectionConfigDirty)
            {
                return "修改会在停止输入后自动保存。";
            }

            if (string.IsNullOrWhiteSpace(_activeDetectionConfigPath))
            {
                return "请检查检测设置，或导入有效文件。";
            }

            if (RunStatusText.IsFailure(StatusText))
            {
                return LastFailureText == "暂无失败"
                    ? DiagnosticActionText
                    : LastFailureText;
            }

            if (!string.IsNullOrWhiteSpace(ReportPath))
            {
                return $"最新报告已生成: {Path.GetFileName(ReportPath)}";
            }

            if (!IsLocalInputReady())
            {
                return "";
            }

            if (!IsConfigReady())
            {
                return "请在设置中确认检测设置和检测规则。";
            }

            return "选择完成后可直接开始，必要检查会自动执行。";
        }
    }

    public ShellStatusSnapshot ShellStatus => new(
        StatusText,
        IsRunning,
        TaskbarProgressKind,
        TaskbarProgressPercent);

    public Visibility FailureActionsVisibility => HasActionableFailure
        ? Visibility.Visible
        : Visibility.Collapsed;

    public string FailureActionTitleText => StatusText == RunStatusText.Blocked
        ? "运行前检查未通过"
        : "检测失败";

    public string FailureActionBodyText => LastFailureText == "暂无失败"
        ? DiagnosticActionText
        : LastFailureText;

    public Visibility SnapshotActionsVisibility => IsShowingReportSnapshot
        ? Visibility.Visible
        : Visibility.Collapsed;

    private bool HasActionableFailure =>
        !IsRunning && RunStatusText.IsFailure(StatusText);

    public string ThemeMode => SelectedThemeIndex switch
    {
        1 => "Light",
        2 => "Dark",
        _ => "Default",
    };

    public string BackdropMode => BackdropSupportPolicy.ResolveMode(
        SelectedBackdropMaterial,
        IsMicaBackdropSupported,
        IsAcrylicBackdropSupported);

    public bool IsMicaBackdropSupported => MicaController.IsSupported();

    public bool IsAcrylicBackdropSupported => DesktopAcrylicController.IsSupported();

    public string BackdropSupportText => BackdropSupportPolicy.SupportText(
        IsMicaBackdropSupported,
        IsAcrylicBackdropSupported);

    public Visibility BackdropSupportVisibility => string.IsNullOrEmpty(BackdropSupportText)
        ? Visibility.Collapsed
        : Visibility.Visible;

    public event EventHandler? AppearanceChanged;

    public event EventHandler<DesktopNotificationRequest>? DesktopNotificationRequested;

    public DesktopHealthViewModel DesktopHealth { get; }

    public DiagnosticsViewModel Diagnostics { get; }

    public RunTelemetryViewModel RunTelemetry { get; }

    public RuntimeLogViewModel RuntimeLogs { get; }

    public ReportHistoryViewModel ReportHistory { get; }
}
