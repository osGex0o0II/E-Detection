using System.Net;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Downloads the exact <c>E-Detection-Setup.exe</c> asset and validates
/// its size and SHA-256 before moving it out of the <c>.download</c> staging
/// file.  Mirrors only supply bytes; the expected digest comes from official
/// GitHub metadata or the official checksum asset.
/// </summary>
public sealed class UpdateDownloadService
{
    private const int MaxRedirects = 5;
    private const int MaxChecksumBytes = 256 * 1024;
    private static readonly TimeSpan ChecksumTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan TotalTimeout = TimeSpan.FromMinutes(20);

    public static string DefaultDownloadDirectory =>
        Path.Combine(SettingsService.SettingsDirectory, "updates");

    public async Task<UpdateDownloadResult> DownloadAsync(
        UpdateCheckResult metadata,
        IReadOnlyList<UpdateDownloadSource> sources,
        string destinationDirectory,
        HttpMessageHandler? handler = null,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (metadata.MetadataTrust is not (UpdateTrustPolicy.OfficialApiTrust
                or UpdateTrustPolicy.OfficialManifestTrust
                or UpdateTrustPolicy.OfficialCacheTrust)
            || !UpdateTrustPolicy.IsInstallerName(metadata.InstallerName)
            || metadata.InstallerSize <= 0
            || !UpdateTrustPolicy.TryGetOfficialInstallerUri(metadata.InstallerDownloadUrl, out _))
        {
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.MetadataInvalid,
                "官方发布信息不完整，已取消下载。请打开发布页面手动下载。");
        }

        using var client = UpdateHttp.CreateClient(handler);
        string expectedDigest;
        if (UpdateTrustPolicy.TryParseSha256(metadata.InstallerDigest, out var apiDigest))
        {
            expectedDigest = apiDigest;
        }
        else if (metadata.HasChecksumAsset)
        {
            var checksum = await TryFetchChecksumAsync(client, metadata, cancellationToken)
                .ConfigureAwait(false);
            if (checksum is null)
            {
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.ChecksumUnavailable,
                    "无法读取官方 SHA-256 校验文件，已取消下载。请打开发布页面手动下载。");
            }

            expectedDigest = checksum;
        }
        else
        {
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.DigestUnavailable,
                "发布信息缺少官方 SHA-256 摘要，已取消自动下载。请打开发布页面手动下载。");
        }

        string finalPath;
        try
        {
            Directory.CreateDirectory(destinationDirectory);
            finalPath = Path.Combine(destinationDirectory, UpdateSourceCatalog.InstallerFileName);
        }
        catch (Exception exception) when (exception is IOException
                                          or UnauthorizedAccessException
                                          or ArgumentException
                                          or NotSupportedException)
        {
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.IoFailure,
                "无法创建更新下载目录。");
        }

        using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        total.CancelAfter(TotalTimeout);
        var failure = "";
        var failureSource = "";
        var failureKind = UpdateDownloadFailureKind.HttpFailure;
        foreach (var source in sources)
        {
            if (total.IsCancellationRequested)
            {
                break;
            }

            var attempt = await TryDownloadSourceAsync(
                    client,
                    source,
                    finalPath,
                    metadata.InstallerSize,
                    expectedDigest,
                    progress,
                    total.Token,
                    cancellationToken)
                .ConfigureAwait(false);
            if (attempt.Success)
            {
                return attempt with { IsImmutable = metadata.IsImmutable };
            }

            failure = attempt.Message;
            failureSource = attempt.SourceId;
            failureKind = attempt.FailureKind;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.Canceled,
                "下载已取消。");
        }

        if (total.IsCancellationRequested)
        {
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.HttpFailure,
                "下载超时，未能完成校验。请稍后重试或打开发布页面手动下载。",
                failureSource);
        }

        return UpdateDownloadResult.Failed(
            failureKind,
            string.IsNullOrWhiteSpace(failure)
                ? "所有下载源均不可用，请打开发布页面手动下载。"
                : $"所有下载源均失败：{failure}",
            failureSource);
    }

    private async Task<UpdateDownloadResult> TryDownloadSourceAsync(
        HttpClient client,
        UpdateDownloadSource source,
        string finalPath,
        long expectedSize,
        string expectedDigest,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken totalToken,
        CancellationToken callerToken)
    {
        var tempPath = $"{finalPath}.download";
        for (var attemptIndex = 0; attemptIndex < 2; attemptIndex++)
        {
            var allowResume = attemptIndex == 0;
            try
            {
                var result = await DownloadOnceAsync(
                        client,
                        source,
                        tempPath,
                        finalPath,
                        expectedSize,
                        expectedDigest,
                        allowResume,
                        progress,
                        totalToken,
                        callerToken)
                    .ConfigureAwait(false);
                if (result.Success)
                {
                    return result;
                }

                if (result.FailureKind is not UpdateDownloadFailureKind.IntegrityFailure
                    || !allowResume)
                {
                    return result;
                }

                // A stale or poisoned partial file must not turn into a
                // permanent failure: retry the same source once from zero.
            }
            catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    "下载超时。",
                    source.Id);
            }
            catch (Exception exception) when (exception is HttpRequestException
                                              or UpdateTransportException
                                              or IOException
                                              or UnauthorizedAccessException
                                              or InvalidOperationException
                                              or FormatException
                                              or UriFormatException)
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    $"{source.DisplayName}: {exception.Message}",
                    source.Id);
            }
        }

        DeleteTemporaryFile(tempPath);
        return UpdateDownloadResult.Failed(
            UpdateDownloadFailureKind.IntegrityFailure,
            $"{source.DisplayName}: SHA-256 校验失败。",
            source.Id);
    }

    private async Task<UpdateDownloadResult> DownloadOnceAsync(
        HttpClient client,
        UpdateDownloadSource source,
        string tempPath,
        string finalPath,
        long expectedSize,
        string expectedDigest,
        bool allowResume,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken totalToken,
        CancellationToken callerToken)
    {
        UpdateTrustPolicy.ValidateHttpsWithoutUserInfo(source.Uri, "下载地址");
        var resumeLength = allowResume && File.Exists(tempPath)
            ? new FileInfo(tempPath).Length
            : 0;
        if (resumeLength >= expectedSize)
        {
            resumeLength = 0;
            DeleteTemporaryFile(tempPath);
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(totalToken);
        attempt.CancelAfter(AttemptTimeout);
        var (response, _) = await UpdateHttp.SendWithRedirectsAsync(
                client,
                requestUri =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                    UpdateHttp.SetInstallerAccept(request);
                    if (resumeLength > 0)
                    {
                        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(resumeLength, null);
                    }

                    return request;
                },
                source.Uri,
                MaxRedirects,
                HttpCompletionOption.ResponseHeadersRead,
                attempt.Token)
            .ConfigureAwait(false);

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable
                && resumeLength > 0)
            {
                // The server rejected our partial offset.  Delete it and let
                // the caller retry this source from zero.
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.IntegrityFailure,
                    $"{source.DisplayName}: Range 请求无效。",
                    source.Id);
            }

            if (UpdateHttp.IsRedirect(response.StatusCode)
                || response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    $"{source.DisplayName}: HTTP {(int)response.StatusCode}。",
                    source.Id);
            }

            if (UpdateHttp.IsHtmlContent(response))
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    $"{source.DisplayName}: 返回了网页而不是安装包。",
                    source.Id);
            }

            var contentLength = response.Content.Headers.ContentLength;
            var isPartial = response.StatusCode == HttpStatusCode.PartialContent;
            if (contentLength is null)
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    $"{source.DisplayName}: 缺少 Content-Length。",
                    source.Id);
            }

            if (isPartial)
            {
                if (resumeLength <= 0
                    || contentLength != expectedSize - resumeLength
                    || !HasExpectedContentRange(response, resumeLength, expectedSize))
                {
                    DeleteTemporaryFile(tempPath);
                    return UpdateDownloadResult.Failed(
                        UpdateDownloadFailureKind.HttpFailure,
                        $"{source.DisplayName}: Range 响应与官方大小不一致。",
                        source.Id);
                }
            }
            else if (contentLength != expectedSize)
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    $"{source.DisplayName}: 文件大小与官方发布信息不一致。",
                    source.Id);
            }

            if (isPartial && (!File.Exists(tempPath) || new FileInfo(tempPath).Length != resumeLength))
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.IoFailure,
                    $"{source.DisplayName}: 无法继续未完成的下载。",
                    source.Id);
            }

            try
            {
                await using var stream = await response.Content
                    .ReadAsStreamAsync(attempt.Token)
                    .ConfigureAwait(false);
                await using var file = new FileStream(
                    tempPath,
                    isPartial ? FileMode.Append : FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 81920,
                    useAsync: true);
                var buffer = new byte[81920];
                long received = isPartial ? resumeLength : 0;
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, attempt.Token).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await file.WriteAsync(buffer.AsMemory(0, read), attempt.Token).ConfigureAwait(false);
                    received += read;
                    progress?.Report(new UpdateDownloadProgress(received, expectedSize, source.Id));
                }

                await file.FlushAsync(attempt.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                DeleteTemporaryFile(tempPath);
                throw;
            }
            catch (Exception exception) when (exception is HttpRequestException
                                              or IOException
                                              or UnauthorizedAccessException)
            {
                DeleteTemporaryFile(tempPath);
                return UpdateDownloadResult.Failed(
                    UpdateDownloadFailureKind.HttpFailure,
                    $"{source.DisplayName}: {exception.Message}",
                    source.Id);
            }
        }

        var downloadedSize = File.Exists(tempPath) ? new FileInfo(tempPath).Length : 0;
        if (downloadedSize != expectedSize)
        {
            DeleteTemporaryFile(tempPath);
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.IntegrityFailure,
                $"{source.DisplayName}: 下载完成但文件大小不符。",
                source.Id);
        }

        var actualDigest = await UpdateTrustPolicy
            .ComputeSha256Async(tempPath, totalToken)
            .ConfigureAwait(false);
        if (!string.Equals(actualDigest, expectedDigest, StringComparison.OrdinalIgnoreCase))
        {
            DeleteTemporaryFile(tempPath);
            return UpdateDownloadResult.Failed(
                UpdateDownloadFailureKind.IntegrityFailure,
                $"{source.DisplayName}: SHA-256 校验失败。",
                source.Id);
        }

        File.Move(tempPath, finalPath, overwrite: true);
        return new UpdateDownloadResult(
            Success: true,
            Message: $"已从 {source.DisplayName} 下载并通过 SHA-256 校验。",
            SourceId: source.Id,
            FilePath: finalPath,
            IntegrityVerified: true,
            PublisherVerified: false);
    }

    private static async Task<string?> TryFetchChecksumAsync(
        HttpClient client,
        UpdateCheckResult metadata,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(metadata.ChecksumDownloadUrl, UriKind.Absolute, out var uri))
        {
            return null;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ChecksumTimeout);
            var (response, _) = await UpdateHttp.SendWithRedirectsAsync(
                    client,
                    requestUri =>
                    {
                        var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                        request.Headers.Accept.ParseAdd("text/plain");
                        return request;
                    },
                    uri,
                    MaxRedirects,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token)
                .ConfigureAwait(false);
            using (response)
            {
                if (!response.IsSuccessStatusCode || UpdateHttp.IsHtmlContent(response))
                {
                    return null;
                }

                var text = await UpdateHttp
                    .ReadLimitedStringAsync(response.Content, MaxChecksumBytes, timeout.Token)
                    .ConfigureAwait(false);
                return UpdateTrustPolicy.TryParseChecksumText(
                    text,
                    metadata.InstallerName,
                    out var digest)
                    ? digest
                    : null;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException
                                          or UpdateTransportException
                                          or OperationCanceledException
                                          or InvalidOperationException
                                          or FormatException
                                          or UriFormatException)
        {
            return null;
        }
    }

    private static bool HasExpectedContentRange(
        HttpResponseMessage response,
        long start,
        long expectedSize)
    {
        var range = response.Content.Headers.ContentRange;
        return range is not null
               && range.HasRange
               && range.From == start
               && range.To == expectedSize - 1
               && range.Length == expectedSize;
    }

    private static void DeleteTemporaryFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (Exception exception) when (exception is IOException
                                          or UnauthorizedAccessException)
        {
        }
    }
}
