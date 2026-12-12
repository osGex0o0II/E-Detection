using EDetection.Desktop.Models;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    public InlineOperationStatus LlmConnectionStatus { get; } = new();

    public InlineOperationStatus DesktopNotificationTestStatus { get; } = new();

    public InlineOperationStatus UpdateCheckStatus { get; } = new();

    public InlineOperationStatus PoetryConnectivityStatus { get; } = new();

    public InlineOperationStatus GitHubConnectivityStatus { get; } = new();

    public InlineOperationStatus DetailExplanationStatus { get; } = new();
}
