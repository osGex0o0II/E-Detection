using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
{
    private static readonly HashSet<string> PersistedPushChannelProperties =
    [
        nameof(PushChannelItemViewModel.Name),
        nameof(PushChannelItemViewModel.Enabled),
        nameof(PushChannelItemViewModel.ServerUrl),
        nameof(PushChannelItemViewModel.Topic),
        nameof(PushChannelItemViewModel.PriorityIndex),
        nameof(PushChannelItemViewModel.Group),
    ];

    private bool _normalizingPushChannelName;

    public ObservableCollection<PushChannelItemViewModel> PushChannels { get; } = [];

    [ObservableProperty]
    public partial int PushPolicyIndex { get; set; }

    public string PushPolicy => PushChannelPolicy.FromPolicyIndex(PushPolicyIndex);

    public Visibility PushChannelsEmptyVisibility => PushChannels.Count == 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    public Visibility PushChannelsListVisibility => PushChannels.Count == 0
        ? Visibility.Collapsed
        : Visibility.Visible;

    public bool CanAddPushChannel => PushChannels.Count < PushChannelPolicy.MaxChannels;

    public string AddPushChannelToolTip => CanAddPushChannel
        ? "添加推送渠道"
        : $"已达 {PushChannelPolicy.MaxChannels} 个上限";

    public Visibility PushChannelLimitVisibility => CanAddPushChannel
        ? Visibility.Collapsed
        : Visibility.Visible;

    public string PushChannelLimitText => $"已达 {PushChannelPolicy.MaxChannels} 个上限";

    public bool HasEnabledPushChannel => PushChannels.Any(
        static channel => channel.Enabled && channel.IsSupportedProvider);

    public bool HasPushChannelSecrets => PushChannels.Any(static channel => channel.HasSecret);

    private void InitializePushChannels(AppSettings saved)
    {
        PushPolicyIndex = PushChannelPolicy.ToPolicyIndex(saved.PushPolicy);
        foreach (var channel in saved.PushChannels ?? [])
        {
            var item = new PushChannelItemViewModel(
                channel,
                _credentials.HasPushChannelSecret(channel.Id, PushCredentialSlot.Primary));
            item.PropertyChanged += PushChannelItem_PropertyChanged;
            PushChannels.Add(item);
        }

        NotifyPushChannelsCollectionChanged();
    }

    public PushChannelItemViewModel? AddPushChannel(string provider)
    {
        if (PushChannels.Count >= PushChannelPolicy.MaxChannels)
        {
            ShowSettingsFeedback(
                $"最多可添加 {PushChannelPolicy.MaxChannels} 个推送渠道。",
                InfoBarSeverity.Warning);
            return null;
        }

        var normalizedProvider = PushChannelProviders.Normalize(provider);
        if (!PushChannelProviders.IsSupported(normalizedProvider))
        {
            ShowSettingsFeedback("请选择 ntfy 或 Bark 推送渠道。", InfoBarSeverity.Warning);
            return null;
        }

        var fallbackName = PushChannelPolicy.GetDefaultName(normalizedProvider);
        var settings = new PushChannelSettings
        {
            Id = Guid.NewGuid().ToString("N"),
            Provider = normalizedProvider,
            Name = PushChannelPolicy.GetUniqueName(
                fallbackName,
                PushChannels.Select(channel => channel.Name),
                fallbackName),
            Enabled = true,
            ServerUrl = PushChannelPolicy.GetDefaultServerUrl(normalizedProvider),
            Topic = "",
            PriorityIndex = 2,
            Group = normalizedProvider == PushChannelProviders.Bark ? "E-Detection" : "",
            CredentialSlot = (int)PushCredentialSlot.Primary,
        };
        var item = new PushChannelItemViewModel(settings, hasSecret: false)
        {
            IsExpanded = true,
        };
        item.PropertyChanged += PushChannelItem_PropertyChanged;
        PushChannels.Add(item);
        NotifyPushChannelsCollectionChanged();
        SavePreferenceSettings();
        ShowSettingsFeedback($"已添加推送渠道“{item.DisplayName}”。", InfoBarSeverity.Success);
        AddLog("消息推送", $"已添加 {item.ProviderDisplayName} 推送渠道。");
        return item;
    }

    public void RemovePushChannel(PushChannelItemViewModel item)
    {
        if (!PushChannels.Contains(item))
        {
            return;
        }

        var credentialCleared = PushChannelCredentialMaintenance.DeleteChannel(
            _credentials,
            item.ToSettings());
        var secretStillPresent = _credentials.HasPushChannelSecret(
            item.Id,
            PushCredentialSlot.Primary);
        item.PropertyChanged -= PushChannelItem_PropertyChanged;
        PushChannels.Remove(item);
        NotifyPushChannelsCollectionChanged();
        SavePreferenceSettings();
        RefreshSecureCredentialStatus();
        if (credentialCleared && !secretStillPresent)
        {
            ShowSettingsFeedback($"已删除推送渠道“{item.DisplayName}”。", InfoBarSeverity.Success);
            AddLog("消息推送", $"已删除推送渠道 {item.DisplayName}，相关密钥已清除。");
            return;
        }

        const string message = "推送渠道已删除，但其密钥未能从本应用存储中清除；请稍后重试，或在“关于 > 维护与安全”中清除已保存的密钥。";
        ShowSettingsFeedback(message, InfoBarSeverity.Warning);
        AddLog("消息推送", $"已删除推送渠道 {item.DisplayName}，但相关密钥清除失败。");
    }

    public void MovePushChannel(PushChannelItemViewModel item, int offset)
    {
        var index = PushChannels.IndexOf(item);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= PushChannels.Count)
        {
            return;
        }

        PushChannels.Move(index, target);
        SavePreferenceSettings();
    }

    public void SavePushChannelSecret(PushChannelItemViewModel item)
    {
        if (!PushChannels.Contains(item))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(item.PendingSecret))
        {
            ShowSettingsFeedback("请输入要保存的密钥。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            _credentials.SavePushChannelSecret(
                item.Id,
                PushCredentialSlot.Primary,
                item.PendingSecret);
            item.PendingSecret = "";
            item.RefreshSecret(hasSecret: true);
            RefreshSecureCredentialStatus();
            ShowSettingsFeedback(
                $"{item.SecretActionText}已保存在本应用。",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"保存密钥失败: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    public void ClearPushChannelSecret(PushChannelItemViewModel item)
    {
        if (!PushChannels.Contains(item))
        {
            return;
        }

        try
        {
            _credentials.ClearPushChannelSecret(item.Id, PushCredentialSlot.Primary);
            item.RefreshSecret(hasSecret: false);
            RefreshSecureCredentialStatus();
            if (_credentials.HasPushChannelSecret(item.Id, PushCredentialSlot.Primary))
            {
                ShowSettingsFeedback("未能清除密钥，请稍后重试。", InfoBarSeverity.Warning);
                return;
            }

            ShowSettingsFeedback($"{item.SecretActionText}已清除。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"清除密钥失败: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    public async Task SendTestPushChannelAsync(PushChannelItemViewModel item)
    {
        if (!PushChannels.Contains(item))
        {
            return;
        }

        if (!item.Enabled)
        {
            item.TestStatus.Fail($"{item.ProviderDisplayName} 推送渠道未启用");
            return;
        }

        if (!item.IsSupportedProvider)
        {
            item.TestStatus.Fail("不支持的推送渠道类型");
            return;
        }

        item.TestStatus.Run($"正在发送 {item.ProviderDisplayName} 测试推送…");
        var request = new DesktopNotificationRequest(
            DesktopNotificationKind.Success,
            "E-Detection 测试推送",
            $"这是一条测试消息 · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");
        try
        {
            var result = await _pushDispatcher.SendToChannelAsync(
                request,
                item.ToSettings());
            if (result.Outcome == PushChannelOutcome.Sent)
            {
                item.TestStatus.Succeed($"{item.ProviderDisplayName} 测试推送已发送");
                AddLog("消息推送", $"已发送 {item.DisplayName} 测试推送。");
                return;
            }

            var detail = string.IsNullOrWhiteSpace(result.Error)
                ? "推送渠道配置不完整"
                : result.Error;
            item.TestStatus.Fail($"{item.ProviderDisplayName} 测试推送失败: {detail}");
            AddLog("推送提醒", $"{item.DisplayName} 测试推送失败: {detail}");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException)
        {
            var detail = DiagnosticsRedactor.Redact(ex.Message);
            item.TestStatus.Fail($"{item.ProviderDisplayName} 测试推送失败: {detail}");
            AddLog("推送提醒", $"{item.DisplayName} 测试推送失败: {detail}");
        }
    }

    private void PushChannelItem_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not PushChannelItemViewModel item
            || string.IsNullOrEmpty(e.PropertyName))
        {
            return;
        }

        if (string.Equals(e.PropertyName, nameof(PushChannelItemViewModel.Name), StringComparison.Ordinal)
            && !_normalizingPushChannelName)
        {
            // Typing two channels with the same display name must not leave
            // an ambiguous list.  Correct the edit in place without reentering
            // this handler; the generated property setter is the only writer.
            var unique = PushChannelPolicy.GetUniqueName(
                item.Name,
                PushChannels
                    .Where(other => !ReferenceEquals(other, item))
                    .Select(other => other.Name),
                PushChannelPolicy.GetDefaultName(item.Provider));
            if (!string.Equals(item.Name, unique, StringComparison.Ordinal))
            {
                _normalizingPushChannelName = true;
                try
                {
                    item.Name = unique;
                }
                finally
                {
                    _normalizingPushChannelName = false;
                }

                // The corrected value is easy to miss while focus is still in
                // the text box, so confirm the automatic change once per edit.
                ShowSettingsFeedback(
                    $"渠道名称不能重复，已自动改为“{unique}”。",
                    InfoBarSeverity.Informational);
                AddLog("消息推送", $"推送渠道重名，已自动改为 {unique}。");
            }
        }

        if (!PersistedPushChannelProperties.Contains(e.PropertyName))
        {
            return;
        }

        RefreshPushChannelIndicators();
        SavePreferenceSettings();
    }

    private void NotifyPushChannelsCollectionChanged()
    {
        OnPropertyChanged(nameof(PushChannelsEmptyVisibility));
        OnPropertyChanged(nameof(PushChannelsListVisibility));
        OnPropertyChanged(nameof(CanAddPushChannel));
        OnPropertyChanged(nameof(AddPushChannelToolTip));
        OnPropertyChanged(nameof(PushChannelLimitVisibility));
        OnPropertyChanged(nameof(PushChannelLimitText));
        OnPropertyChanged(nameof(HasEnabledPushChannel));
        OnPropertyChanged(nameof(HasPushChannelSecrets));
        RefreshPushChannelIndicators();
    }

    private void RefreshPushChannelIndicators()
    {
        foreach (var item in PushChannels)
        {
            var duplicate = item.IsSupportedProvider
                ? PushChannels.FirstOrDefault(other =>
                    !ReferenceEquals(other, item)
                    && other.IsSupportedProvider
                    && PushChannels.IndexOf(other) < PushChannels.IndexOf(item)
                    && IsDuplicateChannel(item, other))
                : null;
            item.SetDuplicateHint(
                duplicate is null
                    ? null
                    : $"与“{duplicate.DisplayName}”使用相同配置；两个渠道仍会分别发送。");
        }

        OnPropertyChanged(nameof(HasEnabledPushChannel));
        OnPropertyChanged(nameof(CanAddPushChannel));
        OnPropertyChanged(nameof(HasPushChannelSecrets));
    }

    private static bool IsDuplicateChannel(
        PushChannelItemViewModel left,
        PushChannelItemViewModel right) =>
        string.Equals(left.Provider, right.Provider, StringComparison.OrdinalIgnoreCase)
        && string.Equals(
            NormalizeUrl(left.ServerUrl),
            NormalizeUrl(right.ServerUrl),
            StringComparison.OrdinalIgnoreCase)
        && string.Equals(left.Topic.Trim(), right.Topic.Trim(), StringComparison.Ordinal)
        && string.Equals(left.Group.Trim(), right.Group.Trim(), StringComparison.Ordinal);

    private static string NormalizeUrl(string? value) =>
        (value ?? "").Trim().TrimEnd('/');

    public List<PushChannelSettings> GetPushChannelSettingsSnapshot() =>
        PushChannels.Select(static channel => channel.ToSettings()).ToList();

    private void RefreshPushChannelSecretStatuses()
    {
        foreach (var item in PushChannels)
        {
            item.RefreshSecret(
                _credentials.HasPushChannelSecret(item.Id, PushCredentialSlot.Primary));
        }

        OnPropertyChanged(nameof(HasPushChannelSecrets));
    }

    private void ResetPushChannelsForDefaults()
    {
        ClearAllPushChannelSecrets();
        foreach (var item in PushChannels)
        {
            item.PropertyChanged -= PushChannelItem_PropertyChanged;
        }

        PushChannels.Clear();
        PushPolicyIndex = 0;
        NotifyPushChannelsCollectionChanged();
    }

    private void ClearAllPushChannelSecrets()
    {
        PushChannelCredentialMaintenance.ClearAll(_credentials);
        foreach (var item in PushChannels)
        {
            item.PendingSecret = "";
            item.RefreshSecret(hasSecret: false);
        }

        OnPropertyChanged(nameof(HasPushChannelSecrets));
    }

    partial void OnPushPolicyIndexChanged(int value)
    {
        var clamped = Math.Clamp(value, 0, 2);
        if (clamped != value)
        {
            PushPolicyIndex = clamped;
            return;
        }

        OnPropertyChanged(nameof(PushPolicy));
        SavePreferenceSettings();
    }
}
