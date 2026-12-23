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

if (args.Length != 5 || args[0] is not ("watch" or "saved-profile" or "empty-archive" or "archive" or "report" or "settings-200" or "settings" or "visual" or "layout-200" or "contrast" or "motion" or "instance" or "session" or "edits" or "close" or "preflight") ||
    !int.TryParse(args[3], out var width) || !int.TryParse(args[4], out var height) || width <= 0 || height <= 0)
{
    Console.Error.WriteLine("EDetection.UiTests watch|saved-profile|empty-archive|archive|report|settings-200|settings|visual|layout-200|contrast|motion|instance|session|edits|close|preflight <exe> <output> <width> <height>");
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
        "archive" or "empty-archive" => Archive(),
        "saved-profile" => SavedProfile(),
        "report" => Report(),
        "watch" => Watch(),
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

object Watch()
{
    var input = run.CreateSubdirectory("watch");
    var archive = run.CreateSubdirectory("archive");
    File.WriteAllText(settingsFile, JsonSerializer.Serialize(new
    {
        SettingsVersion = 10,
        InputDirectory = input.FullName,
        CloseToTrayOnClose = false,
        EnableDesktopNotifications = false,
        WriteReport = false
    }));
    using (var w = new Window(app, settings, width, height))
    {
        bool Enabled() => w.Named("开始检测").Current.IsEnabled;
        Require(!Enabled(), "Empty folder enabled");
        var nested = input.CreateSubdirectory("nested");
        var path = Path.Combine(nested.FullName, "sample.CSV");
        var temp = path + ".tmp";
        File.WriteAllText(temp, "time,Uab\n0,230\n");
        File.Move(temp, path);
        Until(Enabled, "CSV rename into folder");
        File.Delete(path);
        Until(() => !Enabled(), "Deleting final CSV");
        File.WriteAllText(path, "time,Uab\n0,230\n");
        Until(Enabled, "CSV recreation");
        var next = run.CreateSubdirectory("second");
        var inputEditor = w.Editor("输入目录");
        inputEditor.SetFocus();
        ((ValuePattern)inputEditor.GetCurrentPattern(ValuePattern.Pattern)).SetValue(next.FullName);
        w.Editor("归档目录").SetFocus();
        Until(() => !Enabled(), "Switch to empty input");
        File.WriteAllText(Path.Combine(input.FullName, "old.csv"), "time,Uab");
        Thread.Sleep(700);
        Require(!Enabled(), "Stale watcher changed current directory");
        for (var i = 0; i < 300; i++)
            File.WriteAllText(Path.Combine(next.FullName, $"{i}.csv"), "time,Uab");
        Until(Enabled, "Batch import");
        Directory.Move(next.FullName, Path.Combine(run.FullName, "moved"));
        Until(() => !Enabled(), "Input directory moved", 20);
        Directory.CreateDirectory(next.FullName);
        File.WriteAllText(Path.Combine(next.FullName, "recovered.csv"), "time,Uab");
        Until(Enabled, "Input directory recovered", 25);
        var editor = (ValuePattern)w.Editor("归档目录").GetCurrentPattern(ValuePattern.Pattern);
        editor.SetValue(archive.FullName);
        Require(editor.Current.Value == archive.FullName, "Archive entry");
    }
    using var reopened = new Window(app, settings, width, height);
    var restored = (ValuePattern)reopened.Editor("归档目录").GetCurrentPattern(ValuePattern.Pattern);
    Require(restored.Current.Value == archive.FullName, "Archive path did not persist");
    return new { Watch = true, ArchiveRestored = true };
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
    Until(() => w.Named("开始检测").Current.IsEnabled, "Input scan");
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

object Archive()
{
    var input = run.CreateSubdirectory("input");
    var archive = run.CreateSubdirectory("archive");
    var fresh = args[0] == "empty-archive";
    var room = fresh ? new DirectoryInfo(Path.Combine(archive.FullName, "高压设备运行日报")) : archive.CreateSubdirectory("room");
    const string header = "time,F-Uab,F-Ubc,F-Uca,F-Ia,F-Ib,F-Ic,F-有功功率,F-无功功率\n0,10,10,10,4,4,4,0,0";
    const string file = "高压设备运行日报_20261218.csv";
    File.WriteAllText(Path.Combine(input.FullName, file), header);
    if (!fresh) File.WriteAllText(Path.Combine(room.FullName, "高压设备运行日报_20261217.csv"), header);
    File.WriteAllText(settingsFile, JsonSerializer.Serialize(new
    {
        SettingsVersion = 10,
        InputDirectory = input.FullName,
        CloseToTrayOnClose = false,
        StartMinimizedToTray = false,
        EnableDesktopNotifications = false
    }));
    using var w = new Window(app, settings, width, height);
    Invoke(w.Get("SettingsTitleBarButton"));
    w.Category("Devices");
    var field = w.Editor("线电压下限（kV）");
    w.Reach(field);
    w.Capture(Path.Combine(run.FullName, "profiles.png"));
    ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue("9");
    var save = w.Named("保存档案");
    w.Reach(save);
    Invoke(save);
    w.Named("设备档案已保存。");
    var saved = w.Named("已保存（1）");
    w.Reach(saved);
    Invoke(saved);
    w.Named("选择档案");
    w.Named("返回设备");
    Require(w.Find("复用阈值模板", true) == null, "obsolete template");
    Require(((ValuePattern)w.Editor("线电压下限（kV）").GetCurrentPattern(ValuePattern.Pattern)).Current.Value == "9", "saved threshold");
    w.Capture(Path.Combine(run.FullName, "saved.png"));
    Invoke(w.Get("SettingsBackButton"));
    var path = w.Editor("归档目录");
    ((ValuePattern)path.GetCurrentPattern(ValuePattern.Pattern)).SetValue(archive.FullName);
    var move = w.Named("归档数据");
    w.Reach(move);
    w.Capture(Path.Combine(run.FullName, "setup.png"));
    Invoke(move);
    var action = fresh ? "新建目录并移动" : "确认移动";
    w.Named(action);
    w.Capture(Path.Combine(run.FullName, "preview.png"));
    Invoke(w.Named("取消"));
    Until(() => w.Find(action, true) == null, "preview closed");
    Require(!fresh || !Directory.Exists(room.FullName), "cancel created directory");
    var retry = w.Named("归档数据");
    w.Reach(retry);
    Invoke(retry);
    var confirm = w.Named(action);
    Require(File.Exists(Path.Combine(input.FullName, file)), "preview moved file");
    Invoke(confirm);
    Until(() => File.Exists(Path.Combine(room.FullName, file)), "archive move");
    Require(!File.Exists(Path.Combine(input.FullName, file)), "source still present");
    w.Named("归档结果");
    Invoke(w.Named("关闭"));
    Invoke(w.Get("SettingsTitleBarButton"));
    w.Category("Archive");
    var migrate = w.Named("预览档案迁移");
    w.Reach(migrate);
    Invoke(migrate);
    Invoke(w.Named("复制档案"));
    w.Named("已复制 1 份档案。将工作台输入目录切换到归档目录即可查看。");
    w.Capture(Path.Combine(run.FullName, "migration.png"));
    return new { w.ProcessId, w.Scale };
}

object SavedProfile()
{
    var input = run.CreateSubdirectory("input");
    var file = Path.Combine(input.FullName, "宿舍楼3TM1变压器运行日报_20261218.csv");
    File.WriteAllText(file, "time,Uab\n0,380");
    File.WriteAllText(settingsFile, JsonSerializer.Serialize(new
    {
        SettingsVersion = 10,
        InputDirectory = input.FullName,
        CloseToTrayOnClose = false,
        StartMinimizedToTray = false,
        EnableDesktopNotifications = false
    }));
    using var w = new Window(app, settings, width, height);
    Invoke(w.Get("SettingsTitleBarButton"));
    w.Category("Devices");
    const string label = "已确认的上游回路（可选）";
    var batch = w.Get("BatchProfilesButton");
    w.Reach(batch);
    Invoke(batch);
    w.Named("宿舍楼3TM1变压器");
    Invoke(w.Named("取消"));
    Until(() => w.Find("批量编辑设备档案", true) == null, "batch closed");
    var field = w.Editor(label);
    w.Reach(field);
    w.Capture(Path.Combine(run.FullName, "device.png"));
    ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue("F1");
    var save = w.Named("保存档案");
    w.Reach(save);
    Invoke(save);
    w.Named("设备档案已保存。");
    Invoke(w.Get("SettingsBackButton"));
    w.Named("归档数据");
    File.Move(file, Path.Combine(run.FullName, "moved.csv"));
    Invoke(w.Get("SettingsTitleBarButton"));
    w.Category("Devices");
    w.Named("已保存 1 份档案 · 当前目录未发现日报");
    var restored = w.Editor(label);
    Require(((ValuePattern)restored.GetCurrentPattern(ValuePattern.Pattern)).Current.Value == "F1", "missing saved device");
    w.Reach(restored);
    w.Capture(Path.Combine(run.FullName, "retained.png"));
    return new { w.ProcessId, w.Scale };
}
