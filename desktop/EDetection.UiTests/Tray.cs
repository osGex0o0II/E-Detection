using System.Drawing;

namespace EDetection.UiTests;

internal static class Tray
{
    public static void Check(string package)
    {
        var icons = Path.Combine(package, "Assets", "Icons");
        Require(File.Exists(Path.Combine(package, "E-Detection.exe")), "Application missing");
        using var idleIcon = new Icon(Path.Combine(icons, "app.ico"), 16, 16);
        using var runningIcon = new Icon(Path.Combine(icons, "running.ico"), 16, 16);
        using var idle = idleIcon.ToBitmap();
        using var running = runningIcon.ToBitmap();
        Require(idle.Size == running.Size, "Tray icon dimensions differ");
        var changed = 0;
        for (var y = 0; y < idle.Height; y++)
        {
            for (var x = 0; x < idle.Width; x++)
            {
                var a = idle.GetPixel(x, y);
                var b = running.GetPixel(x, y);
                if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 30) changed++;
            }
        }
        var ratio = (double)changed / (idle.Width * idle.Height);
        Require(ratio >= 0.08, $"Tray icon difference too small: {ratio:P1}");
        Console.WriteLine($"PASS tray: {changed} pixels differ ({ratio:P1})");
    }
}
