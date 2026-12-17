using System.Globalization;
using System.Text;
using EDetection.Domain;

namespace EDetection.NativeCore.Services;

internal static class TelemetryCsv
{
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(true, true);
    private static readonly Encoding StrictGbk;
    private static readonly Encoding StrictGb18030;

    static TelemetryCsv()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        StrictGbk = GetStrictEncoding(936);
        StrictGb18030 = GetStrictEncoding(54936);
        Utf8First = [StrictUtf8, StrictGbk, StrictGb18030];
        GbFirst = [StrictGb18030, StrictGbk, StrictUtf8];
    }

    internal static (MeasurementQuality Quality, double Value) Measurement(string column, ReadOnlySpan<char> cell)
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
        cancellationToken.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4096];
        var length = stream.Read(head);
        var utf8 = head[..length].StartsWith(Encoding.UTF8.Preamble)
            || System.Text.Unicode.Utf8.IsValid(head[..length]);
        foreach (var encoding in utf8 ? Utf8First : GbFirst)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                stream.Position = 0;
                return ReadAllLines(stream, encoding, cancellationToken, headerOnly);
            }
            catch (DecoderFallbackException)
            {
            }
        }
        stream.Position = 0;
        return ReadAllLines(stream, Encoding.UTF8, cancellationToken, headerOnly);
    }

    private static readonly Encoding[] Utf8First;
    private static readonly Encoding[] GbFirst;

    private static IReadOnlyList<string> ReadAllLines(
        Stream stream,
        Encoding encoding,
        CancellationToken cancellationToken, bool headerOnly)
    {
        var lines = new List<string>();
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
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

    internal static bool TryParseDouble(ReadOnlySpan<char> value, out double result)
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
