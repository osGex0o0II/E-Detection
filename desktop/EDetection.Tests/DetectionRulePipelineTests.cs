using EDetection.NativeCore.Detection;

namespace EDetection.Tests;

public sealed class DetectionRulePipelineTests
{
    [Fact]
    public void VoltageAllOffSuppressesEveryVoltageIssue()
    {
        var context = Row(
            voltage: new Dictionary<string, double>
            {
                ["Uab"] = 0.4,
                ["Ubc"] = 0.5,
                ["Uca"] = 0.6,
            },
            voltageColumnCount: 3);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, new DetectionRuleOptions());

        Assert.Empty(issues);
    }

    [Fact]
    public void VoltagePtAnomalyUsesDetailedPhaseText()
    {
        var context = Row(
            voltage: new Dictionary<string, double>
            {
                ["Uab"] = 220,
                ["Ubc"] = 221,
                ["Uca"] = 400,
            },
            voltageColumnCount: 3);
        var options = new DetectionRuleOptions(DetailOutputEnabled: true);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Contains("C相电压疑似PT接线异常(偏差81.0%)", issues);
    }

    [Fact]
    public void VoltageImbalanceIsReportedOnceWithoutDetail()
    {
        var context = Row(
            voltage: new Dictionary<string, double>
            {
                ["Uab"] = 360,
                ["Ubc"] = 400,
                ["Uca"] = 380,
            },
            voltageColumnCount: 3);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, new DetectionRuleOptions());

        Assert.Equal(["相电压不平衡"], issues);
    }

    [Fact]
    public void VoltageDetailEmitsImbalanceForEachDeviatingPhase()
    {
        var context = Row(
            voltage: new Dictionary<string, double>
            {
                ["Uab"] = 360,
                ["Ubc"] = 400,
                ["Uca"] = 380,
            },
            voltageColumnCount: 3);
        var options = new DetectionRuleOptions(DetailOutputEnabled: true);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Equal(
            ["A相电压电压不平衡:360.0:偏差0.053", "B相电压电压不平衡:400.0:偏差0.053"],
            issues);
    }

    [Fact]
    public void VoltageDetailEmitsOneIssuePerOutOfRangePhase()
    {
        var context = Row(
            voltage: new Dictionary<string, double>
            {
                ["Uab"] = 300,
                ["Ubc"] = 300,
                ["Uca"] = 300,
            },
            voltageColumnCount: 3);
        var options = new DetectionRuleOptions(DetailOutputEnabled: true);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Equal(
            ["A相电压过低", "B相电压过低", "C相电压过低"],
            issues);
    }

    [Fact]
    public void CurrentOverloadPreservesMultiplicityWithoutDetail()
    {
        var context = Row(
            current: new Dictionary<string, double>
            {
                ["Ia"] = 1100,
                ["Ib"] = 1200,
                ["Ic"] = 100,
            });

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, new DetectionRuleOptions());

        Assert.Equal(["电流过大", "电流过大"], issues);
    }

    [Fact]
    public void CurrentUnbalanceRequiresEnabledFlag()
    {
        var context = Row(
            current: new Dictionary<string, double>
            {
                ["Ia"] = 10,
                ["Ib"] = 20,
                ["Ic"] = 30,
            });
        var options = new DetectionRuleOptions(CurrentUnbalanceEnabled: true);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Contains("电流不平衡", issues);
    }

    [Fact]
    public void NegativePowerAloneDoesNotDiagnoseCtPolarity()
    {
        var context = Row(
            current: new Dictionary<string, double> { ["Ia"] = 10 },
            activePower: new Dictionary<string, double> { ["有功功率"] = -5 });

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, new DetectionRuleOptions());

        Assert.Contains("反向有功功率", issues);
        Assert.DoesNotContain("CT极性异常", issues);
    }

    [Fact]
    public void ActivePowerBelowConfiguredMinimumIsReported()
    {
        var context = Row(
            current: new Dictionary<string, double> { ["Ia"] = 10 },
            activePower: new Dictionary<string, double> { ["有功功率"] = 5 });
        var options = new DetectionRuleOptions(ActivePowerMinThreshold: 10);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Contains("有功功率异常", issues);
    }

    [Fact]
    public void PowerFactorRuleRequiresEnabledFlag()
    {
        var context = Row(
            current: new Dictionary<string, double> { ["Ia"] = 10 },
            powerFactor: new Dictionary<string, double> { ["功率因数"] = 0.8 });
        var options = new DetectionRuleOptions(PowerFactorEnabled: true);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Contains("功率因数过低", issues);
    }

    [Fact]
    public void TemperatureDetailEmitsOneIssuePerOutOfRangeSensor()
    {
        var context = Row(
            temperature: new Dictionary<string, double>
            {
                ["T1"] = 80,
                ["T2"] = -1,
            });
        var options = new DetectionRuleOptions(DetailOutputEnabled: true);

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, options);

        Assert.Equal(["T1过高", "T2过低"], issues);
    }

    [Fact]
    public void TemperatureWithoutDetailPreservesOneIssuePerSensor()
    {
        var context = Row(
            temperature: new Dictionary<string, double>
            {
                ["T1"] = 80,
                ["T2"] = -1,
            });

        var issues = DetectionRowRulePipeline.Default.Evaluate(context, new DetectionRuleOptions());

        Assert.Equal(["温度异常", "温度异常"], issues);
    }

    [Fact]
    public void FreezeDetectorMarksConstantCoreRows()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => new FreezeDetectionRow(
                new Dictionary<string, double>
                {
                    ["Uab"] = 380,
                    ["Ubc"] = 380,
                    ["Uca"] = 380,
                    ["Ia"] = 10,
                    ["Ib"] = 10,
                    ["Ic"] = 10,
                    ["有功功率"] = 5,
                },
                new Dictionary<string, double>()))
            .ToList();

        var result = FreezeRowDetector.Detect(rows, new DetectionRuleOptions(), CancellationToken.None);

        Assert.Equal(3, result.Count);
        Assert.Empty(result[0]);
        Assert.Empty(result[1]);
        Assert.Contains("数据冻结", result[2]);
        // Freeze wins: the voltage columns are also flat, but the row must not
        // carry both 数据冻结 and 数据恒定.
        Assert.DoesNotContain("数据恒定", result[2]);
    }

    [Fact]
    public void FreezeDetectorSuppressesStandbyRows()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => new FreezeDetectionRow(
                new Dictionary<string, double>
                {
                    ["Uab"] = 380,
                    ["Ubc"] = 380,
                    ["Uca"] = 380,
                    ["Ia"] = 0,
                    ["Ib"] = 0,
                    ["Ic"] = 0,
                    ["有功功率"] = 0,
                },
                new Dictionary<string, double>()))
            .ToList();

        var result = FreezeRowDetector.Detect(rows, new DetectionRuleOptions(), CancellationToken.None);

        Assert.All(result, Assert.Empty);
    }

    [Fact]
    public void FreezeDetectorMarksConstantAuxiliaryRowsWhenScopeIncludesAuxiliary()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => new FreezeDetectionRow(
                new Dictionary<string, double>(),
                new Dictionary<string, double> { ["无功功率"] = 5 }))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeAuxiliary),
            CancellationToken.None);

        Assert.Contains("数据恒定", result[2]);
    }

    [Fact]
    public void FreezeDetectorDefaultScopeIgnoresAuxiliaryOnlyConstants()
    {
        // The default moved from the old auxiliary-only behaviour to voltage,
        // so an auxiliary-only flat column must not report until scope 2/3 is
        // selected explicitly.
        var rows = Enumerable.Range(0, 3)
            .Select(_ => new FreezeDetectionRow(
                new Dictionary<string, double>(),
                new Dictionary<string, double> { ["无功功率"] = 5 }))
            .ToList();

        var result = FreezeRowDetector.Detect(rows, new DetectionRuleOptions(), CancellationToken.None);

        Assert.All(result, Assert.Empty);
    }

    [Fact]
    public void FreezeDetectorVoltageConstantRequiresAllThreeLineVoltages()
    {
        var oneLine = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)],
                null,
                [("Uab", 380)]))
            .ToList();
        var twoLines = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)],
                null,
                [("Uab", 380), ("Ubc", 380)]))
            .ToList();
        var threeLines = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)],
                null,
                [("Uab", 380), ("Ubc", 380), ("Uca", 380)]))
            .ToList();

        var oneLineResult = FreezeRowDetector.Detect(
            oneLine,
            new DetectionRuleOptions(),
            CancellationToken.None);
        var twoLineResult = FreezeRowDetector.Detect(
            twoLines,
            new DetectionRuleOptions(),
            CancellationToken.None);
        var threeLineResult = FreezeRowDetector.Detect(
            threeLines,
            new DetectionRuleOptions(),
            CancellationToken.None);

        Assert.DoesNotContain("数据恒定", oneLineResult[2]);
        Assert.DoesNotContain("数据恒定", twoLineResult[2]);
        Assert.Contains("数据恒定", threeLineResult[2]);
        Assert.Contains("数据冻结", oneLineResult[2]);
        Assert.Contains("数据冻结", twoLineResult[2]);
    }

    [Fact]
    public void FreezeDetectorIgnoresPhaseVoltageAliasesForTheLineVoltageScope()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 220), ("Ubc", 220), ("Uca", 220), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)],
                null,
                [("Ua", 220), ("Ub", 220), ("Uc", 220)]))
            .ToList();

        var result = FreezeRowDetector.Detect(rows, new DetectionRuleOptions(), CancellationToken.None);

        Assert.DoesNotContain("数据恒定", result[2]);
    }

    [Theory]
    [InlineData(FreezeRowDetector.ConstantScopeDisabled, false)]
    [InlineData(FreezeRowDetector.ConstantScopeVoltage, true)]
    [InlineData(FreezeRowDetector.ConstantScopeAuxiliary, false)]
    [InlineData(FreezeRowDetector.ConstantScopeAll, true)]
    public void FreezeDetectorConstantScopeSelectsVoltageColumns(int scope, bool expected)
    {
        var rows = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: scope),
            CancellationToken.None);

        Assert.Equal(expected, result[2].Contains("数据恒定", StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(FreezeRowDetector.ConstantScopeDisabled, false)]
    [InlineData(FreezeRowDetector.ConstantScopeVoltage, false)]
    [InlineData(FreezeRowDetector.ConstantScopeAuxiliary, true)]
    [InlineData(FreezeRowDetector.ConstantScopeAll, true)]
    public void FreezeDetectorConstantScopeSelectsAuxiliaryColumns(int scope, bool expected)
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => FreezeRow(
                [],
                [("无功功率", 5)]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: scope),
            CancellationToken.None);

        Assert.Equal(expected, result[2].Contains("数据恒定", StringComparer.Ordinal));
    }

    [Fact]
    public void FreezeDetectorTwoFlatAuxiliaryColumnsProduceASingleLabel()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => FreezeRow(
                [],
                [("无功功率", 5), ("功率因数", 0.9)]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeAll),
            CancellationToken.None);

        Assert.Equal(["数据恒定"], result[2]);
    }

    [Fact]
    public void FreezeDetectorVoltageConstantSuppressesStandbyRows()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => FreezeRow(
                [
                    ("Uab", 380),
                    ("Ubc", 380),
                    ("Uca", 380),
                    ("Ia", 0),
                    ("Ib", 0),
                    ("Ic", 0),
                ]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeVoltage),
            CancellationToken.None);

        Assert.All(result, Assert.Empty);
    }

    [Fact]
    public void FreezeDetectorAllZeroVoltageColumnsAreSkipped()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => FreezeRow([("Uab", 0), ("Ubc", 0), ("Uca", 0)]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeAll),
            CancellationToken.None);

        Assert.All(result, Assert.Empty);
    }

    [Fact]
    public void FreezeDetectorMissingSampleBreaksTheConstantWindow()
    {
        var rows = new List<FreezeDetectionRow>
        {
            FreezeRow([("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10), ("Ib", 11), ("Ic", 12)]),
            FreezeRow([("Ubc", 380), ("Uca", 380), ("Ia", 11), ("Ib", 12), ("Ic", 13)]),
            FreezeRow([("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 12), ("Ib", 13), ("Ic", 14)]),
            FreezeRow([("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 13), ("Ib", 14), ("Ic", 15)]),
            FreezeRow([("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 14), ("Ib", 15), ("Ic", 16)]),
        };

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeVoltage),
            CancellationToken.None);

        // Windows containing the missing Uab sample are not constant; the
        // first fully observed three-row window starts at row index 2.
        Assert.DoesNotContain("数据恒定", result[2]);
        Assert.DoesNotContain("数据恒定", result[3]);
        Assert.Contains("数据恒定", result[4]);
    }

    [Fact]
    public void FreezeDetectorNeedsTheFullFlatWindow()
    {
        var twoRows = Enumerable.Range(0, 2)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)]))
            .ToList();
        var threeRows = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)]))
            .ToList();

        var twoRowResult = FreezeRowDetector.Detect(
            twoRows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeVoltage),
            CancellationToken.None);
        var threeRowResult = FreezeRowDetector.Detect(
            threeRows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeVoltage),
            CancellationToken.None);

        Assert.DoesNotContain("数据恒定", twoRowResult[1]);
        Assert.Contains("数据恒定", threeRowResult[2]);
    }

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(1.0, false)]
    public void FreezeDetectorConstantThresholdIsExclusive(
        double difference,
        bool expected)
    {
        var rows = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [
                    ("Uab", 380 + (difference * index)),
                    ("Ubc", 380 + (difference * index)),
                    ("Uca", 380 + (difference * index)),
                    ("Ia", 10 + index),
                    ("Ib", 11 + index),
                    ("Ic", 12 + index),
                ]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(
                FreezeConstantScope: FreezeRowDetector.ConstantScopeVoltage,
                FreezeStdThreshold: 1.0),
            CancellationToken.None);

        Assert.Equal(expected, result[2].Contains("数据恒定", StringComparer.Ordinal));
    }

    [Fact]
    public void FreezeDetectorFreezeWinsWithoutDoubleLabelling()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(_ => FreezeRow(
                [
                    ("Uab", 380),
                    ("Ubc", 380),
                    ("Uca", 380),
                    ("Ia", 10),
                    ("Ib", 10),
                    ("Ic", 10),
                    ("有功功率", 5),
                ],
                [("无功功率", 6)]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeAll),
            CancellationToken.None);

        Assert.Equal(["数据冻结"], result[2]);
    }

    [Fact]
    public void FreezeDetectorNormalizesInvalidConstantScopeToVoltage()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)]))
            .ToList();

        var result = FreezeRowDetector.Detect(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: 99),
            CancellationToken.None);

        Assert.Contains("数据恒定", result[2]);
        Assert.Equal(FreezeRowDetector.ConstantScopeVoltage, FreezeRowDetector.NormalizeConstantScope(99));
    }

    [Fact]
    public void FreezeDetectorExposesConstantScopeColumnsForReports()
    {
        Assert.Empty(FreezeRowDetector.ConstantScopeColumns(FreezeRowDetector.ConstantScopeDisabled));
        Assert.Equal(
            ["Uab", "Ubc", "Uca"],
            FreezeRowDetector.ConstantScopeColumns(FreezeRowDetector.ConstantScopeVoltage));
        Assert.Equal(
            ["无功功率", "功率因数"],
            FreezeRowDetector.ConstantScopeColumns(FreezeRowDetector.ConstantScopeAuxiliary));
        Assert.Equal(
            ["Uab", "Ubc", "Uca", "无功功率", "功率因数"],
            FreezeRowDetector.ConstantScopeColumns(FreezeRowDetector.ConstantScopeAll));
        Assert.Contains(
            "无功功率",
            FreezeRowDetector.ConstantScopeMeasurementText(FreezeRowDetector.ConstantScopeAuxiliary),
            StringComparison.Ordinal);
        Assert.True(FreezeRowDetector.ConstantScopeIncludesColumn(
            FreezeRowDetector.ConstantScopeVoltage,
            "Uab"));
        Assert.False(FreezeRowDetector.ConstantScopeIncludesColumn(
            FreezeRowDetector.ConstantScopeVoltage,
            "无功功率"));
        Assert.True(FreezeRowDetector.ConstantScopeIncludesColumn(
            FreezeRowDetector.ConstantScopeAll,
            "功率因数"));
    }

    [Fact]
    public void FreezeDetectorDetailedResultExposesTheActualConstColumns()
    {
        var rows = Enumerable.Range(0, 3)
            .Select(index => FreezeRow(
                [("Uab", 380), ("Ubc", 380), ("Uca", 380), ("Ia", 10 + index), ("Ib", 11 + index), ("Ic", 12 + index)],
                [("无功功率", 5), ("功率因数", 0.9)]))
            .ToList();

        var voltageOnly = FreezeRowDetector.DetectDetailed(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeVoltage),
            CancellationToken.None)[2];
        var all = FreezeRowDetector.DetectDetailed(
            rows,
            new DetectionRuleOptions(FreezeConstantScope: FreezeRowDetector.ConstantScopeAll),
            CancellationToken.None)[2];

        Assert.True(voltageOnly.VoltageConstant);
        Assert.Equal(["Uab", "Ubc", "Uca"], voltageOnly.ConstantColumns);
        Assert.True(all.VoltageConstant);
        Assert.Equal(
            ["Uab", "Ubc", "Uca", "无功功率", "功率因数"],
            all.ConstantColumns);
    }

    private static FreezeDetectionRow FreezeRow(
        (string Key, double Value)[] core,
        (string Key, double Value)[]? auxiliary = null,
        (string Key, double Value)[]? lineVoltage = null) =>
        new(
            core.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            (auxiliary ?? [])
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            lineVoltage?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));

    private static DetectionRowContext Row(
        IReadOnlyDictionary<string, double>? voltage = null,
        IReadOnlyDictionary<string, double>? current = null,
        IReadOnlyDictionary<string, double>? activePower = null,
        IReadOnlyDictionary<string, double>? powerFactor = null,
        IReadOnlyDictionary<string, double>? temperature = null,
        int? voltageColumnCount = null) =>
        new(
            voltage ?? new Dictionary<string, double>(),
            current ?? new Dictionary<string, double>(),
            activePower ?? new Dictionary<string, double>(),
            powerFactor ?? new Dictionary<string, double>(),
            temperature ?? new Dictionary<string, double>(),
            voltageColumnCount ?? voltage?.Count ?? 0);
}
