namespace EDetection.NativeCore.Detection;

/// <summary>
/// The subset of a parsed row needed by the freeze detector. Keeping this
/// separate from the backend's private row-analysis record lets the freeze
/// logic be tested without exposing service internals.
/// </summary>
public sealed record FreezeDetectionRow(
    IReadOnlyDictionary<string, double> CoreValues,
    IReadOnlyDictionary<string, double> AuxValues);

public static class FreezeRowDetector
{
    public const int ConstantScopeDisabled = 0;
    public const int ConstantScopeVoltage = 1;
    public const int ConstantScopeAuxiliary = 2;
    public const int ConstantScopeAll = 3;

    private static readonly string[] VoltageConstantColumns = ["Uab", "Ubc", "Uca"];
    private static readonly string[] AuxiliaryConstantColumns = ["无功功率", "功率因数"];
    private static readonly string[] AllConstantColumns =
        ["Uab", "Ubc", "Uca", "无功功率", "功率因数"];
    private static readonly string[] NoConstantColumns = [];
    private static readonly string[] FreezeCoreColumns =
        ["Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率"];

    /// <summary>
    /// Measurement columns inspected for 数据恒定.  The result is also the
    /// reusable input for the report category text, so report code can map the
    /// configured scope without duplicating the scope switch.
    /// </summary>
    public static IReadOnlyList<string> ConstantScopeColumns(int scope) =>
        NormalizeConstantScope(scope) switch
        {
            ConstantScopeDisabled => NoConstantColumns,
            ConstantScopeVoltage => VoltageConstantColumns,
            ConstantScopeAuxiliary => AuxiliaryConstantColumns,
            _ => AllConstantColumns,
        };

    /// <summary>Human-readable measurement-point label for report summaries.</summary>
    public static string ConstantScopeMeasurementText(int scope) =>
        NormalizeConstantScope(scope) switch
        {
            ConstantScopeDisabled => "已关闭",
            ConstantScopeVoltage => "三相电压",
            ConstantScopeAuxiliary => "无功功率、功率因数",
            _ => "三相电压、无功功率、功率因数",
        };

    public static bool ConstantScopeIncludesVoltage(int scope) =>
        NormalizeConstantScope(scope) is ConstantScopeVoltage or ConstantScopeAll;

    public static bool ConstantScopeIncludesAuxiliary(int scope) =>
        NormalizeConstantScope(scope) is ConstantScopeAuxiliary or ConstantScopeAll;

    public static int NormalizeConstantScope(int scope) =>
        scope is >= ConstantScopeDisabled and <= ConstantScopeAll
            ? scope
            : ConstantScopeVoltage;

    public static IReadOnlyList<IReadOnlyList<string>> Detect(
        IReadOnlyList<FreezeDetectionRow> rows,
        DetectionRuleOptions options,
        CancellationToken cancellationToken)
    {
        var result = rows
            .Select(static _ => new List<string>())
            .ToList();
        if (rows.Count == 0)
        {
            return result;
        }

        var scope = NormalizeConstantScope(options.FreezeConstantScope);

        // 数据恒定 is evaluated per column, unlike 数据冻结 which needs at
        // least two flat core columns.  Missing samples never count towards a
        // constant window; a flat run must be fully observed.
        var voltageConstantRows = new bool[rows.Count];
        if (ConstantScopeIncludesVoltage(scope))
        {
            CollectConstantRows(
                rows,
                VoltageConstantColumns,
                static row => row.CoreValues,
                options,
                voltageConstantRows,
                cancellationToken);
        }

        var auxiliaryConstantRows = new bool[rows.Count];
        if (ConstantScopeIncludesAuxiliary(scope))
        {
            CollectConstantRows(
                rows,
                AuxiliaryConstantColumns,
                static row => row.AuxValues,
                options,
                auxiliaryConstantRows,
                cancellationToken);
        }

        var coreMasks = new List<IReadOnlyList<bool>>();
        foreach (var column in FreezeCoreColumns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = rows.Select(row => DetectionMath.GetOptionalValue(row.CoreValues, column)).ToList();
            if (IsAllZero(values))
            {
                continue;
            }

            // Freeze keeps the pandas-derived missing-as-flat semantics: this
            // predicate has shipped as 数据冻结 and must not change with the
            // constant-scope work.
            coreMasks.Add(DetectFreezeRun(
                values,
                options.FreezeCountThreshold,
                options.FreezeStdThreshold,
                cancellationToken));
        }

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var standby = IsStandbyRow(rows[rowIndex], options);
            var frozen = coreMasks.Count > 0
                && coreMasks.Count(mask => mask[rowIndex]) >= 2
                && !standby;
            if (frozen)
            {
                // Freeze wins over constant: a row never carries both labels.
                result[rowIndex].Add("数据冻结");
                continue;
            }

            var constant = (voltageConstantRows[rowIndex] && !standby)
                || auxiliaryConstantRows[rowIndex];
            if (constant)
            {
                result[rowIndex].Add("数据恒定");
            }
        }

        return result;
    }

    private static void CollectConstantRows(
        IReadOnlyList<FreezeDetectionRow> rows,
        IReadOnlyList<string> columns,
        Func<FreezeDetectionRow, IReadOnlyDictionary<string, double>> valueSelector,
        DetectionRuleOptions options,
        bool[] target,
        CancellationToken cancellationToken)
    {
        foreach (var column in columns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = rows
                .Select(row => DetectionMath.GetOptionalValue(valueSelector(row), column))
                .ToList();
            if (IsAllZero(values))
            {
                continue;
            }

            var constant = DetectConstantRun(
                values,
                options.FreezeCountThreshold,
                options.FreezeStdThreshold,
                cancellationToken);
            for (var index = 0; index < constant.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (constant[index])
                {
                    target[index] = true;
                }
            }
        }
    }

    private static bool IsAllZero(IReadOnlyList<double?> values) =>
        values.All(static value => Math.Abs(value ?? 0) < 0.000_001);

    private static IReadOnlyList<bool> DetectConstantRun(
        IReadOnlyList<double?> values,
        int countNeed,
        double stdLimit,
        CancellationToken cancellationToken)
    {
        var constant = new bool[values.Count];
        if (countNeed <= 0)
        {
            countNeed = 1;
        }

        if (values.Count < countNeed)
        {
            return constant;
        }

        var windowStart = 0;
        var presentCount = 0;
        var flatPairs = 0;
        for (var index = 0; index < values.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (values[index].HasValue)
            {
                presentCount++;
            }

            if (index > 0
                && values[index].HasValue
                && values[index - 1].HasValue
                && Math.Abs(values[index]!.Value - values[index - 1]!.Value) < stdLimit)
            {
                flatPairs++;
            }

            if (index >= countNeed)
            {
                if (values[windowStart].HasValue)
                {
                    presentCount--;
                }

                if (values[windowStart].HasValue
                    && values[windowStart + 1].HasValue
                    && Math.Abs(values[windowStart]!.Value - values[windowStart + 1]!.Value) < stdLimit)
                {
                    flatPairs--;
                }

                windowStart++;
            }

            if (index + 1 >= countNeed)
            {
                // Every sample in the window must be observed; missing data
                // must never manufacture a constant run.
                constant[index] = presentCount == countNeed
                    && flatPairs == countNeed - 1;
            }
        }

        return constant;
    }

    private static IReadOnlyList<bool> DetectFreezeRun(
        IReadOnlyList<double?> values,
        int countNeed,
        double stdLimit,
        CancellationToken cancellationToken)
    {
        var flat = new bool[values.Count];
        for (var index = 0; index < values.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index == 0)
            {
                flat[index] = true;
                continue;
            }

            // pandas evaluates a difference involving NaN as NaN, then
            // FreezeRule applies fillna(0) before the threshold comparison.
            // Therefore a missing current or previous sample is flat, rather
            // than being compared against a synthetic numeric zero.
            if (!values[index].HasValue || !values[index - 1].HasValue)
            {
                flat[index] = true;
                continue;
            }

            flat[index] = Math.Abs(values[index]!.Value - values[index - 1]!.Value) < stdLimit;
        }

        var frozen = new bool[values.Count];
        if (countNeed <= 0)
        {
            countNeed = 1;
        }

        var flatCount = 0;
        for (var index = 0; index < flat.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (flat[index])
            {
                flatCount++;
            }

            if (index >= countNeed && flat[index - countNeed])
            {
                flatCount--;
            }

            frozen[index] = index + 1 >= countNeed && flatCount >= countNeed;
        }

        return frozen;
    }

    private static bool IsStandbyRow(FreezeDetectionRow row, DetectionRuleOptions options)
    {
        var currentColumns = new[] { "Ia", "Ib", "Ic" }
            .Where(column => row.CoreValues.ContainsKey(column))
            .ToList();
        if (currentColumns.Count == 0)
        {
            return false;
        }

        var allCurrentLow = currentColumns.All(column =>
            Math.Abs(DetectionMath.GetOptionalValue(row.CoreValues, column) ?? 0)
            < options.CurrentActiveMinThreshold);
        if (!allCurrentLow)
        {
            return false;
        }

        var voltageColumns = new[] { "Uab", "Ubc", "Uca" }
            .Where(column => row.CoreValues.ContainsKey(column))
            .ToList();
        return voltageColumns.Count == 0
            || voltageColumns.All(column =>
                DetectionMath.GetOptionalValue(row.CoreValues, column) is { } value
                && value >= options.VoltageMinThreshold
                && value <= options.VoltageMaxThreshold);
    }
}
