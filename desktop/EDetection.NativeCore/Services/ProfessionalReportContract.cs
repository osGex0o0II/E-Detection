namespace EDetection.NativeCore.Services;

/// <summary>
/// Dataset contract shared by the writer, the archive validator and tests.
/// Table order and headers are part of the published workbook contract.
/// </summary>
public static class ProfessionalReportContract
{
    public const string SummarySheet = "报告摘要";
    public const string DailySheet = "设备日检";
    public const string DetailSheet = "异常明细";
    public const string DeviceSheet = "设备汇总";
    public const string RunSheet = "运行数据";
    public const string NotesSheet = "检测说明";

    public static readonly string[] SheetNames =
    [
        SummarySheet,
        DailySheet,
        DetailSheet,
        DeviceSheet,
        RunSheet,
        NotesSheet,
    ];

    public static readonly string[] DailyHeaders =
    [
        "设备",
        "日期",
        "结论",
        "异常摘要",
        "设备标识",
        "业务位置",
        "最高等级",
        "异常项数",
        "异常时间范围",
        "数据质量",
        "关键指标",
        "来源文件",
    ];

    public static readonly string[] DetailHeaders =
    [
        "等级",
        "设备",
        "时间",
        "异常",
        "异常值",
        "建议",
        "设备标识",
        "业务位置",
        "问题类型",
        "详情",
        "实际值",
        "阈值下限",
        "阈值上限",
        "单位",
        "判定依据",
        "来源文件",
        "源行号",
    ];

    public static readonly string[] DeviceHeaders =
    [
        "位置",
        "设备标识",
        "名称",
        "状态",
        "设备日数",
        "异常/正常日数",
        "异常记录数",
        "主要异常类型",
        "最高等级",
        "首末异常时间",
        "P1/P2/P3",
        "来源",
        "建议",
    ];

    public static readonly string[] RunHeaders =
    [
        "设备",
        "日期",
        "指标",
        "单位",
        "最小值",
        "平均值",
        "最大值",
        "样本数",
        "无效数",
        "缺失数",
        "阈值下限",
        "阈值上限",
        "超限数",
        "判定",
        "来源文件",
    ];

    public static readonly string[] NotesHeaders = ["项目", "内容"];

    public const int SummaryColumnCount = 2;
    public const int DailyColumnCount = 12;
    public const int DetailColumnCount = 17;
    public const int DeviceColumnCount = 13;
    public const int RunColumnCount = 15;
    public const int NotesColumnCount = 2;

    public const int DateNumberFormatId = 164;
    public const string DateNumberFormatCode = "yyyy-mm-dd";

    public const int PrintedTitleSheetCount = 4;

    public static int ColumnCount(string sheetName) =>
        sheetName switch
        {
            SummarySheet => SummaryColumnCount,
            DailySheet => DailyColumnCount,
            DetailSheet => DetailColumnCount,
            DeviceSheet => DeviceColumnCount,
            RunSheet => RunColumnCount,
            NotesSheet => NotesColumnCount,
            _ => 0,
        };

    public static string LastColumnName(string sheetName) =>
        sheetName switch
        {
            SummarySheet => "B",
            DailySheet => "L",
            DetailSheet => "Q",
            DeviceSheet => "M",
            RunSheet => "O",
            NotesSheet => "B",
            _ => "A",
        };
}
