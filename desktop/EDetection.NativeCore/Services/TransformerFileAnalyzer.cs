using System.Text;
using System.Text.RegularExpressions;
using EDetection.Domain;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;
using static EDetection.NativeCore.Services.ReportComposer;
using static EDetection.NativeCore.Services.TelemetryCsv;

namespace EDetection.NativeCore.Services;

internal static class TransformerFileAnalyzer
{
    internal static NativeFileAnalysis AnalyzeFile(
        DetectionSourceInfo source,
        DetectionRuleOptions config,
        out Action<DailyEvidence>? observe,
        DeviceProfile? profile,
        string? parityTraceKey,
        CancellationToken cancellationToken)
    {
        observe = null;
        Action<DailyEvidence>? pending = null;
        try
        {
            var result = ReadCsv(source.Path, cancellationToken, lines =>
                AnalyzeRows(lines, source, config, out pending, profile, parityTraceKey, cancellationToken));
            observe = pending;
            return result;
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
                $"跳过空文件或读取失败: {source.FileName} ({ex.GetType().Name})");
        }
    }

    private static NativeFileAnalysis AnalyzeRows(IEnumerator<ReadOnlyMemory<char>> lines, DetectionSourceInfo source,
        DetectionRuleOptions config, out Action<DailyEvidence>? observe, DeviceProfile? profile,
        string? parityTraceKey, CancellationToken cancellationToken)
    {
        observe = null;
        var (_, fileName, relativePath, location, reportDate) = source;
        var header = lines.MoveNext() ? lines.Current.ToString() : null;
        if (header == null || !lines.MoveNext())
        {
            return NativeFileAnalysis.Skipped($"跳过空文件或读取失败: {fileName}");
        }

        var headers = SplitCsvLine(header);
        var columns = headers
            .Select((header, index) => new
            {
                Name = MeasurementColumns.NormalizeColumnName(header),
                Raw = header.Trim(),
                Index = index,
            })
            .ToList();
        if (!columns.Any(static column => MeasurementColumns.IsKeyParameterColumn(column.Name)))
        {
            return NativeFileAnalysis.Skipped($"跳过：未匹配到关键参数。当前列：{string.Join(", ", headers.Take(5))}...");
        }

        if (columns.Any(c => MeasurementColumns.IsRuleEvaluatedColumn(c.Name)
            && Regex.IsMatch(c.Raw, @"[（(【\[]\s*(?:kV|mV|kA|mA|MW|MWar|Mvar|W|var|%|％)\s*[）)】\]](?:\s*[（(【\[][^\r\n）)】\]]*[）)】\]])*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
        {
            return NativeFileAnalysis.Skipped("跳过：测量单位需要换算，请先确认导出模板。");
        }

        // Count physical columns even if the raw labels are identical.
        var ambiguousColumns = columns
            .Where(static column => MeasurementColumns.IsRuleEvaluatedColumn(column.Name))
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
        var measurements = columns.Where(c => MeasurementColumns.IsRuleEvaluatedColumn(c.Name))
            .Select(c => new MeasurementColumn(c.Name, c.Index)).ToList();
        var voltageColumns = measurements.Where(c => MeasurementColumns.IsVoltageColumn(c.Name)).ToList();
        var currentColumns = measurements.Where(c => MeasurementColumns.IsCurrentColumn(c.Name)).ToList();
        var activePowerColumns = measurements.Where(c => c.Name == "有功功率").ToList();
        var powerFactorColumns = measurements.Where(c => c.Name == "功率因数").ToList();
        var reactivePowerColumns = measurements.Where(c => c.Name == "无功功率").ToList();
        var temperatureColumns = measurements.Where(c => MeasurementColumns.IsTemperatureColumn(c.Name)).ToList();
        var lineColumns = columns.Where(c => MeasurementColumns.IsLineVoltageColumn(c.Name, c.Raw))
            .Select(c => c.Name).ToHashSet(StringComparer.Ordinal);

        // Derive a file's anomaly_types from the final structured
        // per-row "异常详情" text.  Keep the original row labels until the
        // file is complete so a mixed row (for example voltage + frozen data)
        // retains the same composite summary as the established detection contract.
        var anomalyTypeDetails = new List<string>();
        var rowAnalyses = new List<NativeRowAnalysis>();
        var trace = parityTraceKey is null ? null : new ParityTraceBuilder(parityTraceKey);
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
        // Only the synchronous row rules see these buffers. Retained evidence owns a separate snapshot.
        var rowVoltageValues = new Dictionary<string, double>(StringComparer.Ordinal);
        var rowCurrentValues = new Dictionary<string, double>(StringComparer.Ordinal);
        var rowActivePowerValues = new Dictionary<string, double>(StringComparer.Ordinal);
        var rowPowerFactorValues = new Dictionary<string, double>(StringComparer.Ordinal);
        var rowTemperatureValues = new Dictionary<string, double>(StringComparer.Ordinal);
        var reactive = new Dictionary<string, double>(StringComparer.Ordinal);
        var context = new DetectionRowContext(rowVoltageValues, rowCurrentValues, rowActivePowerValues,
            rowPowerFactorValues, rowTemperatureValues, voltageColumns.Count);
        var allLineVoltages = lineColumns.Count == voltageColumns.Count;
        var dataRows = 0;
        var cells = new TelemetryRow(headers.Count);
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (lines.Current.Span.IsWhiteSpace()) continue;
            cells.Parse(lines.Current);
            var rowTime = timeIndex < cells.Count ? cells[timeIndex].ToString() : "";
            if (matchedTimeHeader && IsStatisticsTailRow(rowTime)) continue;
            if (cells.Count != headers.Count)
            {
                return NativeFileAnalysis.Skipped($"跳过：数据列数 {cells.Count} 与表头 {headers.Count} 不一致。");
            }

            dataRows++;
            MeasurementReader.ReadMeasurements(rowVoltageValues, cells, voltageColumns, offlineInvalidCounts, sensorStates);
            MeasurementReader.ReadMeasurements(rowCurrentValues, cells, currentColumns, offlineInvalidCounts, sensorStates);
            MeasurementReader.ReadMeasurements(rowActivePowerValues, cells, activePowerColumns, offlineInvalidCounts, sensorStates);
            MeasurementReader.ReadMeasurements(rowPowerFactorValues, cells, powerFactorColumns, offlineInvalidCounts, sensorStates);
            MeasurementReader.ReadMeasurements(rowTemperatureValues, cells, temperatureColumns, offlineInvalidCounts, sensorStates);
            MeasurementReader.ReadMeasurements(reactive, cells, reactivePowerColumns, offlineInvalidCounts, sensorStates);
            var rowTypes = DetectionRowRulePipeline.Default.Evaluate(context, config);
            trace?.RecordRaw(rowTypes);
            var reportValues = new Dictionary<string, double>(measurements.Count, StringComparer.Ordinal);
            CopyValues(rowVoltageValues, reportValues);
            CopyValues(rowCurrentValues, reportValues);
            CopyValues(rowActivePowerValues, reportValues);
            CopyValues(rowPowerFactorValues, reportValues);
            CopyValues(rowTemperatureValues, reportValues);
            CopyValues(reactive, reportValues);

            // Freeze checks read fixed sets of keys. Phase aliases must stay out of line-voltage checks.
            var lineValues = allLineVoltages ? reportValues : rowVoltageValues
                .Where(pair => lineColumns.Contains(pair.Key)).ToDictionary(StringComparer.Ordinal);
            rowAnalyses.Add(new NativeRowAnalysis(rowTime, rowTypes,
                new FreezeDetectionRow(reportValues, reportValues, lineValues), reportValues));
        } while (lines.MoveNext());

        if (dataRows == 0)
        {
            return NativeFileAnalysis.Skipped("跳过：没有可检测的采样记录。");
        }

        var freezeRows = rowAnalyses
            .Select(static row => row.Freeze)
            .ToList();
        var freezeResults = FreezeRowDetector.DetectDetailed(freezeRows, config, cancellationToken);
        for (var rowIndex = 0; rowIndex < rowAnalyses.Count; rowIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (rowAnalyses[rowIndex].AnomalyTypes.Count == 0 && freezeResults[rowIndex].Labels.Count == 0) continue;
            var rowTypes = rowAnalyses[rowIndex]
                .AnomalyTypes
                .Concat(freezeResults[rowIndex].Labels)
                .ToList();
            // 数据冻结 alone stays a column-level signal and does not become a
            // detail row.  A pure voltage 数据恒定 row is the user-visible
            // result of the new default scope, so it must reach the report.
            // Pure auxiliary constants keep the historical skip behaviour.
            if (rowTypes.Count == 0
                || (rowTypes.All(IssueClassification.IsFreezeOnlyType)
                    && !freezeResults[rowIndex].VoltageConstant))
            {
                continue;
            }

            var reportableRowTypes = rowTypes
                .OrderBy(IssueClassification.IssueRuleOrder)
                .ToList();
            trace?.RecordReportable(reportableRowTypes);
            anomalyTypeDetails.Add(IssueSummary.BuildStructuredIssueDetail(reportableRowTypes));

            RowDetailComposer.Append(detailPreview, source, rowAnalyses[rowIndex], freezeResults[rowIndex],
                reportableRowTypes, config, cancellationToken);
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
            .Where(static pair => MeasurementColumns.IsTemperatureColumn(pair.Key) && pair.Value.FaultCount > 0)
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
            DetailPreviewFactory.BuildSensorStatusReason(isOffline, sensorFaults, sensorMissing));

        if (isOffline)
        {
            var offlineDetail = offlineColumns.Count > 0
                ? string.Join(",", offlineColumns)
                : "所有电气参数";
            var offlineIssueType = $"设备离线({offlineDetail})";
            detailPreview.Add(DetailPreviewFactory.BuildDetailPreview(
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
            var sensorFaultIssueType = DetailPreviewFactory.BuildSensorFaultIssueType(fault);
            detailPreview.Add(DetailPreviewFactory.BuildDetailPreview(
                fileName,
                relativePath,
                location,
                sensorFaultIssueType,
                sensorFaultIssueType,
                "中",
                "",
                date: reportDate));
        }

        var anomalyTypes = IssueSummary.BuildFileAnomalyTypes(anomalyTypeDetails);
        if (sensorFaults.Count > 0)
        {
            var sensorTypes = string.Join("; ", sensorFaults.Select(DetailPreviewFactory.BuildSensorFaultSummaryType));
            anomalyTypes = string.IsNullOrWhiteSpace(anomalyTypes)
                ? sensorTypes
                : $"{anomalyTypes}; {sensorTypes}";
        }

        if (matchedTimeHeader && detailPreview.Count > 0)
        {
            var day = PhaseDay.Capture(rowAnalyses.Select(row => (row.Time, row.ReportValues)), config);
            foreach (var detail in detailPreview) detail.PhaseDay = day;
        }

        observe = evidence => evidence.Observe(relativePath, reportDate, profile,
            rowAnalyses.Select(row => (matchedTimeHeader ? row.Time : "", row.ReportValues)),
            detailPreview, measurements.Select(c => c.Name).ToArray());

        var parityTrace = trace?.Complete(anomalyTypeDetails, anomalyTypes);

        return detailPreview.Count > 0
            ? NativeFileAnalysis.Anomaly(
                fileName,
                detailPreview.Count,
                anomalyTypes,
                sensorMissing,
                sensorStatus,
                detailPreview,
                parityTrace)
            : NativeFileAnalysis.Normal(fileName, sensorMissing, sensorStatus, parityTrace) with
            {
                Incomplete = offlineInvalidCounts.Values.Any(count => count > 0)
            };
    }

    private static void CopyValues(Dictionary<string, double> source, Dictionary<string, double> target)
    {
        foreach (var (name, value) in source) target.Add(name, value);
    }
}
