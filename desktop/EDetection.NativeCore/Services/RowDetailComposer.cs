using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;
using static EDetection.NativeCore.Services.ReportComposer;

namespace EDetection.NativeCore.Services;

internal static class RowDetailComposer
{
    internal static void Append(
        List<ReportDetailPreview> details,
        DetectionSourceInfo source,
        NativeRowAnalysis row,
        FreezeDetectionResult freeze,
        IReadOnlyList<string> issues,
        DetectionRuleOptions options,
        CancellationToken cancellationToken)
    {
        if (!options.DetailOutputEnabled)
        {
            Add(IssueSummary.BuildCompactIssueType(issues), IssueSummary.BuildCompactIssueDetail(issues),
                IssueValues.BuildCompactIssueValue(issues, row), issues);
            return;
        }

        foreach (var type in BuildDetailPreviewIssueTypes(issues, row))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Add(type, IssueValues.BuildRowIssueDetail(type, row), IssueValues.BuildIssueValue(type, row),
                SplitIssueTypes(type).ToList());
        }

        void Add(string type, string detail, string value, IReadOnlyList<string> labels)
        {
            var preview = DetailPreviewFactory.BuildDetailPreview(source.FileName, source.RelativePath, source.Location,
                type, detail, DetailPreviewFactory.SeverityForIssueType(type), value, row.Time, row.ReportValues, source.ReportDate);
            preview.SourceIssueTypes = labels.ToList();
            preview.RuleEvidence = RuleEvidence.Describe(labels, options);
            if (labels.Any(static label => label.Contains("数据恒定", StringComparison.Ordinal)))
                preview.ConstantColumns = freeze.ConstantColumns;
            details.Add(preview);
        }
    }

    private static IReadOnlyList<string> BuildDetailPreviewIssueTypes(
        IReadOnlyList<string> rowTypes,
        NativeRowAnalysis row)
    {
        var detailTypes = new List<string>();
        var detailedPtTypes = rowTypes
            .Where(static type => VoltageIssueFormatter.TryGetDetailedPtIssue(type, out _, out _))
            .ToList();
        if (detailedPtTypes.Count > 0)
        {
            detailTypes.Add(string.Join(
                "; ",
                detailedPtTypes
                    .Select(static type => VoltageIssueFormatter.TryGetDetailedPtIssue(type, out var compactType, out _) ? compactType : type)
                    .Concat(rowTypes.Where(static type => VoltageIssueFormatter.TryGetDetailedVoltageIssue(type, out _, out _, out _)))
                    .Distinct(StringComparer.Ordinal)));
            detailTypes.AddRange(rowTypes.Where(static type =>
                !VoltageIssueFormatter.TryGetDetailedPtIssue(type, out _, out _)
                && !VoltageIssueFormatter.TryGetDetailedVoltageIssue(type, out _, out _, out _)
                && !VoltageIssueFormatter.TryGetDetailedImbalanceIssue(type, out _, out _)));
            return detailTypes.Distinct(StringComparer.Ordinal).ToList();
        }

        foreach (var detailType in new[] { "电压过低", "电压过高" })
        {
            var phaseTypes = VoltageIssueFormatter.VoltagePhaseColumns()
                .Select(phaseColumn => $"{phaseColumn.Phase}{detailType}")
                .Where(rowTypes.Contains)
                .ToList();
            if (phaseTypes.Count == 0)
            {
                continue;
            }

            detailTypes.Add(VoltageIssueFormatter.CompactDetailedVoltageIssueType(detailType, phaseTypes, row));
        }

        detailTypes.AddRange(rowTypes
            .Where(static type => !VoltageIssueFormatter.TryGetDetailedVoltageIssue(type, out _, out _, out _))
            .Select(static type => VoltageIssueFormatter.TryGetDetailedImbalanceIssue(type, out var compactType, out _) ? compactType : type));
        return detailTypes.Distinct(StringComparer.Ordinal).ToList();
    }
}
