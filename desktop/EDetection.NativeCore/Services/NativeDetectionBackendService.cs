using System.Text;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed class NativeDetectionBackendService : IDetectionBackendService
{
    static NativeDetectionBackendService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public Task<int> RunDetectionAsync(
        DetectionRequest request,
        IProgress<DetectionBackendEvent> progress,
        CancellationToken cancellationToken) =>
        DetectionRun.RunDetectionAsync(request, progress, cancellationToken);
}
