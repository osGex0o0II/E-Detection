namespace EDetection.Desktop.Models;

/// <summary>
/// A transport endpoint.  Official sources may supply metadata; mirrors are
/// download accelerators only and never become a trust root.
/// </summary>
public sealed record UpdateSource(
    string Id,
    string DisplayName,
    Uri BaseUri,
    bool IsOfficial,
    bool SupportsMetadata);

public sealed record UpdateDownloadSource(
    string Id,
    string DisplayName,
    Uri Uri,
    bool IsOfficial);
