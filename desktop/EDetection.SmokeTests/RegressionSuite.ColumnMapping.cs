using System.Text;

internal static partial class RegressionSuite
{
    // A unit annotation must never be read as phase evidence.  Before the fix
    // the ampere unit in "B相电流(A)" matched the bare-letter fallback in the
    // Ia branch, so all three phases collapsed into one group and were averaged:
    // (1500+10+10)/3 = 506.7 < I_MAX_THRESHOLD, and a single-phase overload was
    // reported as a healthy device.
    private static async Task PhaseCurrentUnitSuffixAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("PhaseCurrentUnitSuffix");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "current.csv"),
                "时间,A相电流(A),B相电流(A),C相电流(A)\n0,1500,10,10\n",
                Encoding.UTF8);
            var (_, events) = await RunBackendAsync(root);
            var result = events.Single(e => e.EventName == "file_result");
            TestSupport.Equal(
                "anomaly",
                result.Status,
                "A 1500 A single-phase overload must be detected when headers carry the ampere unit.");
            TestSupport.True(
                result.AnomalyTypes?.Contains("电流", StringComparison.Ordinal) is true,
                "The overload must be reported as a current anomaly.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    // Ambient temperature is a different physical quantity from a winding
    // probe.  Before the fix "环境温度(°C)" matched the bare-letter C branch,
    // joined the C相温度 group and was averaged with the real probe:
    // (110+25)/2 = 67.5 < T_MAX_THRESHOLD, masking a 110 °C winding.
    private static async Task AmbientTemperatureIsNotPhaseTemperatureAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("AmbientTemperature");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "temperature.csv"),
                "时间,Uab,Ubc,Uca,C相温度,环境温度(°C)\n0,380,380,380,110,25\n",
                Encoding.UTF8);
            var (_, events) = await RunBackendAsync(root);
            var result = events.Single(e => e.EventName == "file_result");
            TestSupport.Equal(
                "anomaly",
                result.Status,
                "A 110 C winding must stay detected when an ambient column is present.");
            TestSupport.True(
                result.AnomalyTypes?.Contains("温度", StringComparison.Ordinal) is true,
                "The overheating must be reported as a temperature anomaly.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    // Two different source headers that resolve to one measurement cannot be
    // told apart.  Averaging them fabricates a reading no sensor produced, so
    // the file must be skipped and reported rather than silently analysed.
    private static async Task AmbiguousAliasColumnsAreSkippedAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("AmbiguousAliasColumns");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "alias.csv"),
                "time,Uab,A相电压,Ubc,Uca\n0,-1,420,400,400\n",
                Encoding.UTF8);
            var (_, events) = await RunBackendAsync(root);
            var result = events.Single(e => e.EventName == "file_result");
            TestSupport.True(
                result.Status is not "normal",
                "A file with colliding column aliases must not be certified normal.");
            TestSupport.True(
                result.Message?.Contains("列名歧义", StringComparison.Ordinal) is true,
                "The skip reason must name the ambiguous columns.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    // The statistics-footer heuristic ran against column 0 whenever no header
    // named a time column, and matched on a substring.  A measuring point
    // called "MIN-01柜" therefore truncated the file to EOF - every remaining
    // row was discarded and the file was reported 正常.
    private static async Task StatisticsLabelInPointNameKeepsRowsAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("StatisticsLabelInPointName");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "points.csv"),
                "点名,Uab,Ubc,Uca\nMIN-01柜,300,380,380\nTM-02柜,300,380,380\nTM-03柜,300,380,380\n",
                Encoding.UTF8);
            var (_, events) = await RunBackendAsync(root);
            var result = events.Single(e => e.EventName == "file_result");
            TestSupport.Equal(
                "anomaly",
                result.Status,
                "Undervoltage must stay detected when a point name contains 'MIN'.");
            TestSupport.True(
                result.AnomalyCount >= 3,
                $"Every row must be analysed, not truncated. AnomalyCount={result.AnomalyCount}");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    // Guards the fix above against over-correction: a real statistics footer
    // under a real time column must still be dropped, so its aggregate values
    // are never evaluated as telemetry.
    private static async Task StatisticsFooterRowIsDroppedAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("StatisticsFooterRow");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "footer.csv"),
                "time,Uab,Ubc,Uca\n0,380,380,380\n1,380,380,380\n最大值,999,999,999\n",
                Encoding.UTF8);
            var (_, events) = await RunBackendAsync(root);
            var result = events.Single(e => e.EventName == "file_result");
            TestSupport.Equal(
                "normal",
                result.Status,
                "A statistics footer must be dropped, not evaluated as a 999 V reading.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    // FREEZE_CONSTANT_SCOPE defaults to voltage.  A single flat voltage column
    // is enough for 数据恒定 (unlike 数据冻结, which needs two flat core
    // columns), the row must reach the detail preview even when nothing else
    // is wrong, and the old auxiliary-only behaviour now requires scope 2/3.
    private static async Task FreezeConstantVoltageScopeAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("FreezeConstantVoltageScope");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "constant.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n"
                + "0,380,380,380,10,11,12\n"
                + "1,380,380,380,11,12,13\n"
                + "2,380,380,380,12,13,14\n",
                Encoding.UTF8);

            var (_, defaultEvents) = await RunBackendAsync(root);
            var defaultResult = defaultEvents.Single(e => e.EventName == "file_result");
            TestSupport.Equal(
                "anomaly",
                defaultResult.Status,
                $"A flat voltage column must be reported with the default scope (1). Message={defaultResult.Message}; Types={defaultResult.AnomalyTypes}");
            TestSupport.True(
                defaultResult.AnomalyTypes?.Contains("数据恒定", StringComparison.Ordinal) is true,
                "The default voltage scope must report 数据恒定.");
            TestSupport.Equal(
                1,
                defaultResult.AnomalyCount,
                "Only the third row completes the three-sample flat window.");

            var summary = defaultEvents.Single(e => e.EventName == "report_summary");
            TestSupport.True(
                summary.DetailPreview?.Any(detail =>
                    detail.IssueType?.Contains("数据恒定", StringComparison.Ordinal) is true) is true,
                "A row with only 数据恒定 must still produce a detail preview.");

            var offPath = Path.Combine(root, "scope-off.json");
            File.WriteAllText(offPath, "{\"FREEZE_CONSTANT_SCOPE\": 0}", Encoding.UTF8);
            var (_, offEvents) = await RunBackendAsync(root, offPath);
            TestSupport.Equal(
                "normal",
                offEvents.Single(e => e.EventName == "file_result").Status,
                "Scope 0 must disable 数据恒定.");

            var auxiliaryOnlyPath = Path.Combine(root, "scope-aux.json");
            File.WriteAllText(auxiliaryOnlyPath, "{\"FREEZE_CONSTANT_SCOPE\": 2}", Encoding.UTF8);
            var (_, auxiliaryOnlyEvents) = await RunBackendAsync(root, auxiliaryOnlyPath);
            TestSupport.Equal(
                "normal",
                auxiliaryOnlyEvents.Single(e => e.EventName == "file_result").Status,
                "Scope 2 must not inspect voltage columns.");

            var allPath = Path.Combine(root, "scope-all.json");
            File.WriteAllText(allPath, "{\"FREEZE_CONSTANT_SCOPE\": 3}", Encoding.UTF8);
            var (_, allEvents) = await RunBackendAsync(root, allPath);
            TestSupport.Equal(
                "anomaly",
                allEvents.Single(e => e.EventName == "file_result").Status,
                "Scope 3 must include the voltage columns.");

            File.WriteAllText(
                Path.Combine(root, "constant.csv"),
                "time,Uab,Ubc,Uca,无功功率\n"
                + "0,320,380,381,5\n"
                + "1,320,381,380,5\n"
                + "2,320,382,382,5\n",
                Encoding.UTF8);
            var (_, auxiliaryEvents) = await RunBackendAsync(root, auxiliaryOnlyPath);
            TestSupport.True(
                auxiliaryEvents.Single(e => e.EventName == "file_result")
                    .AnomalyTypes?.Contains("数据恒定", StringComparison.Ordinal) is true,
                "Scope 2 must keep the old auxiliary 数据恒定 behaviour.");

            // Native load clamps out-of-range values to 0-3.  Scope 4 becomes
            // 3 (all, including the auxiliary column); scope -1 becomes 0.
            var clampedHighPath = Path.Combine(root, "scope-4.json");
            File.WriteAllText(clampedHighPath, "{\"FREEZE_CONSTANT_SCOPE\": 4}", Encoding.UTF8);
            var (_, clampedHighEvents) = await RunBackendAsync(root, clampedHighPath);
            TestSupport.True(
                clampedHighEvents.Single(e => e.EventName == "file_result")
                    .AnomalyTypes?.Contains("数据恒定", StringComparison.Ordinal) is true,
                "Native load must clamp scope 4 to 3 instead of falling back to voltage-only.");

            var clampedLowPath = Path.Combine(root, "scope-minus-one.json");
            File.WriteAllText(clampedLowPath, "{\"FREEZE_CONSTANT_SCOPE\": -1}", Encoding.UTF8);
            var (_, clampedLowEvents) = await RunBackendAsync(root, clampedLowPath);
            TestSupport.True(
                clampedLowEvents.Single(e => e.EventName == "file_result")
                    .AnomalyTypes?.Contains("数据恒定", StringComparison.Ordinal) is not true,
                "Native load must clamp scope -1 to 0 (off).");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }
}
