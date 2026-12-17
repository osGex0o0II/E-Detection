using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EDetection.UiTests;

if (args is ["tray", var package])
{
    Tray.Check(Path.GetFullPath(package));
    return 0;
}

if (args.Length != 5 || args[0] is not ("report" or "settings-200" or "settings" or "visual" or "layout-200" or "contrast" or "motion" or "instance" or "session" or "edits" or "close" or "preflight") ||
    !int.TryParse(args[3], out var width) || !int.TryParse(args[4], out var height) || width <= 0 || height <= 0)
{
    Console.Error.WriteLine("EDetection.UiTests report|settings-200|settings|visual|layout-200|contrast|motion|instance|session|edits|close|preflight <exe> <output> <width> <height>");
    Console.Error.WriteLine("EDetection.UiTests tray <package>");
    return 2;
}
var app = Path.GetFullPath(args[1]);
Require(File.Exists(app) && Path.GetFileName(app) == "E-Detection.exe", "Expected E-Detection.exe");
var output = Directory.CreateDirectory(Path.GetFullPath(args[2])).FullName;
var run = Directory.CreateDirectory(Path.Combine(output, $"{args[0]}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}"));
var settings = Directory.CreateDirectory(Path.Combine(run.FullName, "settings")).FullName;
var settingsFile = Path.Combine(settings, "settings.json");
try
{
    var evidence = args[0] switch
    {
        "report" => Report(),
        "instance" => Lifecycle.Instance(app, settingsFile),
        "settings-200" or "layout-200" or "contrast" or "motion" =>
            EDetection.UiTests.Accessibility.Check(args[0], () => SettingsScale.Check(app, settingsFile, width, height, run.FullName)),
        _ => Lifecycle.Check(args[0], app, settingsFile, width, height, run.FullName)
    };
    var result = new { Passed = true, Scenario = args[0], AppPath = app, Width = width, Height = height, CapturedAt = DateTimeOffset.Now, Evidence = evidence };
    File.WriteAllText(Path.Combine(run.FullName, "result.json"), JsonSerializer.Serialize(result));
    Console.WriteLine($"PASS {args[0]} {run.FullName}");
    return 0;
}
finally
{
    Directory.Delete(settings, true);
}

object Report()
{
    var input = Directory.CreateDirectory(Path.Combine(run.FullName, "input")).FullName;
    var reports = Directory.CreateDirectory(Path.Combine(run.FullName, "reports")).FullName;
    var config = Path.Combine(run.FullName, "config.json");
    File.WriteAllText(Path.Combine(input, "voltage.csv"), "time,Uab\n0,320\n");
    var devices = Enumerable.Range(1, 12).Select(i => $"1TM{i}").ToArray();
    foreach (var id in devices)
        File.WriteAllText(Path.Combine(input, $"20260712_{id}.csv"), "time,Uab,Ubc,Uca\n0,,,\n1,,,\n2,,,\n");
    File.WriteAllText(config, """
        {"V_MIN_THRESHOLD":353,"V_MAX_THRESHOLD":430,"I_MAX_THRESHOLD":1000,"I_UNBALANCE_MAX_THRESHOLD":0.15,
         "P_ACTIVE_MIN_THRESHOLD":0,"PF_MIN_THRESHOLD":0.9,"T_MIN_THRESHOLD":0,"T_MAX_THRESHOLD":70,
         "I_MIN_ACTIVE_THRESHOLD":1,"FREEZE_COUNT_THRESHOLD":3,"FREEZE_STD_THRESHOLD":0.01,"V_IMBALANCE_THRESHOLD":0.02,
         "current_overload":true,"current_unbalance":false,"power_factor":false,"detail_output":false}
        """);
    File.WriteAllText(settingsFile, JsonSerializer.Serialize(new
    {
        SettingsVersion = 9,
        InputDirectory = input,
        OutputDirectory = reports,
        ConfigPath = config,
        WriteReport = true,
        ReportFileNameTemplate = "检测_{date}_{time}",
        CloseToTrayOnClose = false,
        StartMinimizedToTray = false,
        AutoStartOnSignIn = false,
        EnableDesktopNotifications = false,
        SelectedThemeIndex = 0,
        SelectedBackdropIndex = 0,
        SelectedRecentReportLimitIndex = 1,
        RecentReports = Array.Empty<object>()
    }));
    using var w = new Window(app, settings, width, height);
    Invoke(w.Named("开始检测"));
    var status = w.Get("StatusBandStatusText");
    Until(() => Regex.IsMatch(status.Current.Name, @"^检测完成，检测时间 \d{4}-\d{2}-\d{2} \d{2}:\d{2}$"), "report completion", 30);
    w.Named("打开报告");
    w.Get("CopyCompletionSummaryButton");
    Require(w.Find("StatusBandProgressBar")?.Current.IsOffscreen != false, "Progress still visible after completion");
    var percent = w.Find("RunTelemetryProgressPercentText");
    Require(percent == null || percent.Current.IsOffscreen || percent.Current.Name == "100%", "Incomplete progress");
    w.Named("高风险设备");
    foreach (var device in devices) w.Named(device);
    Require(w.Find("RiskToggle") == null, "Unexpected collapsed risk list");
    string? file = null;
    Until(() => (file = Directory.EnumerateFiles(reports, "*.xlsx").SingleOrDefault()) != null, "Excel report");
    Require(Regex.IsMatch(Path.GetFileName(file!), @"^检测_\d{8}_\d{6}\.xlsx$"), "Report name");
    using var book = ZipFile.OpenRead(file!);
    using var sheet = book.GetEntry("xl/worksheets/sheet1.xml")!.Open();
    XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    var firstColumn = XDocument.Load(sheet).Descendants(ns + "row").Select(row => row.Element(ns + "c")?.Value)
        .SkipWhile(value => value != "高风险设备").Skip(1).Take(devices.Length);
    Require(firstColumn.Order().SequenceEqual(devices.Order()), "Excel risk list is incomplete");
    Until(() =>
    {
        using var saved = JsonDocument.Parse(File.ReadAllText(settingsFile));
        var history = saved.RootElement.GetProperty("RecentReports");
        return saved.RootElement.GetProperty("WriteReport").GetBoolean() && history.GetArrayLength() > 0 &&
            history[0].GetProperty("Path").GetString() == file && !string.IsNullOrWhiteSpace(history[0].GetProperty("CompletedAt").GetString());
    }, "persisted report history");
    return new { w.ProcessId, w.Scale, CompletionTitle = status.Current.Name, ReportPath = file, ReportLength = new FileInfo(file!).Length, HighRiskDevices = devices };
}
