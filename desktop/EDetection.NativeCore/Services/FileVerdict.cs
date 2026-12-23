namespace EDetection.NativeCore.Services;

internal sealed record FileVerdict(string Path, string State, int Issues, string Reason)
{
    internal static FileVerdict From(string path, NativeFileAnalysis analysis)
    {
        var sensor = analysis.SensorStatus;
        var state = analysis.Status switch
        {
            "skipped" when analysis.Message.Contains("失败", StringComparison.Ordinal) => "检测失败",
            "skipped" when analysis.Message.Contains("没有可检测", StringComparison.Ordinal) => "数据不足",
            "skipped" => "未检测",
            _ when analysis.AnomalyCount > 0 => "异常",
            _ when analysis.Incomplete || sensor.IsOffline || sensor.SensorMissing.Count + sensor.SensorFaults.Count > 0 => "数据不足",
            "normal" => "正常",
            _ => "未检测"
        };
        var reason = state == "数据不足" && analysis.Status == "normal"
            ? "部分测量值或回路数据缺失，请核对原始日报。" : analysis.Message;
        return new(path, state, analysis.AnomalyCount, reason);
    }

    private static string DeviceName(string key)
    {
        var start = key.LastIndexOf('/') + 1;
        var leaf = ReportDateText.StripDateTokens(key[start..], normalizeSeparators: false);
        return leaf.Length == 0 ? key : key[..start] + leaf;
    }

    internal static ReportDocument Attach(ReportDocument document, List<FileVerdict> files, List<FeederDay> days)
    {
        var circuits = days.ToLookup(x => x.Source, StringComparer.OrdinalIgnoreCase);
        var devices = new List<FileVerdict>();
        var inventory = new List<IReadOnlyList<object?>>
        {
            new object[] { "相对路径", "检测结论", "异常条数", "说明" }
        };
        var normal = 0;
        var pending = 0;
        foreach (var file in files)
        {
            var state = file.State;
            var reason = file.Reason;
            if (!circuits.Contains(file.Path))
                devices.Add(file with { Path = DeviceName(DeviceProfiles.Key(file.Path)) });
            foreach (var day in circuits[file.Path])
            {
                var limits = day.Limits;
                var enabled = limits is { MinimumKv: not null } or { MaximumKv: not null } or { MaximumA: not null }
                    or { VoltageDeviationPercent: not null } or { CurrentDeviationPercent: not null };
                var result = day.Issues > 0 ? "异常" : !enabled ? "未检测" :
                    day.Hours < 24 || !day.Complete ? "数据不足" : "正常";
                devices.Add(new(DeviceProfiles.FeederKey(DeviceName(day.Group), day.Circuit), result, day.Issues, ""));
                if (state == "正常" && result != "正常")
                {
                    state = result;
                    reason = "部分回路未启用阈值或采样不完整，详见设备状态。";
                }
            }
            if (state == "正常") normal++;
            else if (state != "异常") pending++;
            inventory.Add(new object[] { file.Path, state, file.Issues, reason });
        }
        var rows = new List<IReadOnlyList<object?>>
        {
            new object[] { "设备路径 / 回路", "期间结论", "日报数", "正常", "异常", "数据不足", "未检测", "检测失败", "异常条数" }
        };
        string[] order = ["异常", "检测失败", "数据不足", "未检测", "正常"];
        foreach (var group in devices.GroupBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            int Count(string state) => group.Count(x => x.State == state);
            rows.Add(new object[] { group.Key, order.First(s => Count(s) > 0), group.Count(), Count("正常"),
                Count("异常"), Count("数据不足"), Count("未检测"), Count("检测失败"), group.Sum(x => x.Issues) });
        }
        var overview = document.Overview.Rows().ToList();
        var index = overview.FindIndex(r => r.Count > 0 && Equals(r[0], "正常文件"));
        if (index >= 0) overview[index] = new object[] { "正常文件", normal };
        overview.Add(new object[] { "待核实文件（含跳过）", pending });
        overview.Add(new object[] { "设备与回路（含待核实）", rows.Count - 1 });
        overview.Add(new object[] { "判定范围", "仅限本次输入及已启用的规则。全部结果见设备状态和文件清单，设备汇总仅列异常。" });
        return document with { Overview = new(() => overview), Files = new(() => inventory), Status = new(() => rows) };
    }
}
