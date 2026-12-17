namespace EDetection.Domain;

public static class RatioBoundary
{
    // Ratios are fractions, not percentages. Absorb rounding from the mean
    // and subtraction without changing the strict/inclusive rule at equality.
    public static int Compare(double ratio, double limit) =>
        Math.Abs(ratio - limit) <= 1e-14 ? 0 : ratio.CompareTo(limit);
}
