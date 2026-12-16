namespace EDetection.NativeCore.Detection;

/// <summary>
/// The subset of a parsed row needed by the freeze detector.
/// </summary>
public sealed record FreezeDetectionRow(
    IReadOnlyDictionary<string, double> CoreValues,
    IReadOnlyDictionary<string, double> AuxValues,
    IReadOnlyDictionary<string, double>? LineVoltageValues = null)
{
    /// <summary>
    /// Line-to-line voltages used by the voltage constant scope.  Legacy row
    /// rules may normalize phase-voltage aliases into Uab/Ubc/Uca, so the
    /// backend passes an explicit, strict line-voltage dictionary here.
    /// </summary>
    public IReadOnlyDictionary<string, double> VoltageValues =>
        LineVoltageValues ?? CoreValues;
}

/// <summary>Per-row detector output, including the source of the constant label.</summary>
public sealed record FreezeDetectionResult(
    IReadOnlyList<string> Labels,
    bool VoltageConstant,
    IReadOnlyList<string> ConstantColumns);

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
    private static readonly string[] CurrentColumns = ["Ia", "Ib", "Ic"];
    private static readonly string[] FreezeNonVoltageColumns =
        ["Ia", "Ib", "Ic", "有功功率"];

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
            ConstantScopeVoltage => "线电压 Uab/Ubc/Uca",
            ConstantScopeAuxiliary => "无功功率、功率因数",
            _ => "线电压 Uab/Ubc/Uca、无功功率、功率因数",
        };

    public static bool ConstantScopeIncludesVoltage(int scope) =>
        NormalizeConstantScope(scope) is ConstantScopeVoltage or ConstantScopeAll;

    public static bool ConstantScopeIncludesAuxiliary(int scope) =>
        NormalizeConstantScope(scope) is ConstantScopeAuxiliary or ConstantScopeAll;

    /// <summary>True when the column belongs to the configured constant scope.</summary>
    public static bool ConstantScopeIncludesColumn(int scope, string column) =>
        ConstantScopeColumns(scope).Contains(column, StringComparer.Ordinal);

    public static int NormalizeConstantScope(int scope) =>
        scope is >= ConstantScopeDisabled and <= ConstantScopeAll
            ? scope
            : ConstantScopeVoltage;

    public static IReadOnlyList<IReadOnlyList<string>> Detect(
        IReadOnlyList<FreezeDetectionRow> rows,
        DetectionRuleOptions options,
        CancellationToken cancellationToken) =>
        DetectDetailed(rows, options, cancellationToken)
            .Select(static result => result.Labels)
            .ToList();

    /// <summary>
    /// Detailed variant used by the backend so a pure 数据恒定 row can be
    /// distinguished from a pure 数据冻结 row without parsing the labels.
    /// </summary>
    public static IReadOnlyList<FreezeDetectionResult> DetectDetailed(
        IReadOnlyList<FreezeDetectionRow> rows,
        DetectionRuleOptions options,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0) return [];

        var scope = NormalizeConstantScope(options.FreezeConstantScope);

        // 数据恒定 on voltage requires the full line-voltage trio: every
        // present Uab/Ubc/Uca column must be flat for a window that has no
        // missing sample.  A missing line voltage is conservative (no report),
        // because Ua/Ub/Uc or 220 V phase voltage must never be mistaken for a
        // 380 V line voltage.
        var voltageMasks = new Dictionary<string, IReadOnlyList<bool>>(StringComparer.Ordinal);
        if (ConstantScopeIncludesVoltage(scope))
        {
            foreach (var column in VoltageConstantColumns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var values = rows
                    .Select(row => DetectionMath.GetOptionalValue(row.VoltageValues, column))
                    .ToList();
                voltageMasks[column] = IsAllZero(values)
                    ? new bool[rows.Count]
                    : DetectConstantRun(
                        values,
                        options.FreezeCountThreshold,
                        options.FreezeStdThreshold,
                        cancellationToken);
            }
        }

        var auxiliaryMasks = new Dictionary<string, IReadOnlyList<bool>>(StringComparer.Ordinal);
        if (ConstantScopeIncludesAuxiliary(scope))
        {
            foreach (var column in AuxiliaryConstantColumns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var values = rows
                    .Select(row => DetectionMath.GetOptionalValue(row.AuxValues, column))
                    .ToList();
                auxiliaryMasks[column] = IsAllZero(values)
                    ? new bool[rows.Count]
                    : DetectConstantRun(
                        values,
                        options.FreezeCountThreshold,
                        options.FreezeStdThreshold,
                        cancellationToken);
            }
        }

        var coreMasks = new List<(string Column, IReadOnlyList<bool> Mask)>();
        foreach (var column in FreezeCoreColumns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = rows
                .Select(row => DetectionMath.GetOptionalValue(row.CoreValues, column))
                .ToList();
            if (IsAllZero(values))
            {
                continue;
            }

            // Freeze keeps the pandas-derived missing-as-flat semantics: this
            // predicate has shipped as 数据冻结 and must not change with the
            // constant-scope work.
            coreMasks.Add((
                column,
                DetectFreezeRun(
                    values,
                    options.FreezeCountThreshold,
                    options.FreezeStdThreshold,
                    cancellationToken)));
        }

        var detailed = new List<FreezeDetectionResult>(rows.Count);
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var standby = IsStandbyRow(rows[rowIndex], options);
            var flatCount = 0;
            var nonVoltageFreeze = false;
            foreach (var (column, mask) in coreMasks)
            {
                if (!mask[rowIndex]) continue;
                flatCount++;
                nonVoltageFreeze |= Array.IndexOf(FreezeNonVoltageColumns, column) >= 0;
            }
            var frozen = flatCount >= 2 && !standby;

            var voltageConstant = scope != ConstantScopeDisabled
                && voltageMasks.Count == VoltageConstantColumns.Length
                && voltageMasks.Values.All(mask => mask[rowIndex])
                && HasActiveCurrent(rows[rowIndex], options)
                && !standby
                // All three voltage columns are part of the freeze predicate.
                // When only they are flat, the row is a voltage constant; when
                // a current/active-power column is flat too, freeze wins.
                && !(frozen && nonVoltageFreeze);
            if (frozen && (nonVoltageFreeze || !voltageConstant))
            {
                detailed.Add(new FreezeDetectionResult(["数据冻结"], false, []));
                continue;
            }

            List<string>? constants = voltageConstant ? [.. VoltageConstantColumns] : null;
            foreach (var (column, mask) in auxiliaryMasks)
            {
                if (mask[rowIndex]) (constants ??= []).Add(column);
            }

            detailed.Add(constants is null
                ? new FreezeDetectionResult([], false, [])
                : new FreezeDetectionResult(["数据恒定"], voltageConstant, constants));
        }

        return detailed;
    }

    private static bool IsAllZero(IReadOnlyList<double?> values) =>
        values.All(static value => Math.Abs(value ?? 0) < 0.000_001);

    private static bool HasActiveCurrent(FreezeDetectionRow row, DetectionRuleOptions options)
    {
        foreach (var column in CurrentColumns)
        {
            if (row.CoreValues.TryGetValue(column, out var current) && current >= options.CurrentActiveMinThreshold)
                return true;
        }
        return false;
    }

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
        var hasCurrent = false;
        foreach (var column in CurrentColumns)
        {
            if (!row.CoreValues.TryGetValue(column, out var current)) continue;
            if (!(Math.Abs(current) < options.CurrentActiveMinThreshold)) return false;
            hasCurrent = true;
        }
        if (!hasCurrent) return false;

        foreach (var column in VoltageConstantColumns)
        {
            if (row.CoreValues.TryGetValue(column, out var voltage)
                && !(voltage >= options.VoltageMinThreshold && voltage <= options.VoltageMaxThreshold))
                return false;
        }
        return true;
    }
}
