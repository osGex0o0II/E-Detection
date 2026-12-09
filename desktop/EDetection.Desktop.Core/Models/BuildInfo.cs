namespace EDetection.Desktop.Models;

/// <summary>
/// Build metadata for the About page.  Values come from the published
/// release-info.txt when present and fall back to assembly metadata; missing
/// values are represented by "未知" rather than an empty row.
/// </summary>
public sealed record BuildInfo(
    string ProductVersion,
    string DisplayVersion,
    string Commit,
    string ShortCommit,
    string Configuration,
    string BuildDate,
    string Runtime,
    string ProcessArchitecture);
