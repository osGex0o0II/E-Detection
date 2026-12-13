using System.Globalization;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private static NativeReportResult WriteNativeExcelReport(
        ReportRunContext context,
        IReadOnlyList<NativeReportFileRow> reportFiles,
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var report = ProfessionalReportComposer.Compose(
            context,
            reportFiles,
            details,
            cancellationToken);
        if (report.DailyRows.Count == 0)
        {
            throw new InvalidDataException("没有可写入的设备日检行。");
        }

        ProfessionalExcelReportWriter.Write(context.ReportPath, report, cancellationToken);
        return new NativeReportResult(
            context.ReportPath,
            report.ReportNumber,
            report.DeviceCount,
            report.DeviceDayCount,
            report.AbnormalDeviceCount,
            report.DetailCount,
            report.OverallConclusion);
    }

    private static string GetUniqueReportPath(string outputRoot, DateTime timestamp)
    {
        var stamp = timestamp.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(outputRoot, $"电气异常报告_{stamp}.xlsx");
        if (!File.Exists(path))
        {
            return path;
        }

        for (var index = 1; index < 100; index++)
        {
            var candidate = Path.Combine(outputRoot, $"电气异常报告_{stamp}_{index}.xlsx");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(outputRoot, $"电气异常报告_{stamp}_{Guid.NewGuid():N}.xlsx");
    }

    private static string BuildReportNumber(DateTime timestamp) =>
        $"EDR-{timestamp.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";

    private sealed record NativeReportResult(
        string ReportPath,
        string ReportNumber,
        int DeviceCount,
        int DeviceDayCount,
        int AbnormalDeviceCount,
        int DetailCount,
        string OverallConclusion);
}
