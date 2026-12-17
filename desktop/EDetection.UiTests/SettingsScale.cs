using Microsoft.Win32;

namespace EDetection.UiTests;

internal static class SettingsScale
{
    public static object Check(string app, string settingsFile, int width, int height, string output)
    {
        File.WriteAllText(settingsFile, JsonSerializer.Serialize(new
        {
            SettingsVersion = 10,
            SelectedThemeIndex = 0,
            SelectedBackdropIndex = 0,
            WriteReport = false,
            EnablePoetryStatus = true,
            EnableDesktopNotifications = false,
            PushPolicy = "all",
            AutoStartOnSignIn = false,
            CloseToTrayOnClose = false,
            PushChannels = new[]
            {
                new { Id = "textscale-ntfy-1", Provider = "ntfy", Name = "ntfy 主渠道", Enabled = true, ServerUrl = "https://ntfy.sh", Topic = "edetection-textscale", PriorityIndex = 2, Group = "", CredentialSlot = 0 },
                new { Id = "textscale-bark-1", Provider = "bark", Name = "Bark 主渠道", Enabled = true, ServerUrl = "https://api.day.app", Topic = "", PriorityIndex = 2, Group = "E-Detection", CredentialSlot = 0 }
            }
        }));

        const string name = "TextScaleFactor";
        using var gate = new Mutex(false, @"Local\EDetection.SettingsScale");
        try { Require(gate.WaitOne(0), "A scaling test is already running"); }
        catch (AbandonedMutexException) { }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Accessibility");
            var previous = key.GetValue(name);
            var kind = previous == null ? RegistryValueKind.Unknown : key.GetValueKind(name);
            try
            {
                key.SetValue(name, 200, RegistryValueKind.DWord);
                Notify();
                using var w = new Window(app, Path.GetDirectoryName(settingsFile)!, width, height);
                try { return Verify(w, output); }
                catch
                {
                    try { w.Capture(Path.Combine(output, "failure.png")); }
                    catch (Exception error) { Console.Error.WriteLine(error.Message); }
                    throw;
                }
            }
            finally
            {
                if (key.GetValue(name) is 200)
                {
                    if (previous == null) key.DeleteValue(name, false);
                    else key.SetValue(name, previous, kind);
                    Notify();
                }
                Require(Equals(key.GetValue(name), previous), "Text scale changed during test. Check Windows Accessibility.");
            }
        }
        finally { gate.ReleaseMutex(); }
    }

    private static void Notify()
    {
        Native.SendMessageTimeout(0xffff, 0x1a, 0, "Accessibility", 2, 5000, out _);
        Thread.Sleep(500);
    }

    private static object Verify(Window w, string output)
    {
        Lifecycle.Workbench(w, output);
        var effectiveWidth = w.Client.Width / w.Scale / 2;
        void CheckPoem() => Until(() => (w.Find("PoetryStatusText")?.Current.IsOffscreen == false) == (effectiveWidth >= 900), "poem visibility");
        CheckPoem();
        Invoke(w.Get("SettingsTitleBarButton"));
        var search = w.Named("搜索设置");
        Until(() => w.Visible(search), "settings search");
        Thread.Sleep(500);
        var title = w.Named("设置").Current.BoundingRectangle;
        Require(title.Height >= 28 * 2 * w.Scale * 0.65, $"Title did not scale: {title.Height}");
        var backButton = w.Get("SettingsBackButton");
        var back = backButton.Current.BoundingRectangle;
        var scroll = w.Get("SettingsScroll");
        var viewport = scroll.Current.BoundingRectangle;
        Require(w.Visible(backButton) && w.Client.Contains(back) && back.Bottom <= viewport.Top + 1, "Clipped back button");
        Require(back.Width / w.Scale >= 46 && back.Height / w.Scale >= 32, "Back button target too small");
        CheckPoem();
        var state = ((ScrollPattern)scroll.GetCurrentPattern(ScrollPattern.Pattern)).Current;
        Require(!state.HorizontallyScrollable || state.HorizontalScrollPercent == ScrollPattern.NoScroll || state.HorizontalViewSize >= 100, "Horizontal scrolling");
        Require(viewport.Bottom >= w.Client.Bottom - 16 * w.Scale, "Content obscured by footer");
        w.Capture(Path.Combine(output, "settings.png"));

        w.Category("Detection");
        var min = w.Named("电压下限");
        var max = w.Named("电压上限");
        Scroll(min);
        var a = min.Current.BoundingRectangle;
        var b = max.Current.BoundingRectangle;
        Require(Math.Abs(a.X - b.X) <= 4 && b.Y > a.Y + 8, "Thresholds not stacked");
        w.Reach(w.Get("ImportDetectionConfigButton"));
        w.Reach(w.Get("ExportDetectionConfigButton"));
        w.Capture(Path.Combine(output, "detection.png"));

        w.Category("About");
        var version = w.Get("AboutVersionText");
        var os = w.Get("AboutOsText");
        var repo = w.Get("AboutRepositoryLink");
        Require(w.Visible(version) && repo.Current.BoundingRectangle.Y >= version.Current.BoundingRectangle.Bottom - 2, "About layout");
        w.Reach(repo);
        w.Reach(w.Get("AboutCheckForUpdatesButton"));
        w.Capture(Path.Combine(output, "about.png"));
        foreach (var id in new[] { "AboutDiagnosticsCard", "AboutHealthSummary", "AboutRefreshDiagnosticsButton", "AboutCopyDiagnosticsButton", "AboutConnectivityCheckButton", "PoetryConnectivityStatus", "GitHubConnectivityStatus" })
            Require(w.Find(id) == null, $"Unexpected control: {id}");
        Scroll(os);
        Require(w.Visible(os) || !string.IsNullOrWhiteSpace(os.Current.Name), "OS version unavailable");

        w.Category("Notifications");
        w.Named("外部消息推送");
        w.Named("推送策略");
        w.Get("AddPushChannelToolbarButton");
        var list = w.Get("PushChannelList");
        var channel = w.Named("ntfy 主渠道");
        var toggle = w.Named("启用 ntfy 主渠道");
        Scroll(toggle);
        var summary = channel.Current.BoundingRectangle;
        Require(toggle.Current.BoundingRectangle.Top > summary.Top + summary.Height / 2, "Channel actions not stacked");
        Scroll(list);
        Invoke(w.Named("展开编辑"));
        var editor = w.Named("渠道名称");
        w.Named("ntfy 主题");
        var status = w.Get("PushChannelTestStatus_textscale-ntfy-1");
        Until(() => w.Visible(channel) && w.Visible(toggle), "channel summary");
        w.Reach(editor);
        w.Reach(status);
        w.Capture(Path.Combine(output, "push.png"));
        return new { w.ProcessId, w.Scale, TextScalePercent = 200, EffectiveWidthDip = effectiveWidth, TitleHeight = title.Height, ClientWidth = w.Client.Width, ClientHeight = w.Client.Height };
    }
}
