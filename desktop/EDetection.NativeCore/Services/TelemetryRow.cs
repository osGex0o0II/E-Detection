namespace EDetection.NativeCore.Services;

// Reused only within one file. A consumer must copy any text retained beyond the current row.
internal sealed class TelemetryRow(int width)
{
    private readonly Range[] _fields = new Range[width];
    private ReadOnlyMemory<char> _line;
    private IReadOnlyList<string>? _quoted;

    internal int Count { get; private set; }
    internal ReadOnlySpan<char> this[int index] =>
        (uint)index >= (uint)Count || index >= _fields.Length ? throw new ArgumentOutOfRangeException(nameof(index)) :
        _quoted is null ? _line.Span[_fields[index]].Trim() : _quoted[index].AsSpan();

    internal void Parse(string line) => Parse(line.AsMemory());

    internal void Parse(ReadOnlyMemory<char> line)
    {
        _line = line;
        _quoted = line.Span.Contains('"') ? TelemetryCsv.SplitCsvLine(line.ToString()) : null;
        if (_quoted != null)
        {
            Count = _quoted.Count;
            return;
        }

        Count = 0;
        foreach (var range in line.Span.Split(','))
        {
            // Keep counting excess columns for the malformed-record diagnostic.
            if (Count < _fields.Length) _fields[Count] = range;
            Count++;
        }
    }
}
