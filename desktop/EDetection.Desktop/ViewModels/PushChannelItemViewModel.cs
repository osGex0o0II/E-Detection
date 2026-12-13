using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using Microsoft.UI.Xaml;

namespace EDetection.Desktop.ViewModels;

/// <summary>
/// Editable projection of one persisted <see cref="PushChannelSettings"/>.
/// Secret values never live here: only the pending text box contents and a
/// boolean describing whether the vault has an entry.
/// </summary>
public partial class PushChannelItemViewModel : ObservableObject
{
    private string _duplicateHintText = "";

    public PushChannelItemViewModel(PushChannelSettings settings, bool hasSecret)
    {
        Id = settings.Id;
        Provider = settings.Provider;
        Name = settings.Name;
        Enabled = settings.Enabled;
        ServerUrl = settings.ServerUrl;
        Topic = settings.Topic;
        PriorityIndex = Math.Clamp(settings.PriorityIndex, 0, 4);
        Group = settings.Group;
        HasSecret = hasSecret;
        SecretStatusText = hasSecret ? "已保存在本应用" : "尚未保存";
        IsExpanded = false;
        IsAdvancedExpanded = false;
    }

    public string Id { get; }

    public string Provider { get; }

    public InlineOperationStatus TestStatus { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(RowAutomationName))]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfigStatusText))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    public partial bool Enabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfigStatusText))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    [NotifyPropertyChangedFor(nameof(ServerUrlPlaceholder))]
    public partial string ServerUrl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfigStatusText))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    public partial string Topic { get; set; }

    [ObservableProperty]
    public partial int PriorityIndex { get; set; }

    [ObservableProperty]
    public partial string Group { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    // Per-editor disclosure state.  Deliberately not persisted: a restart
    // returns every channel editor to its compact first layer.
    [ObservableProperty]
    public partial bool IsAdvancedExpanded { get; set; }

    [ObservableProperty]
    public partial string PendingSecret { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConfigStatusText))]
    [NotifyPropertyChangedFor(nameof(SummaryText))]
    public partial bool HasSecret { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SecretStatusText))]
    public partial string SecretStatusText { get; set; } = "";

    public bool IsSupportedProvider => PushChannelProviders.IsSupported(Provider);

    public bool IsNtfyProvider =>
        string.Equals(Provider, PushChannelProviders.Ntfy, StringComparison.OrdinalIgnoreCase);

    public bool IsBarkProvider =>
        string.Equals(Provider, PushChannelProviders.Bark, StringComparison.OrdinalIgnoreCase);

    public string ProviderDisplayName => Provider switch
    {
        _ when IsNtfyProvider => "ntfy",
        _ when IsBarkProvider => "Bark",
        _ => string.IsNullOrWhiteSpace(Provider) ? "未知" : Provider,
    };

    // Each provider has a different secondary option, so the disclosure is
    // labelled and described per provider instead of using one generic
    // "advanced" bucket that shows unrelated fields.
    public string NtfyAdvancedHeader => "高级设置（ntfy 优先级）";

    public string BarkAdvancedHeader => "高级设置（Bark 分组）";

    public string NtfyAdvancedDescription =>
        "优先级只影响 ntfy 通知在客户端中的提醒级别，不影响发送成功或失败。";

    public string BarkAdvancedDescription =>
        $"分组用于在 Bark 客户端中归类通知；留空时由服务端使用默认分组，最多 {PushChannelPolicy.MaxGroupLength} 个字符。";

    public string DisplayName =>
        string.IsNullOrWhiteSpace(Name) ? "未命名渠道" : Name.Trim();

    public string SummaryText => $"{ProviderDisplayName} · {ConfigStatusText}";

    public string ConfigStatusText
    {
        get
        {
            if (!IsSupportedProvider)
            {
                return "不支持的类型，已停用";
            }

            if (!Enabled)
            {
                return "已停用";
            }

            if (IsNtfyProvider)
            {
                if (string.IsNullOrWhiteSpace(ServerUrl))
                {
                    return "待完善：服务地址";
                }

                if (string.IsNullOrWhiteSpace(Topic))
                {
                    return "待完善：主题";
                }

                return PushChannelPolicy.IsValidNtfyTopic(Topic)
                    ? "配置完整"
                    : "主题格式无效";
            }

            if (string.IsNullOrWhiteSpace(ServerUrl))
            {
                return "待完善：服务地址";
            }

            return HasSecret ? "配置完整" : "待完善：设备密钥";
        }
    }

    public string ServerUrlPlaceholder => IsBarkProvider
        ? "https://api.day.app"
        : "https://ntfy.sh";

    public string SecretLabel => IsBarkProvider ? "设备密钥" : "访问密钥（可选）";

    public string SecretActionText => IsBarkProvider ? "设备密钥" : "访问密钥";

    public string ExpandAutomationName => IsExpanded ? "收起编辑" : "展开编辑";

    public string RowAutomationId => $"PushChannelRow_{Id}";

    public string RowAutomationName => $"推送渠道 {DisplayName}";

    public string TestStatusAutomationId => $"PushChannelTestStatus_{Id}";

    public string ToggleAutomationId => $"PushChannelToggle_{Id}";

    public string ExpandAutomationId => $"PushChannelExpand_{Id}";

    public string MoveUpAutomationId => $"PushChannelMoveUp_{Id}";

    public string MoveDownAutomationId => $"PushChannelMoveDown_{Id}";

    public string DeleteAutomationId => $"PushChannelDelete_{Id}";

    public string EnableAutomationName => $"启用 {DisplayName}";

    public string MoveUpAutomationName => $"上移 {DisplayName}";

    public string MoveDownAutomationName => $"下移 {DisplayName}";

    public string DeleteAutomationName => $"删除 {DisplayName}";

    public string TestButtonAutomationName => $"发送 {DisplayName} 测试推送";

    public string TestButtonAutomationId => $"PushChannelTest_{Id}";

    public string SaveSecretAutomationName => $"保存 {DisplayName} {SecretActionText}";

    public string SaveSecretAutomationId => $"PushChannelSaveSecret_{Id}";

    public string ClearSecretAutomationName => $"清除 {DisplayName} {SecretActionText}";

    public string ClearSecretAutomationId => $"PushChannelClearSecret_{Id}";

    public string DuplicateHintText => _duplicateHintText;

    public Visibility ExpandedVisibility => IsExpanded ? Visibility.Visible : Visibility.Collapsed;

    public Visibility NtfyVisibility => IsNtfyProvider ? Visibility.Visible : Visibility.Collapsed;

    public Visibility BarkVisibility => IsBarkProvider ? Visibility.Visible : Visibility.Collapsed;

    public Visibility DuplicateHintVisibility => string.IsNullOrEmpty(_duplicateHintText)
        ? Visibility.Collapsed
        : Visibility.Visible;

    /// <summary>
    /// Advanced fields are normally constrained by the editors, but a
    /// hand-edited settings file can still produce an out-of-range priority or
    /// oversized group.  The section uses this to open and focus 高级设置
    /// before a test fails with an unrelated network-looking error.
    /// </summary>
    public bool TryGetAdvancedValidationError(out string fieldName, out string message)
    {
        if (IsNtfyProvider && PriorityIndex is < 0 or > 4)
        {
            fieldName = "ntfy 优先级";
            message = "ntfy 优先级无效";
            return true;
        }

        if (IsBarkProvider && (Group ?? "").Length > PushChannelPolicy.MaxGroupLength)
        {
            fieldName = "Bark 分组";
            message = $"Bark 分组不能超过 {PushChannelPolicy.MaxGroupLength} 个字符";
            return true;
        }

        fieldName = "";
        message = "";
        return false;
    }

    public void RefreshSecret(bool hasSecret)
    {
        HasSecret = hasSecret;
        SecretStatusText = hasSecret ? "已保存在本应用" : "尚未保存";
        OnPropertyChanged(nameof(ConfigStatusText));
        OnPropertyChanged(nameof(SummaryText));
    }

    public void SetDuplicateHint(string? hint)
    {
        var normalized = hint ?? "";
        if (string.Equals(_duplicateHintText, normalized, StringComparison.Ordinal))
        {
            return;
        }

        _duplicateHintText = normalized;
        OnPropertyChanged(nameof(DuplicateHintText));
        OnPropertyChanged(nameof(DuplicateHintVisibility));
    }

    public PushChannelSettings ToSettings() => new()
    {
        Id = Id,
        Provider = Provider,
        Name = Name,
        Enabled = Enabled,
        ServerUrl = ServerUrl,
        Topic = Topic,
        PriorityIndex = PriorityIndex,
        Group = Group,
        CredentialSlot = (int)PushCredentialSlot.Primary,
    };

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ExpandedVisibility));
        OnPropertyChanged(nameof(ExpandAutomationName));
    }

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(EnableAutomationName));
        OnPropertyChanged(nameof(MoveUpAutomationName));
        OnPropertyChanged(nameof(MoveDownAutomationName));
        OnPropertyChanged(nameof(DeleteAutomationName));
        OnPropertyChanged(nameof(TestButtonAutomationName));
        OnPropertyChanged(nameof(SaveSecretAutomationName));
        OnPropertyChanged(nameof(ClearSecretAutomationName));
    }

    partial void OnHasSecretChanged(bool value)
    {
        OnPropertyChanged(nameof(SummaryText));
    }
}
