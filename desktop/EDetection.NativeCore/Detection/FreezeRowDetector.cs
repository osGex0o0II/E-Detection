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
        var voltageMasks = new List<bool[]>();
        if (ConstantScopeIncludesVoltage(scope))
        {
            foreach (var column in VoltageConstantColumns)
            {
                var mask = DetectRun(rows, column, Series.LineVoltage, options, cancellationToken);
                if (mask == null) break;
                voltageMasks.Add(mask);
            }
        }

        var auxiliaryMasks = new List<(string Column, bool[] Mask)>();
        if (ConstantScopeIncludesAuxiliary(scope))
        {
            foreach (var column in AuxiliaryConstantColumns)
            {
                var mask = DetectRun(rows, column, Series.Auxiliary, options, cancellationToken);
                if (mask != null) auxiliaryMasks.Add((column, mask));
            }
        }

        var coreMasks = new List<(string Column, bool[] Mask)>();
        foreach (var column in FreezeCoreColumns)
        {
            var mask = DetectRun(rows, column, Series.Core, options, cancellationToken);
            if (mask != null) coreMasks.Add((column, mask));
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
                && AllPhasesConstant(voltageMasks, rowIndex)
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
                ? NoIssue
                : new FreezeDetectionResult(["数据恒定"], voltageConstant, constants));
        }

        return detailed;
    }

    private static readonly FreezeDetectionResult NoIssue = new([], false, []);

    private static bool AllPhasesConstant(List<bool[]> masks, int index)
    {
        foreach (var mask in masks)
            if (!mask[index]) return false;
        return true;
    }

    private static bool HasActiveCurrent(FreezeDetectionRow row, DetectionRuleOptions options)
    {
        foreach (var column in CurrentColumns)
        {
            if (row.CoreValues.TryGetValue(column, out var current) && current >= options.CurrentActiveMinThreshold)
                return true;
        }
        return false;
    }

    private enum Series { Core, LineVoltage, Auxiliary }

    // Constant windows count observed samples. Freeze windows count adjacent
    // differences, with the initial or missing difference historically flat.
    private static bool[]? DetectRun(
        IReadOnlyList<FreezeDetectionRow> rows,
        string column,
        Series series,
        DetectionRuleOptions options,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var needed = Math.Max(1, options.FreezeCountThreshold);
        if (needed > rows.Count) return null;
        var mask = new bool[rows.Count];
        var length = 0;
        var allZero = true;
        double? previous = null;
        for (var i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            var values = series switch
            {
                Series.LineVoltage => row.VoltageValues,
                Series.Auxiliary => row.AuxValues,
                _ => row.CoreValues
            };
            var current = DetectionMath.GetOptionalValue(values, column);
            allZero &= Math.Abs(current ?? 0) < 0.000_001;
            var missing = !previous.HasValue || !current.HasValue;
            var flat = !missing && Math.Abs(current.GetValueOrDefault() - previous.GetValueOrDefault()) < options.FreezeStdThreshold;
            if (series == Series.Core)
                length = missing || flat ? length + 1 : 0;
            else
                length = flat ? length + 1 : current.HasValue ? 1 : 0;
            mask[i] = length >= needed;
            previous = current;
        }

        return allZero ? null : mask;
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
