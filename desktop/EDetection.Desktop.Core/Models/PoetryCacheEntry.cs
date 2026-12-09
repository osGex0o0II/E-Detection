namespace EDetection.Desktop.Models;

/// <summary>
/// One poem kept in the off-screen queue.  The text is the dedupe key; the
/// source and timestamp travel with it so a queued line can be shown without
/// another network request.
/// </summary>
public sealed record PoetryCacheEntry(
    string Text,
    string Source,
    DateTimeOffset FetchedAt);
