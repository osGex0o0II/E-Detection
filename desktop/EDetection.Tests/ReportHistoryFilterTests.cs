using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class ReportHistoryFilterTests
{
    [Fact]
    public void FilterCoversSearchAnomalyAndAvailabilityStates()
    {
        var root = Path.Combine(Path.GetTempPath(), $"EDetectionHistoryFilter-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var availableWithAnomalies = Path.Combine(root, "report-20260101.xlsx");
            var availableClean = Path.Combine(root, "report-20260102.xlsx");
            var missing = Path.Combine(root, "report-20260103.xlsx");
            File.WriteAllText(availableWithAnomalies, "");
            File.WriteAllText(availableClean, "");

            var reports = new List<RecentReport>
            {
                new()
                {
                    Path = availableWithAnomalies,
                    AnomalyRecords = 2,
                    AnomalyFiles = 1,
                    CreatedAt = "2026-01-01 01:01",
                },
                new()
                {
                    Path = availableClean,
                    CreatedAt = "2026-01-02 02:02",
                },
                new()
                {
                    Path = missing,
                    AnomalyRecords = 1,
                    AnomalyFiles = 1,
                    CreatedAt = "2026-01-03 03:03",
                },
            };
            var service = new ReportHistoryService();

            Assert.Single(service.Filter(reports, null, "20260102", 0).FilteredReports);
            Assert.Equal(2, service.Filter(reports, null, "", 1).FilteredReports.Count);
            Assert.Equal(2, service.Filter(reports, null, "", 2).FilteredReports.Count);
            Assert.Single(service.Filter(reports, null, "", 3).FilteredReports);
            Assert.Equal("report-20260103.xlsx", service.Filter(reports, null, "", 3).FilteredReports[0].FileName);
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch
            {
            }
        }
    }
}
