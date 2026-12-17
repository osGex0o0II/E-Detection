namespace EDetection.NativeCore.Services;

// Reused only within one file. A consumer must copy any text retained beyond the current row.
internal sealed class TelemetryRow(int width)
{
    private readonly Range[] _fields = new Range[width];
    private string _line = "";
    private IReadOnlyList<string>? _quoted;

    internal int Count { get; private set; }
    internal ReadOnlySpan<char> this[int index] =>
        (uint)index >= (uint)Count || index >= _fields.Length ? throw new ArgumentOutOfRangeException(nameof(index)) :
        _quoted is null ? _line.AsSpan(_fields[index]).Trim() : _quoted[index].AsSpan();

    internal void Parse(string line)
    {
        _line = line;
        _quoted = line.Contains('"') ? TelemetryCsv.SplitCsvLine(line) : null;
        if (_quoted != null)
        {
            Count = _quoted.Count;
            return;
        }

        Count = 0;
        foreach (var range in line.AsSpan().Split(','))
        {
            // Keep counting excess columns for the malformed-record diagnostic.
            if (Count < _fields.Length) _fields[Count] = range;
            Count++;
        }
    }
}
