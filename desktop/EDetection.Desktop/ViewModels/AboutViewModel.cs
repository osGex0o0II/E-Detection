using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;

namespace EDetection.Desktop.ViewModels;

/// <summary>
/// Lazily loaded data for the About settings section.  System queries only run
/// when the category is first shown, never during application startup.
/// </summary>
public sealed partial class AboutViewModel : ObservableObject
{
    private const string PendingValue = "读取中…";
    private const string Unknown = SystemInfoService.Unknown;

    public const string RepositoryUrl = "https://github.com/osGex0o0II/E-Detection";
    public const string IssuesUrl = "https://github.com/osGex0o0II/E-Detection/issues";
    public const string ReleasesUrl = "https://github.com/osGex0o0II/E-Detection/releases";

    private readonly SystemInfoService _systemInfo;
    private readonly Assembly? _hostAssembly;
    private bool _isLoaded;
    private bool _isLoading;
    private bool _hasAppliedData;

    public AboutViewModel(SystemInfoService? systemInfo = null, Assembly? hostAssembly = null)
    {
        _systemInfo = systemInfo ?? new SystemInfoService();
        _hostAssembly = hostAssembly;
    }

    [ObservableProperty]
    public partial string DisplayVersion { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string ProductVersion { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string CommitText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string ConfigurationText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string BuildDateText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string RuntimeText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string OsName { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string OsVersionText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string OsBuildText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string CpuName { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string CpuCores { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string Memory { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string Architecture { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string ProcessArchitectureText { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string InstallMode { get; set; } = PendingValue;

    [ObservableProperty]
    public partial string TechnicalDetails { get; set; } = PendingValue;

    public bool IsLoaded => _isLoaded;

    public bool IsLoading => _isLoading;

    // The loading placeholder owns the whole section until the first snapshot
    // is applied, so rows do not jump from "读取中…" to their real values.
    // Refreshes keep the previous values visible while the new snapshot loads.
    public Visibility LoadingVisibility => _hasAppliedData
        ? Visibility.Collapsed
        : Visibility.Visible;

    public Visibility ContentVisibility => _hasAppliedData
        ? Visibility.Visible
        : Visibility.Collapsed;

    public async Task EnsureLoadedAsync()
    {
        if (_isLoaded || _isLoading)
        {
            return;
        }

        _isLoading = true;
        OnPropertyChanged(nameof(IsLoading));
        try
        {
            var snapshot = await Task.Run(() => _systemInfo.GetSnapshot(_hostAssembly));
            Apply(snapshot);
            _hasAppliedData = true;
            _isLoaded = true;
        }
        catch
        {
            ApplyUnavailable();
            _hasAppliedData = true;
            _isLoaded = true;
        }
        finally
        {
            _isLoading = false;
            OnPropertyChanged(nameof(IsLoading));
            OnPropertyChanged(nameof(IsLoaded));
            OnPropertyChanged(nameof(LoadingVisibility));
            OnPropertyChanged(nameof(ContentVisibility));
        }
    }

    public void Refresh()
    {
        _isLoaded = false;
        _ = EnsureLoadedAsync();
    }

    private void Apply(SystemInfoSnapshot snapshot)
    {
        var build = snapshot.Build;
        DisplayVersion = build.DisplayVersion;
        ProductVersion = build.ProductVersion;
        CommitText = $"提交 {build.ShortCommit}";
        ConfigurationText = $"配置 {build.Configuration}";
        BuildDateText = $"构建于 {build.BuildDate}";
        RuntimeText = build.Runtime;
        OsName = snapshot.OsName;
        OsVersionText = $"版本 {snapshot.OsVersion}";
        OsBuildText = $"内部版本 {snapshot.OsBuild}";
        CpuName = snapshot.CpuName;
        CpuCores = snapshot.CpuCores;
        Memory = snapshot.Memory;
        Architecture = snapshot.Architecture;
        ProcessArchitectureText = $"应用进程 {build.ProcessArchitecture}";
        InstallMode = snapshot.InstallMode;
        TechnicalDetails = snapshot.TechnicalDetails;
    }

    private void ApplyUnavailable()
    {
        DisplayVersion = Unknown;
        ProductVersion = Unknown;
        CommitText = $"提交 {Unknown}";
        ConfigurationText = $"配置 {Unknown}";
        BuildDateText = $"构建于 {Unknown}";
        RuntimeText = Unknown;
        OsName = Unknown;
        OsVersionText = Unknown;
        OsBuildText = Unknown;
        CpuName = Unknown;
        CpuCores = Unknown;
        Memory = Unknown;
        Architecture = Unknown;
        ProcessArchitectureText = Unknown;
        InstallMode = Unknown;
        TechnicalDetails = Unknown;
    }
}
