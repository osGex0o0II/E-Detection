global using System;
global using System.IO;
global using System.Text.Json;
global using System.Threading;
global using System.Windows.Automation;
global using static EDetection.UiTests.Window;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Rect = System.Windows.Rect;

namespace EDetection.UiTests;

internal sealed class Window : IDisposable
{
    private readonly Process process;
    private readonly nint handle;
    private readonly AutomationElement root;
    public Rect Client { get; }
    public double Scale { get; }
    public nint Handle => handle;
    public bool Exited => process.HasExited;
    public void Close() => Require(process.CloseMainWindow(), "Close request");
    public AutomationElement NumberBox(string name) =>
        root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.IsRangeValuePatternAvailableProperty, true))) ?? throw new InvalidOperationException(name);
    public AutomationElement Editor(string name) =>
        root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.NameProperty, name),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))) ?? throw new InvalidOperationException(name);
    public int ProcessId => process.Id;

    public Window(string app, string settings, int width, int height)
    {
        Native.SetThreadDpiAwarenessContext(-4);
        var start = new ProcessStartInfo(app) { WorkingDirectory = Path.GetDirectoryName(app)!, UseShellExecute = false };
        start.Environment["EDETECTION_DESKTOP_SETTINGS_DIR"] = settings;
        process = Process.Start(start) ?? throw new InvalidOperationException("Launch failed");
        try
        {
            Until(() =>
            {
                process.Refresh();
                if (process.HasExited) throw new InvalidOperationException($"Exited before window opened ({process.ExitCode})");
                return process.MainWindowHandle != 0 && process.MainWindowTitle.Contains("E-Detection", StringComparison.Ordinal);
            }, "main window", 25);
            handle = process.MainWindowHandle;
            Native.ShowWindow(handle, 9);
            Native.SetForegroundWindow(handle);
            Scale = Math.Max(1, Native.GetDpiForWindow(handle) / 96d);
            var area = Screen.FromHandle(handle).WorkingArea;
            Require(Native.GetWindowRect(handle, out var outer), "window bounds");
            var initial = ClientBounds();
            var w = (int)Math.Ceiling(width * Scale + Math.Max(0, outer.Right - outer.Left - initial.Width));
            var h = (int)Math.Ceiling(height * Scale + Math.Max(0, outer.Bottom - outer.Top - initial.Height));
            Require(Native.MoveWindow(handle, area.Left, area.Top, Math.Min(w, area.Width), Math.Min(h, area.Height), true), "resize");
            Thread.Sleep(800);
            Client = ClientBounds();
            root = AutomationElement.FromHandle(handle);
            Require(root.Current.ProcessId == process.Id, "window ownership");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Rect ClientBounds()
    {
        Point origin = default;
        Require(Native.GetClientRect(handle, out var rect), "client bounds");
        Require(Native.ClientToScreen(handle, ref origin), "client origin");
        return new Rect(origin.X, origin.Y, rect.Right, rect.Bottom);
    }

    public static void Require(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException(check);
    }

    public static void Until(Func<bool> predicate, string name, int seconds = 10)
    {
        var watch = Stopwatch.StartNew();
        do
        {
            try { if (predicate()) return; }
            catch (ElementNotAvailableException) { }
            Thread.Sleep(100);
        } while (watch.Elapsed.TotalSeconds < seconds);
        throw new TimeoutException($"Timed out waiting for {name}");
    }

    public AutomationElement? Find(string value, bool byName = false) =>
        root.FindFirst(TreeScope.Descendants, new PropertyCondition(
            byName ? AutomationElement.NameProperty : AutomationElement.AutomationIdProperty, value));

    public AutomationElement Get(string value, bool byName = false)
    {
        AutomationElement? item = null;
        Until(() => (item = Find(value, byName)) != null, value);
        return item!;
    }

    public AutomationElement Named(string name) => Get(name, true);

    public static void Invoke(AutomationElement element) =>
        ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    public void Category(string id)
    {
        ((SelectionItemPattern)Get("SettingsNav_" + id).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Thread.Sleep(550);
    }

    public bool Visible(AutomationElement item)
    {
        var b = item.Current.BoundingRectangle;
        var clip = Rect.Intersect(Client, b);
        return !item.Current.IsOffscreen && b.Width > 0 && b.Height > 0 &&
            clip.Width >= Math.Min(8, b.Width) && clip.Height >= Math.Min(8, b.Height);
    }

    public static void Scroll(AutomationElement item)
    {
        if (item.TryGetCurrentPattern(ScrollItemPattern.Pattern, out var pattern))
            ((ScrollItemPattern)pattern).ScrollIntoView();
        Thread.Sleep(450);
    }

    public void Reach(AutomationElement item)
    {
        // Validation text can resize the form after the first ScrollIntoView.
        // Re-read bounds after layout and retry only while the target is clipped.
        var name = item.Current.Name;
        Until(() =>
        {
            if (Visible(item)) return true;
            Scroll(item);
            if (Visible(item)) return true;
            if (item.Current.IsEnabled && item.Current.IsKeyboardFocusable && !item.Current.HasKeyboardFocus)
                item.SetFocus();
            return Visible(item);
        }, name + " in viewport", 6);
    }

    public void Capture(string path)
    {
        Require(Native.GetWindowRect(handle, out var rect), "screenshot bounds");
        using var image = new Bitmap(rect.Right - rect.Left, rect.Bottom - rect.Top, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var graphics = Graphics.FromImage(image))
        {
            var dc = graphics.GetHdc();
            try { Require(Native.PrintWindow(handle, dc, 2) || Native.PrintWindow(handle, dc, 0), "PrintWindow"); }
            finally { graphics.ReleaseHdc(dc); }
        }
        image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    public void Dispose()
    {
        using (process)
        {
            if (process.HasExited) return;
            process.CloseMainWindow();
            if (!process.WaitForExit(3000) && !process.HasExited)
            {
                process.Kill();
                process.WaitForExit(5000);
            }
        }
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Bounds { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] internal static extern nint SetThreadDpiAwarenessContext(nint context);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(nint h, int command);
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint h);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint h);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint h, out Bounds rect);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(nint h, out Bounds rect);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(nint h, ref Point p);
        [DllImport("user32.dll")] internal static extern bool MoveWindow(nint h, int x, int y, int w, int height, bool repaint);
        [DllImport("user32.dll")] internal static extern bool PrintWindow(nint h, nint dc, int flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern nint SendMessageTimeout(nint h, uint msg, nuint arg, string area, uint flags, uint timeout, out nuint result);
    }
}
