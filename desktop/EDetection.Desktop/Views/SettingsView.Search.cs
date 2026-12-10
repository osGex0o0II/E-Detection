using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private bool _settingsSearchHasNoResults;

    private bool _settingsSearchIsTruncated;

    private const int SettingsSearchResultLimit = 8;

    private const int SettingsSearchDebounceMilliseconds = 175;

    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _settingsSearchTimer;
    private AutoSuggestBox? _pendingSearchBox;

    private void SettingsSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            return;
        }

        _pendingSearchBox = sender;
        _settingsSearchTimer.Stop();
        _settingsSearchTimer.Start();
    }

    private void SettingsSearchTimer_Tick(
        Microsoft.UI.Dispatching.DispatcherQueueTimer sender,
        object args)
    {
        sender.Stop();
        if (_pendingSearchBox is { } searchBox)
        {
            ApplySettingsSearchQuery(searchBox);
        }
    }

    private void ApplySettingsSearchQuery(AutoSuggestBox sender)
    {
        var query = sender.Text.Trim();
        var allMatches = string.IsNullOrWhiteSpace(query)
            ? new List<SettingsSearchEntry>()
            : _searchEntries
                .Where(entry => entry.Matches(query))
                .ToList();
        var matches = allMatches.Take(SettingsSearchResultLimit).ToList();
        sender.ItemsSource = matches.Count > 0 ? matches : null;
        _settingsSearchHasNoResults = !string.IsNullOrWhiteSpace(query) && matches.Count == 0;
        _settingsSearchIsTruncated = allMatches.Count > SettingsSearchResultLimit;
        UpdateSearchEmptyState();
    }

    private void SettingsSearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        _settingsSearchTimer.Stop();
        if (args.SelectedItem is not SettingsSearchEntry entry)
        {
            return;
        }

        sender.Text = entry.Title;
        ClearSearchEmptyState();
        NavigateToSearchEntry(entry);
    }

    private void SettingsSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        _settingsSearchTimer.Stop();
        if (args.ChosenSuggestion is SettingsSearchEntry chosenEntry)
        {
            ClearSearchEmptyState();
            NavigateToSearchEntry(chosenEntry);
            return;
        }

        var query = args.QueryText.Trim();
        var entry = _searchEntries.FirstOrDefault(item => item.Matches(query));
        if (entry is not null)
        {
            ClearSearchEmptyState();
            NavigateToSearchEntry(entry);
            return;
        }

        _settingsSearchHasNoResults = !string.IsNullOrWhiteSpace(query);
        UpdateSearchEmptyState();
    }

    private void ClearSearchEmptyState()
    {
        _settingsSearchHasNoResults = false;
        _settingsSearchIsTruncated = false;
        UpdateSearchEmptyState();
    }

    private void UpdateSearchEmptyState()
    {
        var visible = SettingsSearchBox.Visibility == Microsoft.UI.Xaml.Visibility.Visible;
        SettingsSearchEmptyText.Visibility = _settingsSearchHasNoResults && visible
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

        // The suggestion list is capped at 8 entries; without a cue the rest
        // looked like they did not exist.
        SettingsSearchTruncatedText.Visibility = _settingsSearchIsTruncated && visible
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    private void NavigateToSearchEntry(SettingsSearchEntry entry)
    {
        // Clear the query so the suggestion popup cannot hold focus or swallow
        // shell accelerators after the user jumps to the target.
        SettingsSearchBox.Text = "";
        SettingsSearchBox.ItemsSource = null;
        ClearSearchEmptyState();
        ExpandSearchEntryContainers(entry);
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateResponsiveLayout();
            SelectCategoryBySection(entry.SectionName);
            NavigateToElementByName(entry.TargetName ?? entry.SectionName);
            // The AutoSuggestBox popup is still closing when the category swap
            // happens, and a focus request made while it is open is rejected.
            DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => FocusSearchTargetWhenPopupCloses(entry.TargetName ?? entry.SectionName));
        });
    }

    /// <summary>
    /// Waits for the suggestion popup to close before taking focus.  The wait
    /// must be wall-clock: a DispatcherQueue-only retry loop burns through every
    /// attempt within a few milliseconds, long before the popup actually closes,
    /// so the focus request is rejected and focus is left stranded.
    /// </summary>
    private async void FocusSearchTargetWhenPopupCloses(string elementName)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (!HasOpenPopup())
            {
                break;
            }

            await Task.Delay(50);
            if (!IsLoaded)
            {
                return;
            }
        }

        FocusSearchTarget(elementName);
    }

    private static SettingsSearchEntry[] BuildSearchEntries() =>
    [
        new("外观", "常规", "外观 主题 背景 mica acrylic 深色 浅色 跟随系统 诗词", "AppearanceSection"),
        new("应用主题", "常规", "外观 主题 深色 浅色 跟随系统", "AppearanceSection", TargetName: "ThemeCard"),
        new("窗口背景", "常规", "外观 背景 mica acrylic", "AppearanceSection", TargetName: "BackdropCard"),
        new("顶部诗词", "常规", "诗词 poetry palemoky 顶部 信息栏 来源", "AppearanceSection", TargetName: "PoetryOptionsExpander", ExpanderName: "PoetryOptionsExpander"),
        new("诗词来源", "常规", "诗词 poetry 来源 服务地址 palemoky", "AppearanceSection", TargetName: "PoetryServiceRow", ExpanderName: "PoetryOptionsExpander"),
        new("诗词语言", "常规", "诗词 语言 简体 繁体 language", "AppearanceSection", TargetName: "PoetryLanguageRow", ExpanderName: "PoetryOptionsExpander"),
        new("诗词体裁", "常规", "诗词 体裁 类型 唐诗 宋词 五代词 元曲 诗经 论语 楚辞 四书五经 genre poetry type", "AppearanceSection", TargetName: "PoetryGenreRow", ExpanderName: "PoetryOptionsExpander"),
        new("检测设置", "检测", "检测 参数 阈值 设置 规则", "ThresholdsSection", TargetName: "ThresholdsSection"),
        new("导入检测设置", "检测", "导入 检测设置 文件 json 配置 阈值 规则 替换", "ThresholdsSection", TargetName: "ImportDetectionConfigButton"),
        new("导出检测设置", "检测", "导出 检测设置 文件 json 配置 保存 副本 阈值 规则", "ThresholdsSection", TargetName: "ExportDetectionConfigButton"),
        new("应用检测设置", "检测", "应用 保存 检测设置 立即生效", "ThresholdsSection", TargetName: "ApplyDetectionSettingsButton"),
        new("阈值设置", "检测", "阈值 电压 电流 功率 温度 数据不变化 不平衡", "ThresholdsSection"),
        new("电压阈值", "检测", "阈值 电压 下限 上限 不平衡", "ThresholdsSection", TargetName: "VoltageMinThresholdRow"),
        new("电流阈值", "检测", "阈值 电流 上限 不平衡 激活", "ThresholdsSection", true, "CurrentMaxThresholdRow"),
        new("功率因数阈值", "检测", "阈值 功率 因数 下限", "ThresholdsSection", TargetName: "PowerFactorThresholdRow"),
        new("温度阈值", "检测", "阈值 温度 上限 下限", "ThresholdsSection", true, "TemperatureMaxThresholdRow"),
        new("连续不变化点数", "检测", "阈值 冻结 数据不变化 连续点数 样本点 波动 容差", "ThresholdsSection", true, "FreezeCountThresholdRow"),
        new("温度下限", "检测", "阈值 温度 下限", "ThresholdsSection", true, "TemperatureMinThresholdRow"),
        new("电流激活下限", "检测", "阈值 电流 激活 下限", "ThresholdsSection", true, "CurrentActiveMinThresholdRow"),
        new("数据波动容差", "检测", "阈值 冻结 数据 波动 容差", "ThresholdsSection", true, "FreezeStdThresholdRow"),
        new("检测规则", "检测", "规则 电流过载 电流不平衡 功率因数 详细异常输出", "DetectionRulesSection"),
        new("电流过载检测", "检测", "规则 电流 过载 检测 应用", "DetectionRulesSection", TargetName: "DetectionRulesSection"),
        new("电流不平衡检测", "检测", "规则 电流 不平衡 检测 应用", "DetectionRulesSection", TargetName: "DetectionRulesSection"),
        new("功率因数检测", "检测", "规则 功率 因数 检测 应用", "DetectionRulesSection", TargetName: "DetectionRulesSection"),
        new("详细异常输出", "检测", "规则 详细 异常 输出 报告 应用", "DetectionRulesSection", TargetName: "DetectionRulesSection"),
        new("报告设置", "报告与数据", "报告 excel 生成 关闭 write report 历史", "ReportsSection"),
        new("生成 Excel 报告", "报告与数据", "生成 excel 报告 开关 主页面 write report 关闭", "ReportsSection", TargetName: "WriteReportLocationRow"),
        new("报告历史上限", "报告与数据", "报告 历史 上限 保留 数量", "ReportsSection", TargetName: "ReportHistoryLimitRow"),
        new("运行记录", "报告与数据", "日志 运行记录 保留 清空", "LogsSection"),
        new("运行记录上限", "报告与数据", "日志 运行记录 上限 保留 数量", "LogsSection", TargetName: "RuntimeLogLimitRow"),
        new("数据与清理", "报告与数据", "清空 运行记录 日志 清理", "DataCleanupSection"),
        new("清空运行记录", "报告与数据", "清空 运行 记录 日志", "DataCleanupSection", TargetName: "ClearRuntimeLogCard"),
        new("窗口设置", "常规", "窗口 托盘 自启动 启动应用 通知", "WindowSection"),
        new("关闭窗口时隐藏到托盘", "常规", "窗口 关闭 隐藏 托盘 close tray", "WindowSection", TargetName: "CloseToTrayCard"),
        new("启动时隐藏到托盘", "常规", "启动 隐藏 托盘 minimize startup", "WindowSection", TargetName: "StartMinimizedCard"),
        new("登录后自动启动", "常规", "登录 自动 启动 开机 自启动", "WindowSection", TargetName: "StartupIntegrationCard"),
        new("Windows 启动应用设置", "常规", "Windows 系统 启动 应用 设置 startupapps", "WindowSection"),
        new("桌面通知", "通知", "桌面通知 通知 toast 开关", "NotificationsSection", TargetName: "DesktopNotificationCard"),
        new("桌面通知测试", "通知", "桌面通知 通知 测试 toast Windows 系统设置", "NotificationsSection", TargetName: "DesktopNotificationCard"),
        new("Windows 通知设置", "通知", "Windows 系统 通知 设置 ms-settings", "NotificationsSection", TargetName: "DesktopNotificationCard"),
        new("智能助手", "智能助手", "llm ai 智能助手 模型 api key 测试", "LlmSection", TargetName: "LlmAssistantCard"),
        new("启用智能助手", "智能助手", "llm ai 智能助手 启用 开关", "LlmSection", TargetName: "LlmAssistantCard"),
        new("LLM 服务地址", "智能助手", "llm endpoint 服务地址 模型 api key", "LlmSection", TargetName: "LlmEndpointRow", ExpanderName: "LlmConnectionExpander"),
        new("LLM 模型", "智能助手", "llm 模型 model 名称", "LlmSection", TargetName: "LlmModelRow", ExpanderName: "LlmConnectionExpander"),
        new("访问密钥", "智能助手", "llm api key 凭据 密钥", "LlmSection", TargetName: "LlmApiKeyRow", ExpanderName: "LlmConnectionExpander"),
        new("消息推送", "通知", "ntfy 通知 推送 主题 topic token 优先级 测试", "NotificationsSection", TargetName: "NotificationsSection"),
        new("启用 ntfy 推送", "通知", "ntfy 启用 推送 开关", "NotificationsSection", TargetName: "NtfyEnableCard"),
        new("ntfy 服务地址", "通知", "ntfy 服务地址 topic token", "NotificationsSection", TargetName: "NtfyServerRow", ExpanderName: "NtfySettingsExpander"),
        new("ntfy 主题（Topic）", "通知", "ntfy 主题 topic 频道", "NotificationsSection", TargetName: "NtfyTopicRow", ExpanderName: "NtfySettingsExpander"),
        new("ntfy 优先级", "通知", "ntfy 优先级 priority 紧急 高 默认 低", "NotificationsSection", TargetName: "NtfyPriorityRow", ExpanderName: "NtfySettingsExpander"),
        new("ntfy 访问密钥", "通知", "ntfy token 凭据 推送", "NotificationsSection", TargetName: "NtfyTokenRow", ExpanderName: "NtfySettingsExpander"),
        new("Bark 推送", "通知", "bark 通知 推送 设备 key 分组 测试", "NotificationsSection", TargetName: "NotificationsSection"),
        new("启用 Bark 推送", "通知", "bark 启用 推送 开关", "NotificationsSection", TargetName: "BarkEnableCard"),
        new("Bark 服务地址", "通知", "bark 服务地址 自建 api.day.app", "NotificationsSection", TargetName: "BarkServerRow", ExpanderName: "BarkSettingsExpander"),
        new("Bark 设备密钥", "通知", "bark 设备 key device key 凭据 推送", "NotificationsSection", TargetName: "BarkDeviceKeyRow", ExpanderName: "BarkSettingsExpander"),
        new("Bark 分组", "通知", "bark 分组 group 推送", "NotificationsSection", TargetName: "BarkGroupRow", ExpanderName: "BarkSettingsExpander"),
        new("软件更新", "应用更新", "更新 版本 检查 通道 更新源 release", "UpdatesSection"),
        new("更新检查方式", "应用更新", "更新 自动检查 手动检查", "UpdatesSection", TargetName: "UpdateChannelRow"),
        new("更新状态", "应用更新", "更新 状态 当前 版本", "UpdatesSection", TargetName: "UpdateStatusRow"),
        new("检查更新", "应用更新", "更新 检查 立即 check", "UpdatesSection", TargetName: "CheckForUpdatesButton"),
        new("获取更新", "应用更新", "更新 获取 下载 打开", "UpdatesSection", TargetName: "OpenUpdateFeedButton"),
        new("更新通道地址", "应用更新", "更新源 feed release github", "UpdatesSection", TargetName: "UpdateFeedRow", ExpanderName: "AdvancedUpdateExpander"),
        new("关于", "关于", "版本 软件信息 诊断 电脑配置 构建信息 仓库地址", "AboutSection", TargetName: "AboutSection"),
        new("电脑配置", "关于", "电脑 配置 系统 处理器 内存 设备 诊断", "AboutSection", TargetName: "AboutSection"),
        new("构建信息", "关于", "构建 版本 运行时 架构 提交 commit", "AboutSection", TargetName: "AboutSection"),
        new("仓库地址", "关于", "仓库 github 项目 地址 链接 issues releases", "AboutSection", TargetName: "AboutSection"),
        new("操作系统", "关于", "操作系统 Windows 版本 内部版本 UBR 系统", "AboutSection", TargetName: "AboutOsText"),
        new("处理器", "关于", "处理器 CPU 核心 硬件", "AboutSection", TargetName: "AboutCpuText"),
        new("内存", "关于", "内存 RAM 容量 硬件", "AboutSection", TargetName: "AboutMemoryText"),
        new("安装方式", "关于", "安装 安装版 便携版 包", "AboutSection", TargetName: "AboutInstallModeText"),
        new("诊断", "关于", "诊断 状态 刷新 复制 应用文件 通知 启动 桌面健康", "AboutSection", TargetName: "AboutDiagnosticsExpander"),
        new("维护与安全", "关于", "维护 安全 重置 设置 清除 密钥 凭据", "AboutSection", TargetName: "AboutMaintenanceSection"),
        new("重置设置", "关于", "重置 恢复 默认 设置", "AboutSection", TargetName: "ResetSettingsCard"),
        new("清除已保存的密钥", "关于", "清除 密钥 凭据 llm ntfy bark", "AboutSection", TargetName: "ClearSavedSecretsCard"),
    ];

    private sealed record SettingsSearchEntry(
        string Title,
        string SectionTitle,
        string Keywords,
        string SectionName,
        bool ExpandMoreThresholds = false,
        string? TargetName = null,
        string? ExpanderName = null)
    {
        public bool Matches(string query) =>
            !string.IsNullOrWhiteSpace(query)
            && (Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || Keywords.Contains(query, StringComparison.OrdinalIgnoreCase));

        public override string ToString() => Title;
    }
}
