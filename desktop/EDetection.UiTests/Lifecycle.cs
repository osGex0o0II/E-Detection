using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EDetection.UiTests;

internal static class Lifecycle
{
    [DllImport("user32.dll")]
    private static extern nint SendMessageTimeout(nint window, uint message, nuint value, nint data, uint flags, uint timeout, out nuint result);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string? className, string title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    private static void TrayClick(Process process, int message)
    {
        nint handle = 0;
        while ((handle = FindWindowEx(0, handle, null, "E-Detection Tray")) != 0)
        {
            GetWindowThreadProcessId(handle, out var owner);
            if (owner != process.Id) continue;
            Require(SendMessageTimeout(handle, 0x8001, 1, message, 2, 5000, out _) != 0, "Tray callback");
            return;
        }
        throw new InvalidOperationException("Tray window missing");
    }

    public static object Instance(string app, string file)
    {
        Process Launch(string? arg)
        {
            var start = new ProcessStartInfo(app) { WorkingDirectory = Path.GetDirectoryName(app)! };
            start.Environment["EDETECTION_DESKTOP_SETTINGS_DIR"] = Path.GetDirectoryName(file);
            if (arg != null) start.ArgumentList.Add(arg);
            return Process.Start(start)!;
        }
        static bool VisibleWindow(Process p)
        {
            p.Refresh();
            Require(!p.HasExited, "Primary process exited");
            return p.MainWindowHandle != 0 && IsWindowVisible(p.MainWindowHandle) && p.MainWindowTitle.Contains("E-Detection", StringComparison.Ordinal);
        }
        foreach (var background in new[] { false, true })
        {
            foreach (var preference in new[] { true, false })
            {
                var hidden = background && preference;
                File.WriteAllText(file, JsonSerializer.Serialize(new { SettingsVersion = 10, StartMinimizedToTray = preference, CloseToTrayOnClose = false }));
                using var primary = Launch(background ? "--background-startup" : null);
                try
                {
                    if (hidden)
                    {
                        Thread.Sleep(3500);
                        Require(!VisibleWindow(primary), "Startup should be hidden");
                        foreach (var flag in new[] { "--background-startup", null, "--startup-minimized" })
                        {
                            using var duplicate = Launch(flag);
                            if (!duplicate.WaitForExit(15000))
                            {
                                duplicate.Kill();
                                throw new InvalidOperationException("Duplicate did not exit");
                            }
                            if (flag == "--background-startup") Require(!VisibleWindow(primary), "Duplicate restored hidden window");
                            else Until(() => VisibleWindow(primary), "Restore primary");
                        }
                    }
                    Until(() => VisibleWindow(primary), "Visible startup", 20);
                    Require(Native.GetWindowRect(primary.MainWindowHandle, out var rect) && rect.Right > 0 && rect.Bottom > 0, "Restored bounds");
                }
                finally
                {
                    if (!primary.HasExited && (!primary.CloseMainWindow() || !primary.WaitForExit(4000))) primary.Kill();
                    primary.WaitForExit(5000);
                }
            }
        }
        File.WriteAllText(file, JsonSerializer.Serialize(new { SettingsVersion = 10, CloseToTrayOnClose = true }));
        using var tray = Launch(null);
        try
        {
            Until(() => VisibleWindow(tray), "Manual tray launch", 20);
            Require(tray.CloseMainWindow(), "Hide to tray");
            Until(() => !VisibleWindow(tray), "Hidden in tray");
            TrayClick(tray, 0x0202);
            Until(() => VisibleWindow(tray), "Left click restores");
            Require(tray.CloseMainWindow(), "Hide after restore");
            Until(() => !VisibleWindow(tray), "Hidden after restore");
            TrayClick(tray, 0x0205);
            Require(tray.WaitForExit(5000) && tray.ExitCode == 0, "Right click exits");
        }
        finally
        {
            if (!tray.HasExited) tray.Kill();
        }
        return new { Background = true, Restore = true, TrayClicks = true };
    }

    public static void Workbench(Window w, string output)
    {
        foreach (var name in new[] { "输入目录", "报告目录", "开始检测" })
        {
            var item = w.Named(name);
            w.Reach(item);
            Require(item.Current.BoundingRectangle.Width > 20 * w.Scale, name);
            w.Capture(Path.Combine(output, name + ".png"));
        }
        foreach (var tab in new[] { "ReportHistoryTab", "DetailTab" })
        {
            var item = w.Get(tab);
            ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            Thread.Sleep(400);
            Require(((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected, tab);
            if (tab == "ReportHistoryTab") w.Get("ReportHistorySearchBox");
            w.Capture(Path.Combine(output, tab + ".png"));
        }
    }

    public static object Check(string mode, string app, string file, int width, int height, string output)
    {
        var dir = Path.GetDirectoryName(file)!;
        if (mode == "edits") return Edits(app, file, width, height);
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            SettingsVersion = 10,
            InputDirectory = "",
            OutputDirectory = "",
            WriteReport = true,
            CloseToTrayOnClose = false,
            EnableDesktopNotifications = false
        }));
        using var w = new Window(app, dir, width, height);
        if (mode == "session")
        {
            Require(SendMessageTimeout(w.Handle, 0x11, 0, 0, 2, 5000, out var accepted) != 0 && accepted != 0, "Query session");
            Require(SendMessageTimeout(w.Handle, 0x16, 0, 0, 2, 5000, out _) != 0, "Cancel session");
            Thread.Sleep(500);
            Require(!w.Exited, "Cancelled session exited");
            SendMessageTimeout(w.Handle, 0x16, 1, 0, 2, 5000, out _);
            Until(() => w.Exited, "End session");
        }
        else if (mode == "preflight")
        {
            Require(!w.Named("开始检测").Current.IsEnabled, "Start enabled without input");
            w.Named("请选择输入目录");
            w.Named("请选择输入目录后开始检测。");
            w.Capture(Path.Combine(output, "preflight.png"));
        }
        else if (mode == "close")
        {
            Invoke(w.Get("SettingsTitleBarButton"));
            w.Category("Detection");
            var min = w.NumberBox("电压下限");
            w.Reach(min);
            ((RangeValuePattern)min.GetCurrentPattern(RangeValuePattern.Pattern)).SetValue(500);
            Thread.Sleep(1200);
            w.Close();
            w.Named("检测阈值尚未保存");
            Invoke(w.Named("返回设置"));
            Thread.Sleep(600);
            Require(!w.Exited && IsWindowVisible(w.Handle), "Cancel close");
            w.Close();
            Invoke(w.Named("放弃修改并关闭"));
            Until(() => w.Exited, "Discard edits");
        }
        else if (mode == "visual") Workbench(w, output);
        else
        {
            Invoke(w.Get("SettingsTitleBarButton"));
            w.Named("搜索设置");
            foreach (var (id, label) in new[] { ("General", "窗口背景"), ("Detection", "电压下限"), ("Notifications", "推送策略"), ("Reports", "报告文件名模板"), ("About", "检查更新") })
            {
                w.Category(id);
                var item = id == "About" ? w.Get("AboutCheckForUpdatesButton") : w.Named(label);
                w.Reach(item);
                if (id == "About") Require(!string.IsNullOrWhiteSpace(w.Get("AboutVersionText").Current.Name), "Version");
                if (id == "Detection")
                {
                    w.Named("电压上限");
                    w.Get("ExportDetectionConfigButton");
                    w.Get("ImportDetectionConfigButton");
                }
                w.Capture(Path.Combine(output, id + ".png"));
            }
            Invoke(w.Get("SettingsBackButton"));
            w.Named("开始检测");
        }
        return new { w.ProcessId, w.Scale };
    }

    private static object Edits(string app, string file, int width, int height)
    {
        foreach (var field in new[] { "InputDirectory", "ReportFileNameTemplate", "Topic" })
        {
            var tray = field != "InputDirectory";
            File.WriteAllText(file, JsonSerializer.Serialize(new
            {
                SettingsVersion = 10,
                WriteReport = true,
                CloseToTrayOnClose = tray,
                PushChannels = new[] { new { Id = "test", Provider = "ntfy", Name = "test", ServerUrl = "https://ntfy.sh", Topic = "before", Enabled = false } }
            }));
            using var w = new Window(app, Path.GetDirectoryName(file)!, width, height);
            if (tray)
            {
                Invoke(w.Get("SettingsTitleBarButton"));
                w.Category(field == "Topic" ? "Notifications" : "Reports");
                if (field == "Topic")
                {
                    var expand = w.Named("展开编辑");
                    Invoke(expand);
                }
            }
            var name = !tray ? "输入目录" : field == "Topic" ? "ntfy 主题" : "报告文件名模板";
            w.Named(name);
            var editor = w.Editor(name);
            w.Reach(editor);
            editor.SetFocus();
            var expected = tray ? "edetection-edited" : Path.GetDirectoryName(file)!;
            ((ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern)).SetValue(expected);
            w.Close();
            Until(() => tray ? !IsWindowVisible(w.Handle) : w.Exited, "Close");
            Require(!tray || !w.Exited, "Tray process exited");
            using var saved = JsonDocument.Parse(File.ReadAllText(file));
            var owner = field == "Topic" ? saved.RootElement.GetProperty("PushChannels")[0] : saved.RootElement;
            Require(owner.GetProperty(field).GetString() == expected, field);
        }
        return new { Close = true, Tray = true };
    }
}
