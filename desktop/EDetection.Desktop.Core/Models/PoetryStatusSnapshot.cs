using System.Net;

namespace EDetection.Desktop.Models;

public sealed record PoetryStatusSnapshot(
    string Text,
    string Source,
    bool IsFallback)
{
    public static PoetryStatusSnapshot Fallback { get; } = new(
        "山重水复疑无路，柳暗花明又一村。",
        "南宋 · 陆游 · 游山西村",
        true);
}

public sealed record PoetryFetchOutcome(
    PoetryStatusSnapshot Snapshot,
    bool Succeeded,
    HttpStatusCode? StatusCode)
{
    public static PoetryFetchOutcome Success(PoetryStatusSnapshot snapshot) =>
        new(snapshot, true, null);

    public static PoetryFetchOutcome Failure(HttpStatusCode? statusCode) =>
        new(PoetryStatusSnapshot.Fallback, false, statusCode);
}
