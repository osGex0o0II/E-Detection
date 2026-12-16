using System.Runtime.InteropServices;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace EDetection.Desktop.Services;

internal sealed class WindowPlacementController(AppWindow window, MainViewModel viewModel, nint handle)
{
    private AppWindow AppWindow => window;
    private MainViewModel ViewModel => viewModel;
    private readonly nint _windowHandle = handle;

    internal void RestoreWindowPlacement()
    {
        var primaryRect = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;
        var startupScale = GetWindowScale();
        var stored = new WindowPlacementPolicy.StoredPlacement(
            ViewModel.WindowPlacementVersion,
            ViewModel.WindowLeft,
            ViewModel.WindowTop,
            ViewModel.WindowWidth,
            ViewModel.WindowHeight,
            ViewModel.IsWindowMaximized,
            ViewModel.WindowPlacementDpi);

        // Version 2 keeps the DIP size and converts it with the DPI of the
        // display under the saved physical point.  The first pass estimates
        // that DPI (monitor, then the DPI recorded by the last save); moving
        // the window reports the real DPI through WM_DPICHANGED, so a stale
        // estimate is corrected once before the window is shown.
        var restore = ResolveRestoreBounds(stored, primaryRect, startupScale, startupScale);
        AppWindow.MoveAndResize(new RectInt32(
            restore.Bounds.Left,
            restore.Bounds.Top,
            restore.Bounds.Width,
            restore.Bounds.Height));
        var actualScale = GetWindowScale();
        if (Math.Abs(actualScale - restore.Scale) > 0.001)
        {
            restore = ResolveRestoreBounds(stored, primaryRect, startupScale, actualScale);
            AppWindow.MoveAndResize(new RectInt32(
                restore.Bounds.Left,
                restore.Bounds.Top,
                restore.Bounds.Width,
                restore.Bounds.Height));
        }

        if (ViewModel.IsWindowMaximized
            && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }

        // v0 stored physical pixels and v1 stored DIPs.  Rewrite both once,
        // immediately, so the next launch never depends on the startup DPI or
        // on whether the user happens to move the window before closing.
        if (stored.Version < WindowPlacementPolicy.CurrentVersion)
        {
            SaveWindowPlacement(
                new RectInt32(
                    restore.Bounds.Left,
                    restore.Bounds.Top,
                    restore.Bounds.Width,
                    restore.Bounds.Height),
                ViewModel.IsWindowMaximized,
                restore.Scale);
        }
    }

    private RestoredWindowBounds ResolveRestoreBounds(
        WindowPlacementPolicy.StoredPlacement stored,
        RectInt32 primaryWorkArea,
        double legacyScale,
        double preferredScale)
    {
        var preferred = WindowPlacementPolicy.Resolve(stored, preferredScale, legacyScale);
        var targetRect = preferred.Center
            ? primaryWorkArea
            : FindTargetDisplayArea(preferred, primaryWorkArea);
        var targetScale = GetScaleForWorkArea(targetRect, stored, preferredScale);
        if (Math.Abs(targetScale - preferredScale) <= 0.001)
        {
            targetScale = preferredScale;
        }
        else
        {
            // The display under the saved point may use another scale than the
            // saved or startup one; re-resolve the size with the target DPI.
            var targetPlacement = WindowPlacementPolicy.Resolve(stored, targetScale, legacyScale);
            targetRect = targetPlacement.Center
                ? primaryWorkArea
                : FindTargetDisplayArea(targetPlacement, primaryWorkArea);
            targetScale = GetScaleForWorkArea(targetRect, stored, targetScale);
        }

        var restored = WindowPlacementPolicy.Resolve(stored, targetScale, legacyScale);
        var minSize = GetMinWindowSizePixels(targetRect, targetScale);
        var bounds = WindowPlacementPolicy.FitToWorkArea(
            restored,
            ToWorkArea(targetRect),
            ToWorkArea(primaryWorkArea),
            minSize.Width,
            minSize.Height);
        return new RestoredWindowBounds(bounds, targetScale);
    }

    private double GetScaleForWorkArea(
        RectInt32 workArea,
        WindowPlacementPolicy.StoredPlacement stored,
        double fallbackScale)
    {
        // GetDpiForMonitor is only an estimate in a per-monitor aware process;
        // the restore corrects a stale value after the window has moved.  Fall
        // back to the DPI recorded by the last save, then to the startup DPI.
        var center = new PointInt32(
            workArea.X + workArea.Width / 2,
            workArea.Y + workArea.Height / 2);
        var monitor = MonitorFromPoint(
            new POINT { X = center.X, Y = center.Y },
            MonitorDefaultToNearest);
        if (monitor != 0
            && GetDpiForMonitor(monitor, MonitorDpiType.Effective, out var dpiX, out _) == 0
            && dpiX >= WindowPlacementPolicy.MinimumRecordedDpi)
        {
            return dpiX / 96.0;
        }

        return WindowPlacementPolicy.SavedScale(stored, fallbackScale);
    }

    private static RectInt32 FindTargetDisplayArea(
        WindowPlacementPolicy.RestoredPlacement placement,
        RectInt32 primaryWorkArea)
    {
        // The version 2 position is physical.  Look for the display under the
        // rectangle center first, then under its top-left corner, and only
        // fall back to the primary display when neither point exists.
        var center = new PointInt32(
            placement.Left + placement.Width / 2,
            placement.Top + placement.Height / 2);
        var display = DisplayArea.GetFromPoint(center, DisplayAreaFallback.None)
            ?? DisplayArea.GetFromPoint(
                new PointInt32(placement.Left, placement.Top),
                DisplayAreaFallback.None);
        return display?.WorkArea ?? primaryWorkArea;
    }

    private static WindowPlacementPolicy.WorkArea ToWorkArea(RectInt32 workArea) =>
        new(workArea.X, workArea.Y, workArea.Width, workArea.Height);

    private readonly record struct RestoredWindowBounds(
        WindowPlacementPolicy.PixelRect Bounds,
        double Scale);

    internal void SaveWindowPlacement(bool hidden)
    {
        if (hidden
            || AppWindow.Position.X <= -30000
            || AppWindow.Position.Y <= -30000)
        {
            return;
        }

        var isMaximized = AppWindow.Presenter is OverlappedPresenter
        {
            State: OverlappedPresenterState.Maximized,
        };
        SaveWindowPlacement(
            new RectInt32(
                AppWindow.Position.X,
                AppWindow.Position.Y,
                AppWindow.Size.Width,
                AppWindow.Size.Height),
            isMaximized,
            GetWindowScale());
    }

    private void SaveWindowPlacement(RectInt32 bounds, bool isMaximized, double scale) =>
        ViewModel.SaveWindowPlacement(
            bounds.X,
            bounds.Y,
            WindowPlacementPolicy.ToDip(bounds.Width, scale),
            WindowPlacementPolicy.ToDip(bounds.Height, scale),
            isMaximized,
            WindowPlacementPolicy.CurrentVersion,
            Math.Max(
                WindowPlacementPolicy.MinimumRecordedDpi,
                (int)Math.Round(scale * 96, MidpointRounding.AwayFromZero)));

    internal void ApplyMinMaxInfo(nint lParam)
    {
        var minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var minSize = GetMinWindowSizePixels(workArea, GetWindowScale());
        minMaxInfo.ptMinTrackSize.X = minSize.Width;
        minMaxInfo.ptMinTrackSize.Y = minSize.Height;
        Marshal.StructureToPtr(minMaxInfo, lParam, false);
    }

    internal void ApplyWindowSizeConstraints()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var minSize = GetMinWindowSizePixels(workArea, GetWindowScale());
        presenter.PreferredMinimumWidth = minSize.Width;
        presenter.PreferredMinimumHeight = minSize.Height;
    }

    private SizeInt32 GetMinWindowSizePixels(RectInt32 workArea, double scale)
    {
        var width = DipToPixels(MainViewModel.MinWindowWidthDip, scale);
        var height = DipToPixels(MainViewModel.MinWindowHeightDip, scale);
        return new SizeInt32(
            Math.Min(width, Math.Max(800, workArea.Width)),
            Math.Min(height, Math.Max(520, workArea.Height)));
    }

    private int DipToPixels(double value, double scale) =>
        Math.Max(1, (int)Math.Ceiling(value * scale));

    private double GetWindowScale()
    {
        var dpi = GetDpiForWindow(_windowHandle);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(POINT point, uint flags);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(
        nint monitor,
        MonitorDpiType dpiType,
        out uint dpiX,
        out uint dpiY);

    private const uint MonitorDefaultToNearest = 2;

    private enum MonitorDpiType
    {
        Effective = 0,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }
}
