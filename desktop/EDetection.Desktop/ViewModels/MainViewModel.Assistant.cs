using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;

namespace EDetection.Desktop.ViewModels;

/// <summary>
/// Assistant preset selection and per-service credential presentation.  The
/// selected preset is derived from the endpoint/model pair instead of being
/// persisted, so settings.json keeps its existing shape.
/// </summary>
public partial class MainViewModel
{
    private bool _syncingLlmPreset;
    private string? _lastLlmPresetId;

    public IReadOnlyList<LlmProviderPreset> LlmPresetOptions => LlmPresetCatalog.Presets;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedLlmPreset))]
    [NotifyPropertyChangedFor(nameof(IsCustomLlmPresetSelected))]
    [NotifyPropertyChangedFor(nameof(IsCurrentLlmPresetKeyless))]
    [NotifyPropertyChangedFor(nameof(IsLlmApiKeyInputEnabled))]
    [NotifyPropertyChangedFor(nameof(LlmApiKeyHintVisibility))]
    [NotifyPropertyChangedFor(nameof(LlmApiKeyStatusVisibility))]
    [NotifyPropertyChangedFor(nameof(LlmRestorePresetVisibility))]
    [NotifyPropertyChangedFor(nameof(LlmRestorePresetName))]
    public partial int SelectedLlmPresetIndex { get; set; } = LlmPresetCatalog.CustomPresetIndex;

    public LlmProviderPreset? SelectedLlmPreset =>
        SelectedLlmPresetIndex >= 0 && SelectedLlmPresetIndex < LlmPresetOptions.Count
            ? LlmPresetOptions[SelectedLlmPresetIndex]
            : null;

    public bool IsCustomLlmPresetSelected =>
        SelectedLlmPreset is null || LlmPresetCatalog.IsCustom(SelectedLlmPreset);

    /// <summary>
    /// Only the built-in local preset disables the key field.  A custom
    /// service may legitimately leave the key empty too, but the user can still
    /// paste one for services that need it.
    /// </summary>
    public bool IsCurrentLlmPresetKeyless =>
        SelectedLlmPreset is { RequiresApiKey: false } preset
        && !LlmPresetCatalog.IsCustom(preset);

    public bool IsLlmApiKeyInputEnabled => !IsCurrentLlmPresetKeyless;

    public Visibility LlmApiKeyHintVisibility =>
        IsCurrentLlmPresetKeyless ? Visibility.Visible : Visibility.Collapsed;

    // A keyless preset already explains that no credential is needed, so the
    // separate "尚未保存" state line would contradict it.  Keep only the hint.
    public Visibility LlmApiKeyStatusVisibility =>
        IsCurrentLlmPresetKeyless ? Visibility.Collapsed : Visibility.Visible;

    public string CurrentLlmCredentialSlot => LlmPresetCatalog.ResolveSlot(LlmEndpoint);

    public string LlmDestinationHintText
    {
        get
        {
            if (string.IsNullOrWhiteSpace(LlmEndpoint))
            {
                return "选择服务预设或填写服务地址后，异常明细只会发送到该服务。";
            }

            if (!Uri.TryCreate(LlmEndpoint.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                return "服务地址格式尚未填写完整。";
            }

            var host = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
            return EndpointSecurity.IsLocal(uri)
                ? $"异常明细仅发送到本机服务 {host}，不会离开此设备。"
                : $"异常明细将发送到 {host}。";
        }
    }

    public Visibility LlmDestinationHintVisibility =>
        string.IsNullOrWhiteSpace(LlmDestinationHintText)
            ? Visibility.Collapsed
            : Visibility.Visible;

    public bool CanRestoreLlmPresetDefaults
    {
        get
        {
            var preset = GetRestorableLlmPreset();
            return preset is not null
                   && (!string.Equals(
                           LlmPresetCatalog.Normalize(LlmEndpoint),
                           LlmPresetCatalog.Normalize(preset.Endpoint),
                           StringComparison.OrdinalIgnoreCase)
                       || !string.Equals(
                           LlmPresetCatalog.NormalizeModel(LlmModel),
                           LlmPresetCatalog.NormalizeModel(preset.Model),
                           StringComparison.OrdinalIgnoreCase));
        }
    }

    public Visibility LlmRestorePresetVisibility =>
        CanRestoreLlmPresetDefaults ? Visibility.Visible : Visibility.Collapsed;

    public string LlmRestorePresetName => GetRestorableLlmPreset()?.DisplayName ?? "";

    /// <summary>
    /// Selecting a built-in preset replaces only the address and model.  The
    /// enable switch and every saved credential remain untouched.
    /// </summary>
    public void SelectLlmPreset(int index)
    {
        if (index < 0 || index >= LlmPresetOptions.Count)
        {
            return;
        }

        var preset = LlmPresetOptions[index];
        if (LlmPresetCatalog.IsCustom(preset))
        {
            SelectedLlmPresetIndex = index;
            return;
        }

        _syncingLlmPreset = true;
        try
        {
            PendingLlmApiKey = "";
            LlmEndpoint = preset.Endpoint;
            LlmModel = preset.Model;
            SelectedLlmPresetIndex = index;
            _lastLlmPresetId = preset.Id;
        }
        finally
        {
            _syncingLlmPreset = false;
        }

        RefreshLlmPresetPresentation();
        RefreshSecureCredentialStatus();
        SavePreferenceSettings();
    }

    /// <summary>
    /// A non-empty custom address/model is replaced only after the view asks
    /// the user; saved keys are never part of the replacement.
    /// </summary>
    public bool ShouldConfirmLlmPresetReplacement(int requestedIndex)
    {
        if (requestedIndex < 0
            || requestedIndex >= LlmPresetOptions.Count
            || requestedIndex == LlmPresetCatalog.CustomPresetIndex)
        {
            return false;
        }

        return IsCustomLlmPresetSelected
               && (!string.IsNullOrWhiteSpace(LlmEndpoint) || !string.IsNullOrWhiteSpace(LlmModel));
    }

    public bool RestoreLlmPresetDefaults()
    {
        var preset = GetRestorableLlmPreset();
        if (preset is null)
        {
            return false;
        }

        _syncingLlmPreset = true;
        try
        {
            LlmEndpoint = preset.Endpoint;
            LlmModel = preset.Model;
            SelectedLlmPresetIndex = LlmPresetCatalog.IndexOf(preset);
            _lastLlmPresetId = preset.Id;
        }
        finally
        {
            _syncingLlmPreset = false;
        }

        RefreshLlmPresetPresentation();
        RefreshSecureCredentialStatus();
        SavePreferenceSettings();
        return true;
    }

    /// <summary>
    /// The legacy secret has no service identity, so it may move only once,
    /// during startup, into the slot for the already-persisted endpoint.  A
    /// later endpoint switch deliberately leaves it untouched and unread.
    /// </summary>
    public void MigrateLegacyLlmApiKeyForCurrentEndpoint()
    {
        if (string.IsNullOrWhiteSpace(LlmEndpoint))
        {
            return;
        }

        _credentials.MigrateLegacyLlmApiKey(CurrentLlmCredentialSlot);
    }

    /// <summary>
    /// Startup and reset derive the selector from the persisted pair.  There is
    /// no stored preset choice to drift out of sync with the actual endpoint.
    /// </summary>
    public void SyncLlmPresetSelectionFromSettings()
    {
        var match = LlmPresetCatalog.Match(LlmEndpoint, LlmModel);
        if (match is not null)
        {
            _lastLlmPresetId = match.Id;
        }

        _syncingLlmPreset = true;
        try
        {
            SelectedLlmPresetIndex = LlmPresetCatalog.IndexOf(match);
        }
        finally
        {
            _syncingLlmPreset = false;
        }

        RefreshLlmPresetPresentation();
    }

    private LlmProviderPreset? GetRestorableLlmPreset()
    {
        if (SelectedLlmPreset is { } selected && !LlmPresetCatalog.IsCustom(selected))
        {
            return selected;
        }

        var endpointMatch = LlmPresetCatalog.MatchEndpoint(LlmEndpoint);
        return endpointMatch ?? LlmPresetCatalog.FindById(_lastLlmPresetId);
    }

    private void MarkLlmPresetSelectionCustom()
    {
        if (_syncingLlmPreset)
        {
            return;
        }

        _syncingLlmPreset = true;
        try
        {
            SelectedLlmPresetIndex = LlmPresetCatalog.CustomPresetIndex;
        }
        finally
        {
            _syncingLlmPreset = false;
        }
    }

    private void RefreshLlmPresetPresentation()
    {
        OnPropertyChanged(nameof(SelectedLlmPreset));
        OnPropertyChanged(nameof(IsCustomLlmPresetSelected));
        OnPropertyChanged(nameof(IsCurrentLlmPresetKeyless));
        OnPropertyChanged(nameof(IsLlmApiKeyInputEnabled));
        OnPropertyChanged(nameof(LlmApiKeyHintVisibility));
        OnPropertyChanged(nameof(LlmApiKeyStatusVisibility));
        OnPropertyChanged(nameof(LlmDestinationHintText));
        OnPropertyChanged(nameof(LlmDestinationHintVisibility));
        OnPropertyChanged(nameof(CanRestoreLlmPresetDefaults));
        OnPropertyChanged(nameof(LlmRestorePresetVisibility));
        OnPropertyChanged(nameof(LlmRestorePresetName));
        OnPropertyChanged(nameof(CurrentLlmCredentialSlot));
    }

    partial void OnSelectedLlmPresetIndexChanged(int value) =>
        RefreshLlmPresetPresentation();

    partial void OnLlmEndpointChanged(string value)
    {
        if (_syncingLlmPreset)
        {
            return;
        }

        PendingLlmApiKey = "";
        MarkLlmPresetSelectionCustom();
        SavePreferenceSettings();
        RefreshLlmPresetPresentation();
        RefreshSecureCredentialStatus();
    }

    partial void OnLlmModelChanged(string value)
    {
        if (_syncingLlmPreset)
        {
            return;
        }

        MarkLlmPresetSelectionCustom();
        SavePreferenceSettings();
        RefreshLlmPresetPresentation();
    }
}
