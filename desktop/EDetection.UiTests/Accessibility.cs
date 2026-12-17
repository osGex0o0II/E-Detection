using System.Runtime.InteropServices;

namespace EDetection.UiTests;

internal static class Accessibility
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Contrast
    {
        internal int Size;
        internal int Flags;
        internal nint Scheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool Parameters(uint action, int size, ref Contrast data, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool Parameters(uint action, int size, out int enabled, uint flags);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool Parameters(uint action, int size, nint enabled, uint flags);

    public static object Check(string mode, Func<object> test)
    {
        if (mode is not ("contrast" or "motion")) return test();
        Require(Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted", "Use a disposable GitHub-hosted runner");
        if (mode == "motion")
        {
            Require(Parameters(0x1042, 0, out var previous, 0), "Read animations");
            try
            {
                Require(Parameters(0x1043, 0, 0, 2) && Parameters(0x1042, 0, out var enabled, 0) && enabled == 0, "Reduce motion");
                return test();
            }
            finally { Require(Parameters(0x1043, 0, previous, 2), "Restore animations"); }
        }
        var original = new Contrast { Size = Marshal.SizeOf<Contrast>() };
        Require(Parameters(0x42, original.Size, ref original, 0), "Read high contrast");
        original.Scheme = 0;
        var changed = original;
        changed.Flags |= 1;
        try
        {
            Require(Parameters(0x43, changed.Size, ref changed, 2) && Parameters(0x42, changed.Size, ref changed, 0) &&
                (changed.Flags & 1) != 0, "Set high contrast");
            return test();
        }
        finally { Require(Parameters(0x43, original.Size, ref original, 2), "Restore contrast"); }
    }
}
