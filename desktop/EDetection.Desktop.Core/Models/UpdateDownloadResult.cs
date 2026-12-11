namespace EDetection.Desktop.Models;

public enum UpdateDownloadFailureKind
{
    None,
    MetadataInvalid,
    DigestUnavailable,
    ChecksumUnavailable,
    HttpFailure,
    RedirectFailure,
    IntegrityFailure,
    IoFailure,
    Canceled,
}

public sealed record UpdateDownloadProgress(
    long BytesReceived,
    long? TotalBytes,
    string SourceId);

public sealed record UpdateDownloadResult(
    bool Success,
    string Message,
    string SourceId = "",
    string FilePath = "",
    UpdateDownloadFailureKind FailureKind = UpdateDownloadFailureKind.None,
    bool IntegrityVerified = false,
    bool PublisherVerified = false,
    bool IsImmutable = false)
{
    public static UpdateDownloadResult Failed(
        UpdateDownloadFailureKind failureKind,
        string message,
        string sourceId = "") =>
        new(false, message, sourceId, FailureKind: failureKind);
}
