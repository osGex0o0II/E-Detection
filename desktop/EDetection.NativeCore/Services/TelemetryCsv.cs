using System.Globalization;
using System.Text;
using EDetection.Domain;

namespace EDetection.NativeCore.Services;

internal static class TelemetryCsv
{
    static TelemetryCsv() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    internal static (MeasurementQuality Quality, double Value) Measurement(string column, string cell)
    {
        var parsed = TryParseDouble(cell, out var value);
        return (MeasurementQualityPolicy.Classify(column, parsed, value), value);
    }

    internal static IEnumerable<IReadOnlyList<string>> Records(
        IReadOnlyList<string> lines, int timeIndex, bool matched, CancellationToken token)
    {
        foreach (var line in lines.Skip(1))
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cells = SplitCsvLine(line);
            if (matched && timeIndex < cells.Count && IsStatisticsTailRow(cells[timeIndex])) continue;
            yield return cells;
        }
    }

    internal static IReadOnlyList<string> ReadCsvLines(
        string path,
        CancellationToken cancellationToken, bool headerOnly = false)
    {
        foreach (var encoding in GetCandidateEncodings(path, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return ReadAllLines(path, encoding, cancellationToken, headerOnly);
            }
            catch (DecoderFallbackException)
            {
            }
        }

        return ReadAllLines(path, Encoding.UTF8, cancellationToken, headerOnly);
    }

    private static IReadOnlyList<string> ReadAllLines(
        string path,
        Encoding encoding,
        CancellationToken cancellationToken, bool headerOnly)
    {
        var lines = new List<string>();
        using var reader = new StreamReader(path, encoding, detectEncodingFromByteOrderMarks: true);
        var record = new StringBuilder();
        var quoted = false;
        while (reader.ReadLine() is { } line)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!quoted && !line.Contains('"'))
            {
                lines.Add(line);
                if (headerOnly) break;
                continue;
            }

            if (quoted)
            {
                record.Append('\n');
            }

            record.Append(line);
            var fieldStarted = quoted;
            var closed = false;
            for (var i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (quoted)
                {
                    if (ch != '"') continue;
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        i++;
                        continue;
                    }
                    quoted = false;
                    closed = true;
                }
                else if (ch == ',')
                {
                    fieldStarted = closed = false;
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    if (closed || (ch == '"' && fieldStarted))
                        throw new InvalidDataException("CSV 字段引号位置错误");
                    quoted = ch == '"';
                    fieldStarted = true;
                }
            }

            if (!quoted)
            {
                lines.Add(record.ToString());
                if (headerOnly) break;
                record.Clear();
            }
        }

        if (quoted)
        {
            throw new InvalidDataException("CSV 引号未闭合");
        }

        return lines;
    }

    private static IEnumerable<Encoding> GetCandidateEncodings(
        string path,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var encodings = new List<Encoding>();
        AddEncoding(encodings, DetectPreferredEncoding(path));
        foreach (var encoding in new[]
                 {
                     GetStrictEncoding(936),
                     new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
                     GetStrictEncoding(54936),
                     new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true),
                 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            AddEncoding(encodings, encoding);
        }

        return encodings;
    }

    private static Encoding DetectPreferredEncoding(string path)
    {
        var head = new byte[4096];
        var bytesRead = 0;
        try
        {
            using var stream = File.OpenRead(path);
            bytesRead = stream.Read(head, 0, head.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return GetStrictEncoding(54936);
        }

        if (bytesRead >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF)
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);
        }

        return CanDecodeUtf8(head.AsSpan(0, bytesRead))
            ? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            : GetStrictEncoding(54936);
    }

    private static bool CanDecodeUtf8(ReadOnlySpan<byte> bytes)
    {
        try
        {
            _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static void AddEncoding(List<Encoding> encodings, Encoding encoding)
    {
        if (!encodings.Any(existing => existing.CodePage == encoding.CodePage))
        {
            encodings.Add(encoding);
        }
    }

    private static Encoding GetStrictEncoding(int codePage) =>
        Encoding.GetEncoding(
            codePage,
            EncoderFallback.ExceptionFallback,
            DecoderFallback.ExceptionFallback);

    internal static int FindTimeColumnIndex(IReadOnlyList<string> headers, out bool matchedTimeHeader)
    {
        for (var index = 0; index < headers.Count; index++)
        {
            var header = headers[index];
            if (header.Contains("时间", StringComparison.Ordinal)
                || header.Contains("时刻", StringComparison.Ordinal)
                || header.Contains("Date", StringComparison.OrdinalIgnoreCase)
                || header.Contains("Time", StringComparison.OrdinalIgnoreCase))
            {
                matchedTimeHeader = true;
                return index;
            }
        }

        // The hourly export uses a blank timestamp heading. A named point column is not a clock.
        matchedTimeHeader = headers.Count > 0 && string.IsNullOrWhiteSpace(headers[0]);
        return 0;
    }

    private static readonly string[] StatisticsFooterLabels =
    [
        "最大值",
        "最小值",
        "平均值",
        "合计",
        "总计",
        "Total",
        "Max",
        "Min",
        "Maximum",
        "Minimum",
        "Average",
        "Avg",
        "Sum",
    ];

    // Anchored on the whole cell: a footer label is the entire value of the time
    // cell, never a substring of a measuring-point name such as "MIN-01柜",
    // "Terminal-3" or "Total Feeder".
    internal static bool IsStatisticsTailRow(string value)
    {
        var trimmed = value.Trim().TrimEnd(':', '：').TrimEnd();
        if (trimmed.Length == 0) return false;
        foreach (var label in StatisticsFooterLabels)
        {
            if (string.Equals(trimmed, label, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    internal static IReadOnlyList<string> SplitCsvLine(string line)
    {
        if (!line.Contains('"'))
        {
            return line.Split(',', StringSplitOptions.TrimEntries);
        }

        var cells = new List<string>();
        var current = new List<char>();
        var inQuotes = false;

        for (var index = 0; index < line.Length; index++)
        {
            var currentChar = line[index];
            if (currentChar == '"')
            {
                if (inQuotes && index + 1 < line.Length && line[index + 1] == '"')
                {
                    current.Add('"');
                    index++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (currentChar == ',' && !inQuotes)
            {
                cells.Add(new string(current.ToArray()).Trim());
                current.Clear();
            }
            else
            {
                current.Add(currentChar);
            }
        }

        cells.Add(new string(current.ToArray()).Trim());
        return cells;
    }

    internal static bool TryParseDouble(string value, out double result)
    {
        // Double.TryParse accepts trailing NULs. A damaged telemetry value is not a reading.
        if (value.Contains('\0'))
        {
            result = 0;
            return false;
        }
        var parsed = double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out result)
            || double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.CurrentCulture,
                out result);
        if (parsed && double.IsFinite(result))
        {
            return true;
        }

        result = 0;
        return false;
    }
}
