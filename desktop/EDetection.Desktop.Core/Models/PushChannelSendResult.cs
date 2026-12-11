namespace EDetection.Desktop.Models;

/// <summary>
/// Result of one HTTP attempt family for a single channel.  No request headers,
/// bodies or secrets are retained here; the dispatcher can log this object
/// without leaking authorization data.
/// </summary>
public sealed record PushChannelSendResult(bool Sent, int? StatusCode, string? ErrorMessage)
{
    public static PushChannelSendResult Success(int statusCode) => new(true, statusCode, null);

    public static PushChannelSendResult Failure(string errorMessage, int? statusCode = null) =>
        new(false, statusCode, errorMessage);
}
