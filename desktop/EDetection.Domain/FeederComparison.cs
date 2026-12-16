namespace EDetection.Domain;

/// <summary>Compare only peer circuits in one export at the same hour. No inferred wiring or absolute voltage limit.</summary>
public static class FeederComparison
{
    public const double RelativeDifference = 0.10;
    public const int MinimumHours = 3;

    public const int MinimumPeers = 3;

    public static (int[] Outliers, int ComparedHours) Compare(IReadOnlyList<Dictionary<int, double>> circuits)
    {
        var comparedHours = 0;
        var counts = new int[circuits.Count];
        for (var hour = 0; hour < 24; hour++)
        {
            var peers = circuits.Select(series => series.GetValueOrDefault(hour))
                .Where(v => v > 0 && double.IsFinite(v)).Order().ToArray();
            if (peers.Length < MinimumPeers) continue;
            comparedHours++;
            var median = (peers[(peers.Length - 1) / 2] + peers[peers.Length / 2]) / 2;
            for (var i = 0; i < circuits.Count; i++)
            {
                if (circuits[i].TryGetValue(hour, out var value) && value > 0 && double.IsFinite(value)
                    && Math.Abs(value - median) >= median * RelativeDifference)
                {
                    counts[i]++;
                }
            }
        }
        return (counts, comparedHours);
    }
}
