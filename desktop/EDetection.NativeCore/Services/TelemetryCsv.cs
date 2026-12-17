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

    // A decoding retry starts with a fresh consumer. Never publish evidence from a
    // partial attempt, even if a different encoding is needed only near EOF.
    internal static T ReadCsv<T>(string path, CancellationToken token,
        Func<IEnumerator<ReadOnlyMemory<char>>, T> consume, bool headerOnly = false)
    {
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4096];
        var length = stream.Read(head);
        var utf8 = head[..length].StartsWith(Encoding.UTF8.Preamble)
            || IsUtf8Prefix(head[..length], stream.Position < stream.Length);
        foreach (var encoding in utf8 ? Utf8First : GbFirst)
        {
            try { return Attempt(encoding); }
            catch (DecoderFallbackException) { }
        }
        return Attempt(Encoding.UTF8);

        T Attempt(Encoding encoding)
        {
            token.ThrowIfCancellationRequested();
            stream.Position = 0;
            using var lines = ReadLines(stream, encoding, token).GetEnumerator();
            var result = consume(lines);
            // A rejected header or row must not hide malformed quotes or a late
            // decoding error. Discovery is the only header-only operation.
            if (!headerOnly)
                while (lines.MoveNext()) { }
            return result;
        }
    }

    private static bool IsUtf8Prefix(ReadOnlySpan<byte> prefix, bool moreData)
    {
        if (System.Text.Unicode.Utf8.IsValid(prefix)) return true;
        if (!moreData) return false;
        // Ignore only a genuinely incomplete trailing rune, never an invalid byte.
        var start = prefix.Length - 1;
        while (start > 0 && prefix.Length - start < 4 && (prefix[start] & 0xc0) == 0x80) start--;
        return Rune.DecodeFromUtf8(prefix[start..], out _, out _) == System.Buffers.OperationStatus.NeedMoreData
            && System.Text.Unicode.Utf8.IsValid(prefix[..start]);
    }

    private static readonly Encoding[] Utf8First;
    private static readonly Encoding[] GbFirst;

    // A slice is valid only until MoveNext. Retained headers and feeder rows
    // take their own copy. Short reports avoid the extra block buffer entirely.
    internal static IEnumerable<ReadOnlyMemory<char>> PhysicalLines(TextReader reader, bool buffered, CancellationToken token)
    {
        if (!buffered)
        {
            while (reader.ReadLine() is { } line) yield return line.AsMemory();
            yield break;
        }

        var buffer = new char[32768];
        StringBuilder? partial = null;
        var skipLf = false;
        int count;
        while ((count = reader.ReadBlock(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            var start = skipLf && buffer[0] == '\n' ? 1 : 0;
            skipLf = false;
            while (start < count)
            {
                var length = buffer.AsSpan(start, count - start).IndexOfAny('\r', '\n');
                if (length < 0)
                {
                    (partial ??= new StringBuilder()).Append(buffer, start, count - start);
                    break;
                }
                if (partial is { Length: > 0 })
                {
                    yield return partial.Append(buffer, start, length).ToString().AsMemory();
                    partial.Clear();
                }
                else yield return buffer.AsMemory(start, length);

                start += length + 1;
                if (buffer[start - 1] != '\r') continue;
                if (start == count) skipLf = true;
                else if (buffer[start] == '\n') start++;
            }
        }
        if (partial is { Length: > 0 }) yield return partial.ToString().AsMemory();
    }

    private static IEnumerable<ReadOnlyMemory<char>> ReadLines(
        Stream stream,
        Encoding encoding,
        CancellationToken cancellationToken)
    {
        // Keep small daily files cheap while avoiding repeated buffer refills on wide exports.
        var bufferSize = stream.Length >= 64 * 1024 ? 16 * 1024 : 1024;
        using var reader = new StreamReader(stream, encoding, detectEncodingFromByteOrderMarks: true,
            bufferSize: bufferSize, leaveOpen: true);
        StringBuilder? record = null;
        var quoted = false;
        foreach (var memory in PhysicalLines(reader, stream.Length >= 1024 * 1024, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = memory.Span;
            if (!quoted && !line.Contains('"'))
            {
                yield return memory;
                continue;
            }

            record ??= new StringBuilder();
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
                yield return record.ToString().AsMemory();
                record.Clear();
            }
        }

        if (quoted)
        {
            throw new InvalidDataException("CSV 引号未闭合");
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
