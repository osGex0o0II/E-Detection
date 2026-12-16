using System.Globalization;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private static IReadOnlyList<IReadOnlyList<object?>> BuildSensorRows(
        IReadOnlyList<NativeSensorStatusRow> sensorRows,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "来源文件", "建筑", "相对路径", "变压器", "是否离线", "传感器故障", "读数缺失或全零", "状态", "原因" },
        };
        foreach (var row in sensorRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var building = LocationDisplayFormatter.FormatBusinessLocation(
                row.SourceFile,
                row.RelativePath,
                row.Building,
                row.Transformer);
            rows.Add(new object?[]
            {
                row.SourceFile,
                string.IsNullOrWhiteSpace(building) ? "根目录" : building,
                row.RelativePath,
                row.Transformer,
                row.IsOffline ? "是" : "否",
                string.Join("；", row.SensorFaults),
                string.Join("；", row.SensorMissing),
                row.Status,
                row.Reason,
            });
        }

        return rows;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildConfigRows(
        NativeDetectionConfig config,
        DetectionBackendEvent summary,
        string generatedAt)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "配置项", "值" },
            new object?[] { "backend_mode", "native" },
            new object?[] { "report_backend", nameof(NativeDetectionBackendService) },
            new object?[] { "V_MIN_THRESHOLD", config.VoltageMinThreshold },
            new object?[] { "V_MAX_THRESHOLD", config.VoltageMaxThreshold },
            new object?[] { "V_IMBALANCE_THRESHOLD", config.VoltageImbalanceThreshold },
            new object?[] { "I_MAX_THRESHOLD", config.CurrentMaxThreshold },
            new object?[] { "I_UNBALANCE_MAX_THRESHOLD", config.CurrentUnbalanceMaxThreshold },
            new object?[] { "I_MIN_ACTIVE_THRESHOLD", config.CurrentActiveMinThreshold },
            new object?[] { "P_ACTIVE_MIN_THRESHOLD", config.ActivePowerMinThreshold },
            new object?[] { "PF_MIN_THRESHOLD", config.PowerFactorMinThreshold },
            new object?[] { "T_MIN_THRESHOLD", config.TemperatureMinThreshold },
            new object?[] { "T_MAX_THRESHOLD", config.TemperatureMaxThreshold },
            new object?[] { "current_overload", config.CurrentOverloadEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "current_unbalance", config.CurrentUnbalanceEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "power_factor", config.PowerFactorEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "detail_output", config.DetailOutputEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "FREEZE_COUNT_THRESHOLD", config.FreezeCountThreshold },
            new object?[] { "FREEZE_STD_THRESHOLD", config.FreezeStdThreshold },
            new object?[] { "FREEZE_CONSTANT_SCOPE", config.FreezeConstantScope },
            Array.Empty<object?>(),
            new object?[] { "运行信息", "值" },
            new object?[] { "input_dir", LocationDisplayFormatter.FormatRoot(summary.InputDirectory) },
            new object?[] { "output_dir", LocationDisplayFormatter.FormatRoot(summary.OutputDirectory) },
            new object?[] { "total_files", summary.TotalFiles },
            new object?[] { "processed_files", summary.ProcessedFiles },
            new object?[] { "normal_files", summary.NormalFiles },
            new object?[] { "anomaly_files", summary.AnomalyFiles },
            new object?[] { "anomaly_records", summary.AnomalyRecords },
            new object?[] { "skipped_files", summary.SkippedFiles },
            new object?[] { "generated_at", generatedAt },
        };
        return rows;
    }

}
