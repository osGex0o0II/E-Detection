using System.Collections.ObjectModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Models;

namespace EDetection.Tests;

public sealed class ReportHistoryServiceTests
{
    [Fact]
    public void SameRunUpdatesKeepCreatedAtWhileNewRunSamePathStartsFresh()
    {
        var now = new DateTime(2026, 12, 15, 10, 0, 0);
        var service = new ReportHistoryService(() => now);
        var reports = new ObservableCollection<RecentReport>();
        const string path = @"D:\out\report.xlsx";

        var first = service.AddOrUpdate(
            reports,
            path,
            evt: null,
            Context(runId: "run-1", anomalyRecords: 1),
            limit: 20,
            selectedReport: null,
            out _);
        Assert.NotNull(first);
        Assert.Equal("2026-12-15 10:00", first.CreatedAt);
        Assert.Equal("2026-12-15 10:00:00", first.CompletedAt);

        now = new DateTime(2026, 12, 15, 10, 5, 0);
        var sameRun = service.AddOrUpdate(
            reports,
            path,
            evt: null,
            Context(
                runId: "run-1",
                anomalyRecords: 3,
                completedAtLocal: new DateTime(2026, 12, 15, 10, 5, 0)),
            limit: 20,
            selectedReport: first,
            out var cleared);
        Assert.NotNull(sameRun);
        Assert.Same(first, sameRun);
        Assert.True(cleared);
        Assert.Single(reports);
        Assert.Equal("2026-12-15 10:00", sameRun.CreatedAt);
        Assert.Equal("2026-12-15 10:05:00", sameRun.CompletedAt);
        Assert.Equal(3, sameRun.AnomalyRecords);

        now = new DateTime(2026, 12, 15, 11, 0, 0);
        var nextRun = service.AddOrUpdate(
            reports,
            path,
            evt: null,
            Context(runId: "run-2", anomalyRecords: 0, anomalyFiles: 0),
            limit: 20,
            selectedReport: sameRun,
            out _);
        Assert.NotNull(nextRun);
        Assert.NotSame(first, nextRun);
        Assert.Single(reports);
        Assert.Equal("run-2", nextRun.RunId);
        Assert.Equal("2026-12-15 11:00", nextRun.CreatedAt);
        Assert.Equal("2026-12-15 11:00:00", nextRun.CompletedAt);
        Assert.Equal(0, nextRun.AnomalyRecords);
        Assert.Equal(0, nextRun.AnomalyFiles);
    }

    private static RecentReportUpdateContext Context(
        string runId,
        int anomalyRecords = 1,
        int anomalyFiles = 1,
        DateTime? completedAtLocal = null) =>
        new(
            @"D:\in",
            @"D:\out",
            1,
            1,
            anomalyRecords,
            anomalyFiles,
            0,
            anomalyRecords > 0 ? 1 : 0,
            [],
            [],
            new ReportSensorOverview(),
            anomalyRecords,
            [],
            completedAtLocal,
            runId);
}
