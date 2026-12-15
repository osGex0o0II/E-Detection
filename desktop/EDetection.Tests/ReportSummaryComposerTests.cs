using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Models;

namespace EDetection.Tests;

public sealed class ReportSummaryComposerTests
{
    private readonly ReportSummaryComposer _composer = new();

    [Fact]
    public void BuildCompletionSummaryText_NoAnomalies_IncludesNormalConclusion()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            TotalFiles = 2,
            ProcessedSummary = "2",
            AnomalyFiles = 0,
            AnomalyRecords = 0,
            ReportDeviceCount = 0,
            RunElapsedText = "3秒",
            ReportPath = "",
        });

        Assert.Contains("E-Detection 检测汇报（2026-11-16，0-23时）", text);
        Assert.Contains("简要结论：本次未见明显电气故障数据。", text);
        Assert.Contains("本时段未见明显电气异常记录，数据整体正常。", text);
        Assert.Contains("报告未生成", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_OfflineIssue_DescribesDeviceAndReport()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "A",
                    Transformer = "T1",
                    IssueType = "设备离线",
                    IssueDetail = "通信中断",
                    IssueValue = "-1.0",
                },
            ],
            HighRiskDevices =
            [
                new ReportDeviceSummary
                {
                    Building = "A",
                    Transformer = "T1",
                    MainIssueTypes = "设备离线",
                },
            ],
            TopIssueTypes =
            [
                new ReportIssueType
                {
                    Name = "设备离线",
                    Count = 1,
                },
            ],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
            ReportPath = @"D:\out\report.xlsx",
        });

        Assert.Contains("E-Detection 检测汇报（2026-11-16，0-23时）", text);
        Assert.Contains("简要结论：本次主要发现A（T1）共 1 台设备通信/采集疑似中断。", text);
        Assert.Contains("A（T1）共 1 台设备全天通信/采集疑似中断", text);
        Assert.Contains("检测概况：完成 1 份文件，异常文件 1 个，异常记录 1 条，涉及设备 1 台，耗时 5秒，报告已生成：report.xlsx。", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_RootBuildingUsesTheRawDeviceId()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "根目录",
                    Transformer = "1TM4",
                    IssueType = "设备离线",
                    IssueDetail = "通信中断",
                    IssueValue = "-1.0",
                },
            ],
            HighRiskDevices =
            [
                new ReportDeviceSummary
                {
                    Building = "根目录",
                    Transformer = "1TM4",
                    MainIssueTypes = "设备离线",
                },
            ],
            TopIssueTypes = [new ReportIssueType { Name = "设备离线", Count = 1 }],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
        });

        Assert.Contains("1TM4 共 1 台设备", text);
        Assert.DoesNotContain("根目录", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_NoAnomaliesWithSensorStatus_ReportsSensorCounts()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyRecords = 0,
            SensorOfflineDevices = 2,
            SensorFaultRows = 1,
            RunElapsedText = "1秒",
        });

        Assert.Contains("本时段未见明显电气异常记录。传感器状态存在离线记录 2 条、故障 1 条", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_VoltagePlusConstantKeepsBothSections()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "A",
                    Transformer = "T1",
                    IssueType = "电压异常; 数据恒定",
                    IssueDetail = "电压异常: 电压异常 | 数据恒定",
                    RecommendedAction = "检查接线",
                },
            ],
            HighRiskDevices =
            [
                new ReportDeviceSummary
                {
                    Building = "A",
                    Transformer = "T1",
                    MainIssueTypes = "电压异常; 数据恒定",
                },
            ],
            TopIssueTypes = [new ReportIssueType { Name = "电压异常", Count = 1 }],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
        });

        Assert.Contains("PT/电压采样异常", text);
        Assert.Contains("数据恒定/冻结", text);
        Assert.Contains("数据长时间恒定", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_ConstantClassificationIgnoresRecommendedAction()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "A",
                    Transformer = "T1",
                    IssueType = "电压异常",
                    IssueDetail = "电压异常",
                    RecommendedAction = "数据恒定，请检查采集链路",
                },
            ],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
        });

        Assert.Contains("PT/电压采样异常", text);
        Assert.DoesNotContain("数据恒定/冻结", text);
        Assert.DoesNotContain("数据长时间恒定", text);
    }

    [Theory]
    [InlineData("-10.0")]
    [InlineData("-1.0")]
    public void BuildCompletionSummaryText_NegativeTemperatureValueIsNotOffline(string value)
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "A",
                    Transformer = "T1",
                    IssueType = "温度异常",
                    IssueDetail = $"温度异常: A相温度{value}",
                    IssueValue = $"A相温度={value}",
                },
            ],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
        });

        Assert.DoesNotContain("通信/采集疑似中断", text);
        Assert.Contains("温度运行值需复核", text);
        Assert.Contains("温度运行值异常", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_ConstantMarkerSurvivesCompactTruncation()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "A",
                    Transformer = "T1",
                    IssueType = "电流过大; 电流不平衡; CT极性异常; +3类",
                    IssueDetail = "电流过大 | 电流不平衡 | CT极性异常",
                    SourceIssueTypes =
                    [
                        "电流过大",
                        "电流不平衡",
                        "CT极性异常",
                        "功率因数过低",
                        "温度异常",
                        "数据恒定",
                    ],
                },
            ],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
        });

        Assert.Contains("数据恒定/冻结", text);
        Assert.Contains("数据长时间恒定", text);
        Assert.DoesNotContain("+3类", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_DeviceScopeUsesFullIdentityForTopLevelLocations()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "根目录",
                    RelativePath = "数据中心1TM4变压器运行日报_2026_12_12.csv",
                    SourceFile = "数据中心1TM4变压器运行日报_2026_12_12.csv",
                    Transformer = "1TM4",
                    IssueType = "设备离线",
                    IssueDetail = "通信中断",
                    IssueValue = "-1.0",
                },
                new ReportDetailPreview
                {
                    Building = "根目录",
                    RelativePath = "综合楼1TM4变压器运行日报_2026_12_12.csv",
                    SourceFile = "综合楼1TM4变压器运行日报_2026_12_12.csv",
                    Transformer = "1TM4",
                    IssueType = "设备离线",
                    IssueDetail = "通信中断",
                    IssueValue = "-1.0",
                },
            ],
            TotalFiles = 2,
            ProcessedSummary = "2",
            AnomalyFiles = 2,
            AnomalyRecords = 2,
            ReportDeviceCount = 2,
            RunElapsedText = "5秒",
        });

        Assert.Contains("数据中心（1TM4）", text);
        Assert.Contains("综合楼（1TM4）", text);
        Assert.Contains("共 2 台设备", text);
        Assert.DoesNotContain("共 1 台设备", text);
    }

    [Fact]
    public void BuildCompletionSummaryText_PlusClassPseudoTypeIsNotAnIssueCategory()
    {
        var text = _composer.BuildCompletionSummaryText(new ReportSummaryContext
        {
            InputDirectory = @"D:\data\2026-11-16",
            DetailPreview =
            [
                new ReportDetailPreview
                {
                    Building = "A",
                    Transformer = "T1",
                    IssueType = "未归类异常; +2类",
                    IssueDetail = "未归类异常 | 其他",
                },
            ],
            TotalFiles = 1,
            ProcessedSummary = "1",
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            ReportDeviceCount = 1,
            RunElapsedText = "5秒",
        });

        Assert.DoesNotContain("+2类", text);
        Assert.Contains("未归类异常", text);
    }
}
