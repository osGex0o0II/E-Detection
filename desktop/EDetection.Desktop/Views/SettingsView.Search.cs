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
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateResponsiveLayout();
            SelectCategoryBySection(entry.SectionName);
            // The About diagnostics expander lives in a nested UserControl and
            // only enters the visual tree once its category is hosted, so the
            // expansion has to run after the category swap.
            ExpandSearchEntryContainers(entry);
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
        new("外观", "常规", "外观 主题 背景 mica mica alt acrylic 深色 浅色 跟随系统 诗词", "AppearanceSection"),
        new("应用主题", "常规", "外观 主题 深色 浅色 跟随系统", "AppearanceSection", TargetName: "ThemeCard"),
        new("窗口背景", "常规", "外观 背景 mica mica alt acrylic 材质 云母 亚克力", "AppearanceSection", TargetName: "BackdropCard"),
        new("顶部诗词", "常规", "诗词 poetry palemoky 顶部 信息栏 来源", "AppearanceSection", TargetName: "PoetryOptionsExpander", ExpanderName: "PoetryOptionsExpander"),
        new("诗词来源", "常规", "诗词 poetry 来源 服务地址 palemoky", "AppearanceSection", TargetName: "PoetryServiceRow", ExpanderName: "PoetryOptionsExpander"),
        new("诗词语言", "常规", "诗词 语言 简体 繁体 language", "AppearanceSection", TargetName: "PoetryLanguageRow", ExpanderName: "PoetryOptionsExpander"),
        new("诗词体裁", "常规", "诗词 体裁 类型 唐诗 宋词 五代词 元曲 诗经 论语 楚辞 四书五经 genre poetry type", "AppearanceSection", TargetName: "PoetryGenreRow", ExpanderName: "PoetryOptionsExpander"),
        new("检测设置", "检测", "检测 参数 阈值 设置 规则", "ThresholdsSection", TargetName: "ThresholdsSection"),
        new("导入检测设置", "检测", "导入 检测设置 文件 json 配置 阈值 规则 替换", "ThresholdsSection", TargetName: "ImportDetectionConfigButton"),
        new("导出检测设置", "检测", "导出 检测设置 文件 json 配置 保存 副本 阈值 规则", "ThresholdsSection", TargetName: "ExportDetectionConfigButton"),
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
        new("自动检查更新", "常规", "更新 自动 检查 频率 间隔 上次 版本 新版本", "WindowSection", TargetName: "AutomaticUpdateCheckCard"),
        new("检查频率", "常规", "更新 自动 检查 频率 间隔 每天 每3天 每7天", "WindowSection", TargetName: "UpdateCheckIntervalCard"),
        new("桌面通知", "通知", "桌面通知 通知 toast 开关", "NotificationsSection", TargetName: "DesktopNotificationCard"),
        new("桌面通知测试", "通知", "桌面通知 通知 测试 toast Windows 系统设置", "NotificationsSection", TargetName: "DesktopNotificationCard"),
        new("Windows 通知设置", "通知", "Windows 系统 通知 设置 ms-settings", "NotificationsSection", TargetName: "DesktopNotificationCard"),
        new("智能助手", "智能助手", "llm ai 智能助手 模型 api key 测试", "LlmSection", TargetName: "LlmAssistantCard"),
        new("启用智能助手", "智能助手", "llm ai 智能助手 启用 开关", "LlmSection", TargetName: "LlmAssistantCard"),
        new("服务预设", "智能助手", "预设 openai deepseek ollama 智谱 glm 自定义 服务", "LlmSection", TargetName: "LlmPresetRow", ExpanderName: "LlmConnectionExpander"),
        new("智能助手服务地址", "智能助手", "llm endpoint 服务地址 地址 基础路径 https", "LlmSection", TargetName: "LlmEndpointRow", ExpanderName: "LlmConnectionExpander"),
        new("智能助手模型", "智能助手", "llm 模型 model 名称", "LlmSection", TargetName: "LlmModelRow", ExpanderName: "LlmConnectionExpander"),
        new("访问密钥", "智能助手", "llm api key 凭据 密钥 本应用 存储", "LlmSection", TargetName: "LlmApiKeyRow", ExpanderName: "LlmConnectionExpander"),
        new("数据去向", "智能助手", "发送 服务 host 本机 ollama 数据 去向", "LlmSection", TargetName: "LlmDestinationHint", ExpanderName: "LlmConnectionExpander"),
        new("消息推送", "通知", "推送 通知 ntfy bark 渠道 主题 topic token 优先级 分组 测试 策略", "NotificationsSection", TargetName: "PushChannelsSection"),
        new("推送渠道", "通知", "推送 渠道 添加 删除 排序 ntfy bark", "NotificationsSection", TargetName: "PushChannelList"),
        new("推送渠道名称", "通知", "推送 渠道 名称 重命名 唯一 同名", "NotificationsSection", TargetName: "PushChannelList", ExpandAllForSearch: true),
        new("高级设置", "通知", "推送 渠道 高级 设置 优先级 分组 按渠道", "NotificationsSection", TargetName: "PushChannelList", ExpandAllForSearch: true),
        new("ntfy 高级设置", "通知", "ntfy 高级 设置 优先级 priority", "NotificationsSection", TargetName: "PushChannelList", ExpandAllForSearch: true),
        new("Bark 高级设置", "通知", "bark 高级 设置 分组 group", "NotificationsSection", TargetName: "PushChannelList", ExpandAllForSearch: true),
        new("添加推送渠道", "通知", "添加 新建 推送 渠道 ntfy bark", "NotificationsSection", TargetName: "AddPushChannelToolbarButton"),
        new("推送策略", "通知", "推送 策略 全部 首个成功 首个失败 顺序 停止", "NotificationsSection", TargetName: "PushPolicyRow"),
        new("ntfy 推送", "通知", "ntfy 推送 渠道 服务地址 主题 topic 优先级 密钥", "NotificationsSection", TargetName: "PushChannelList"),
        new("ntfy 优先级", "通知", "ntfy 优先级 推送 渠道 低 默认 高 紧急", "NotificationsSection", TargetName: "PushChannelList", ExpandAllForSearch: true),
        new("Bark 推送", "通知", "bark 推送 渠道 服务地址 分组 group 设备密钥", "NotificationsSection", TargetName: "PushChannelList"),
        new("Bark 分组", "通知", "bark 分组 group 推送 渠道", "NotificationsSection", TargetName: "PushChannelList", ExpandAllForSearch: true),
        new("关于", "关于", "版本 软件信息 诊断 电脑配置 构建信息 项目地址", "AboutSection", TargetName: "AboutSection"),
        new("电脑配置", "关于", "电脑 配置 系统 处理器 内存 设备 诊断", "AboutSection", TargetName: "AboutSection"),
        new("构建信息", "关于", "构建 版本 运行时 架构 提交 commit", "AboutSection", TargetName: "AboutTechnicalInfoSection"),
        new("技术信息", "关于", "技术 构建 版本 运行时 架构 提交 commit", "AboutSection", TargetName: "AboutCheckForUpdatesButton"),
        new("项目地址", "关于", "项目 地址 仓库 github 链接 repository", "AboutSection", TargetName: "AboutRepositoryLink"),
        new("检查更新", "关于", "更新 检查 立即 check release 版本", "AboutSection", TargetName: "AboutCheckForUpdatesButton"),
        new("连接检测", "关于", "连接 检测 网络 github 诗词 服务 连通性", "AboutSection", TargetName: "AboutConnectivityCheckButton"),
        new("操作系统", "关于", "操作系统 Windows 版本 内部版本 UBR 系统", "AboutSection", TargetName: "AboutOsText"),
        new("处理器", "关于", "处理器 CPU 核心 硬件", "AboutSection", TargetName: "AboutCpuText"),
        new("内存", "关于", "内存 RAM 容量 硬件", "AboutSection", TargetName: "AboutMemoryText"),
        new("安装方式", "关于", "安装 安装版 便携版 包", "AboutSection", TargetName: "AboutInstallModeText"),
        new("诊断", "关于", "诊断 状态 刷新 复制 应用文件 通知 启动 桌面健康", "AboutSection", TargetName: "AboutDiagnosticsCard"),
        new("应用状态", "关于", "状态 诊断 健康 通知 启动 应用文件 安装", "AboutSection", TargetName: "AboutHealthSummary"),
        new("维护与安全", "关于", "维护 安全 重置 设置 清除 密钥 凭据", "AboutSection", TargetName: "AboutMaintenanceSection"),
        new("重置设置", "关于", "重置 恢复 默认 设置", "AboutSection", TargetName: "ResetSettingsCard"),
        new("清除已保存的密钥", "关于", "清除 密钥 凭据 llm 推送渠道 push channel", "AboutSection", TargetName: "ClearSavedSecretsCard"),
    ];

    private sealed record SettingsSearchEntry(
        string Title,
        string SectionTitle,
        string Keywords,
        string SectionName,
        bool ExpandMoreThresholds = false,
        string? TargetName = null,
        string? ExpanderName = null,
        bool ExpandAllForSearch = false)
    {
        public bool Matches(string query) =>
            !string.IsNullOrWhiteSpace(query)
            && (Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || Keywords.Contains(query, StringComparison.OrdinalIgnoreCase));

        public override string ToString() => Title;
    }
}
