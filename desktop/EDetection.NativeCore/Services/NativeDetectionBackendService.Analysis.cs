using static EDetection.NativeCore.Services.ReportComposer;
using static EDetection.NativeCore.Services.TelemetryCsv;
using EDetection.Domain;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private static NativeFileAnalysis AnalyzeFile(
        string path,
        string fileName,
        string relativePath,
        NativeLocation location,
        string reportDate,
        NativeDetectionConfig config,
        DailyEvidence evidence,
        DeviceProfile? profile,
        string? parityTraceKey,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> lines;
        try
        {
            lines = ReadCsvLines(path, cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException
                                   or IOException
                                   or UnauthorizedAccessException
                                   or DecoderFallbackException
                                   or ArgumentException
                                   or NotSupportedException
                                   or PathTooLongException)
        {
            return NativeFileAnalysis.Skipped(
                $"跳过空文件或读取失败: {fileName} ({ex.GetType().Name})");
        }

        if (lines.Count < 2)
        {
            return NativeFileAnalysis.Skipped($"跳过空文件或读取失败: {fileName}");
        }

        var headers = SplitCsvLine(lines[0]);
        var columns = headers
            .Select((header, index) => new
            {
                Name = NormalizeColumnName(header),
                Raw = header.Trim(),
                Index = index,
            })
            .ToList();
        if (!columns.Any(static column => IsKeyParameterColumn(column.Name)))
        {
            return NativeFileAnalysis.Skipped($"跳过：未匹配到关键参数。当前列：{string.Join(", ", headers.Take(5))}...");
        }

        if (columns.Any(c => IsRuleEvaluatedColumn(c.Name)
            && Regex.IsMatch(c.Raw, @"[（(【\[]\s*(?:kV|mV|kA|mA|MW|MWar|Mvar|W|var|%)\s*[）)】\]]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
        {
            return NativeFileAnalysis.Skipped("跳过：测量单位需要换算，请先确认导出模板。");
        }

        // Count physical columns even if the raw labels are identical.
        var ambiguousColumns = columns
            .Where(static column => IsRuleEvaluatedColumn(column.Name))
            .GroupBy(static column => column.Name, StringComparer.Ordinal)
            .Select(static group => new
            {
                group.Key,
                RawHeaders = group
                    .Select(static column => column.Raw)
                    .ToList(),
            })
            .Where(static group => group.RawHeaders.Count > 1)
            .Select(static group => $"{group.Key}({string.Join("/", group.RawHeaders)})")
            .ToList();
        if (ambiguousColumns.Count > 0)
        {
            return NativeFileAnalysis.Skipped(
                $"跳过：列名歧义，无法确定物理量。冲突列：{string.Join("，", ambiguousColumns)}");
        }

        var timeIndex = FindTimeColumnIndex(headers, out var matchedTimeHeader);
        var measurements = columns.Where(c => IsRuleEvaluatedColumn(c.Name))
            .Select(c => new MeasurementColumn(c.Name, c.Index)).ToList();
        var voltageColumns = measurements.Where(c => IsVoltageColumn(c.Name)).ToList();
        var currentColumns = measurements.Where(c => IsCurrentColumn(c.Name)).ToList();
        var activePowerColumns = measurements.Where(c => c.Name == "有功功率").ToList();
        var powerFactorColumns = measurements.Where(c => c.Name == "功率因数").ToList();
        var reactivePowerColumns = measurements.Where(c => c.Name == "无功功率").ToList();
        var temperatureColumns = measurements.Where(c => IsTemperatureColumn(c.Name)).ToList();
        var lineColumns = columns.Where(c => IsLineVoltageColumn(c.Name, c.Raw))
            .Select(c => c.Name).ToHashSet(StringComparer.Ordinal);

        // Derive a file's anomaly_types from the final structured
        // per-row "异常详情" text.  Keep the original row labels until the
        // file is complete so a mixed row (for example voltage + frozen data)
        // retains the same composite summary as the established detection contract.
        var anomalyTypeDetails = new List<string>();
        var rowAnalyses = new List<NativeRowAnalysis>();
        // The trace is intentionally populated only in diagnostic mode.  The
        // lists retain label order and row boundaries until they are HMACed;
        // no plaintext leaves this method.
        List<IReadOnlyList<string>>? rawRowLabels = parityTraceKey is null ? null : [];
        List<IReadOnlyList<string>>? reportableRowLabels = parityTraceKey is null ? null : [];
        var detailPreview = new List<ReportDetailPreview>();
        var keyColumns = voltageColumns
            .Concat(currentColumns)
            .ToList();
        var offlineInvalidCounts = keyColumns.ToDictionary(
            static group => group.Name,
            static _ => 0,
            StringComparer.Ordinal);
        var sensorColumns = reactivePowerColumns
            .Concat(powerFactorColumns)
            .Concat(temperatureColumns)
            .ToList();
        var sensorStates = sensorColumns.ToDictionary(
            static group => group.Name,
            static _ => new NativeSensorColumnState(),
            StringComparer.Ordinal);
        var ruleOptions = ToRuleOptions(config);
        var dataRows = 0;
        foreach (var cells in Records(lines, timeIndex, matchedTimeHeader, cancellationToken))
        {
            if (cells.Count != headers.Count)
            {
                return NativeFileAnalysis.Skipped($"跳过：数据列数 {cells.Count} 与表头 {headers.Count} 不一致。");
            }

            var rowTime = timeIndex < cells.Count ? cells[timeIndex] : "";
            dataRows++;
            var rowVoltageValues = ReadMeasurements(cells, voltageColumns, offlineInvalidCounts, sensorStates);
            var rowCurrentValues = ReadMeasurements(cells, currentColumns, offlineInvalidCounts, sensorStates);
            var rowActivePowerValues = ReadMeasurements(cells, activePowerColumns, offlineInvalidCounts, sensorStates);
            var rowPowerFactorValues = ReadMeasurements(cells, powerFactorColumns, offlineInvalidCounts, sensorStates);
            var rowTemperatureValues = ReadMeasurements(cells, temperatureColumns, offlineInvalidCounts, sensorStates);
            var reactive = ReadMeasurements(cells, reactivePowerColumns, offlineInvalidCounts, sensorStates);
            var rowFreezeCoreValues = BuildReportValues(rowVoltageValues, rowCurrentValues, rowActivePowerValues);
            var rowFreezeAuxValues = BuildReportValues(reactive, rowPowerFactorValues);
            var rowLineVoltageValues = rowVoltageValues.Where(p => lineColumns.Contains(p.Key))
                .ToDictionary(StringComparer.Ordinal);
            var rowTypes = DetectionRowRulePipeline.Default
                .Evaluate(
                    new DetectionRowContext(
                        rowVoltageValues,
                        rowCurrentValues,
                        rowActivePowerValues,
                        rowPowerFactorValues,
                        rowTemperatureValues,
                        voltageColumns.Count),
                    ruleOptions)
                .ToList();
            rawRowLabels?.Add(rowTypes.ToList());
            var reportValues = BuildReportValues(
                rowVoltageValues,
                rowCurrentValues,
                rowActivePowerValues,
                rowPowerFactorValues,
                rowTemperatureValues,
                reactive);
            rowAnalyses.Add(new NativeRowAnalysis(rowTime, rowTypes, rowFreezeCoreValues, rowFreezeAuxValues, rowLineVoltageValues, reportValues));
        }

        if (dataRows == 0)
        {
            return NativeFileAnalysis.Skipped("跳过：没有可检测的采样记录。");
        }

        var freezeRows = rowAnalyses
            .Select(static row => new FreezeDetectionRow(
                row.FreezeCoreValues,
                row.FreezeAuxValues,
                row.FreezeLineVoltageValues))
            .ToList();
        var freezeResults = FreezeRowDetector.DetectDetailed(freezeRows, ruleOptions, cancellationToken);
        for (var rowIndex = 0; rowIndex < rowAnalyses.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rowTypes = rowAnalyses[rowIndex]
                .AnomalyTypes
                .Concat(freezeResults[rowIndex].Labels)
                .ToList();
            // 数据冻结 alone stays a column-level signal and does not become a
            // detail row.  A pure voltage 数据恒定 row is the user-visible
            // result of the new default scope, so it must reach the report.
            // Pure auxiliary constants keep the historical skip behaviour.
            if (rowTypes.Count == 0
                || (rowTypes.All(IsFreezeOnlyType)
                    && !freezeResults[rowIndex].VoltageConstant))
            {
                continue;
            }

            var reportableRowTypes = rowTypes
                .OrderBy(IssueRuleOrder)
                .ToList();
            reportableRowLabels?.Add(reportableRowTypes);
            anomalyTypeDetails.Add(BuildStructuredIssueDetail(reportableRowTypes));

            if (!config.DetailOutputEnabled)
            {
                var compactType = BuildCompactIssueType(reportableRowTypes);
                var preview = BuildDetailPreview(
                    fileName,
                    relativePath,
                    location,
                    compactType,
                    BuildCompactIssueDetail(reportableRowTypes),
                    SeverityForIssueType(compactType),
                    BuildCompactIssueValue(reportableRowTypes, rowAnalyses[rowIndex]),
                    rowAnalyses[rowIndex].Time,
                    rowAnalyses[rowIndex].ReportValues,
                    reportDate);
                preview.SourceIssueTypes = reportableRowTypes.ToList();
                preview.RuleEvidence = RuleEvidence.Describe(reportableRowTypes, ruleOptions);
                if (reportableRowTypes.Any(static type =>
                        type.Contains("数据恒定", StringComparison.Ordinal)))
                {
                    preview.ConstantColumns = freezeResults[rowIndex].ConstantColumns;
                }

                detailPreview.Add(preview);
                continue;
            }

            var detailTypes = BuildDetailPreviewIssueTypes(reportableRowTypes, rowAnalyses[rowIndex], config);

            foreach (var type in detailTypes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var preview = BuildDetailPreview(
                    fileName,
                    relativePath,
                    location,
                    type,
                    BuildRowIssueDetail(type, rowAnalyses[rowIndex], config),
                    SeverityForIssueType(type),
                    BuildIssueValue(type, rowAnalyses[rowIndex], config),
                    rowAnalyses[rowIndex].Time,
                    rowAnalyses[rowIndex].ReportValues,
                    reportDate);
                preview.SourceIssueTypes = SplitIssueTypes(type).ToList();
                preview.RuleEvidence = RuleEvidence.Describe(preview.SourceIssueTypes, ruleOptions);
                if (type.Contains("数据恒定", StringComparison.Ordinal))
                {
                    preview.ConstantColumns = freezeResults[rowIndex].ConstantColumns;
                }

                detailPreview.Add(preview);
            }
        }

        var offlineColumns = offlineInvalidCounts
            .Where(static pair => pair.Value > 0)
            .Select(static pair => pair.Key)
            .OrderBy(static column => Array.IndexOf(ReportValueColumns, column))
            .ThenBy(static column => column, StringComparer.Ordinal)
            .ToList();
        var offlineRatio = dataRows > 0 && keyColumns.Count > 0
            ? (double)offlineInvalidCounts.Values.Sum() / (dataRows * keyColumns.Count)
            : 0.0;
        var isOffline = offlineRatio > 0.5;
        var sensorFaults = sensorStates
            .Where(static pair => IsTemperatureColumn(pair.Key) && pair.Value.FaultCount > 0)
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => new NativeSensorFault(pair.Key, pair.Value.FaultCount))
            .ToList();
        var sensorMissing = sensorStates
            .Where(pair => !isOffline && pair.Key != "无功功率" && pair.Value.HasObservedCell && !pair.Value.HasNonZeroValidValue && pair.Value.FaultCount == 0)
            .Select(static pair => pair.Key)
            .Order(StringComparer.Ordinal)
            .ToList();
        var sensorStatus = new NativeSensorStatusRow(
            fileName,
            location.Building,
            relativePath,
            location.Transformer,
            isOffline,
            sensorFaults.Select(static fault => fault.Name).ToList(),
            sensorMissing,
            isOffline ? "离线" : sensorFaults.Count > 0 || sensorMissing.Count > 0 ? "异常" : "正常",
            BuildSensorStatusReason(isOffline, sensorFaults, sensorMissing));

        if (isOffline)
        {
            var offlineDetail = offlineColumns.Count > 0
                ? string.Join(",", offlineColumns)
                : "所有电气参数";
            var offlineIssueType = $"设备离线({offlineDetail})";
            detailPreview.Add(BuildDetailPreview(
                fileName,
                relativePath,
                location,
                offlineIssueType,
                offlineIssueType,
                "高",
                "",
                date: reportDate));
            detailPreview[^1].RuleEvidence = $"关键字段无效 {offlineInvalidCounts.Values.Sum()} / {dataRows * keyColumns.Count}（{offlineRatio:P1}），超过 50%";
            anomalyTypeDetails.Add("设备离线");
        }

        foreach (var fault in sensorFaults)
        {
            var sensorFaultIssueType = BuildSensorFaultIssueType(fault);
            detailPreview.Add(BuildDetailPreview(
                fileName,
                relativePath,
                location,
                sensorFaultIssueType,
                sensorFaultIssueType,
                "中",
                "",
                date: reportDate));
        }

        var anomalyTypes = BuildFileAnomalyTypes(anomalyTypeDetails);
        if (sensorFaults.Count > 0)
        {
            var sensorTypes = string.Join("; ", sensorFaults.Select(BuildSensorFaultSummaryType));
            anomalyTypes = string.IsNullOrWhiteSpace(anomalyTypes)
                ? sensorTypes
                : $"{anomalyTypes}; {sensorTypes}";
        }

        if (matchedTimeHeader && detailPreview.Count > 0)
        {
            var day = PhaseDay.Capture(rowAnalyses.Select(row => (row.Time, row.ReportValues)), ruleOptions);
            foreach (var detail in detailPreview) detail.PhaseDay = day;
        }

        evidence.Observe(relativePath, reportDate, profile,
            rowAnalyses.Select(row => (matchedTimeHeader ? row.Time : "", row.ReportValues)),
            detailPreview, measurements.Select(c => c.Name).ToArray());

        var parityTrace = BuildParityTrace(
            parityTraceKey,
            dataRows,
            rawRowLabels,
            reportableRowLabels,
            anomalyTypeDetails,
            anomalyTypes);

        return detailPreview.Count > 0
            ? NativeFileAnalysis.Anomaly(
                fileName,
                detailPreview.Count,
                anomalyTypes,
                sensorMissing,
                sensorStatus,
                detailPreview,
                parityTrace)
            : NativeFileAnalysis.Normal(fileName, sensorMissing, sensorStatus, parityTrace);
    }

}
