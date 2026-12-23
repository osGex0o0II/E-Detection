namespace EDetection.NativeCore.Services;

internal enum ReportCellRole { Default, High, Medium, Low, Affected }

// Tables are materialized independently. Role coordinates are zero-based and exclude the header.
internal sealed record ReportTable(
    Func<IReadOnlyList<IReadOnlyList<object?>>> Rows,
    Func<int, int, ReportCellRole>? Role = null);

internal sealed record ReportDocument(
    ReportTable Overview, ReportTable Details, ReportTable Devices,
    ReportTable Statistics, ReportTable Sensors, ReportTable Configuration, ReportTable? Feeders = null,
    ReportTable? Files = null, ReportTable? Status = null);
