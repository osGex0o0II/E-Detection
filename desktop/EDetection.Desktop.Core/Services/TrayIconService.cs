using System.Diagnostics;
using System.Runtime.InteropServices;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class TrayIconService : IDisposable
{
    private const uint IconId = 1;
    private const uint CallbackMessage = 0x8001;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmRButtonUp = 0x0205;

    // Explorer broadcasts this registered message after it restarts. Tray icons
    // registered with the old shell are lost at that point, so the icon has to
    // be added again or the app becomes a window with no tray entry.
    private static readonly uint TaskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");

    private readonly WindowProc _wndProc;
    private readonly string _windowClassName = $"EDetectionDesktopTrayWindow-{Guid.NewGuid():N}";
    private readonly nint _instanceHandle;
    private nint _callbackWindowHandle;
    private nint _idleIconHandle;
    private nint _runningIconHandle;
    private bool _showingRunningIcon;
    private ShellStatusSnapshot _status = ShellStatusSnapshot.Idle;
    private bool _classRegistered;
    private bool _iconAdded;
    private bool _disposed;

    public TrayIconService(string iconPath, string? runningIconPath = null)
    {
        _wndProc = WndProc;
        _instanceHandle = GetModuleHandle(null);

        if (!TryCreateCallbackWindow())
        {
            return;
        }

        _idleIconHandle = LoadIcon(iconPath);
        _runningIconHandle = !string.IsNullOrWhiteSpace(runningIconPath)
            ? LoadIcon(runningIconPath)
            : 0;
        AddIcon();
    }

    public event EventHandler? ShowRequested;

    public event EventHandler? ExitRequested;

    public bool IsAvailable => _iconAdded;

    public void UpdateStatus(ShellStatusSnapshot status)
    {
        if (!_iconAdded)
        {
            return;
        }

        _status = status;
        var desiredRunningIcon = status.IsRunning && _runningIconHandle != 0;
        var flags = NotifyIconFlags.Tip;
        if (desiredRunningIcon != _showingRunningIcon)
        {
            _showingRunningIcon = desiredRunningIcon;
            flags |= NotifyIconFlags.Icon;
        }

        var data = CreateData(flags);
        data.Tip = Trim(_status.TrayTooltip, 127);
        if ((flags & NotifyIconFlags.Icon) is NotifyIconFlags.Icon)
        {
            data.Icon = ResolveCurrentIconHandle();
        }

        ShellNotifyIcon(NotifyIconMessage.Modify, ref data);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_iconAdded)
        {
            var data = CreateData(0);
            ShellNotifyIcon(NotifyIconMessage.Delete, ref data);
        }

        if (_callbackWindowHandle != 0)
        {
            DestroyWindow(_callbackWindowHandle);
        }

        if (_classRegistered)
        {
            UnregisterClass(_windowClassName, _instanceHandle);
        }

        if (_idleIconHandle != 0)
        {
            DestroyIcon(_idleIconHandle);
        }

        if (_runningIconHandle != 0)
        {
            DestroyIcon(_runningIconHandle);
        }

        _disposed = true;
    }

    private bool TryCreateCallbackWindow()
    {
        var windowClass = new WindowClassEx
        {
            Size = (uint)Marshal.SizeOf<WindowClassEx>(),
            WindowProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            Instance = _instanceHandle,
            ClassName = _windowClassName,
        };

        var atom = RegisterClassEx(ref windowClass);
        if (atom == 0)
        {
            Debug.WriteLine($"[TrayIconService] RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
            return false;
        }

        _classRegistered = true;
        _callbackWindowHandle = CreateWindowEx(
            0,
            _windowClassName,
            "E-Detection Tray",
            0,
            0,
            0,
            0,
            0,
            0, // Hidden top-level window receives Explorer's TaskbarCreated broadcast.
            0,
            _instanceHandle,
            0);

        if (_callbackWindowHandle != 0)
        {
            return true;
        }

        Debug.WriteLine($"[TrayIconService] CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
        return false;
    }

    private void AddIcon()
    {
        if (_callbackWindowHandle == 0)
        {
            return;
        }

        var data = CreateData(
            NotifyIconFlags.Message
            | NotifyIconFlags.Icon
            | NotifyIconFlags.Tip);
        data.CallbackMessage = CallbackMessage;
        data.Icon = ResolveCurrentIconHandle();
        data.Tip = "E-Detection";
        _iconAdded = ShellNotifyIcon(NotifyIconMessage.Add, ref data);

        if (!_iconAdded)
        {
            Debug.WriteLine($"[TrayIconService] Shell_NotifyIcon Add failed: {Marshal.GetLastWin32Error()}");
        }
    }

    private void ReAddIconAfterExplorerRestart()
    {
        _iconAdded = false;

        if (_callbackWindowHandle == 0)
        {
            return;
        }

        AddIcon();
        if (!_iconAdded)
        {
            return;
        }

        UpdateStatus(_status);
    }

    private NotifyIconData CreateData(NotifyIconFlags flags) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        WindowHandle = _callbackWindowHandle,
        Id = IconId,
        Flags = flags,
        Tip = string.Empty,
        Info = string.Empty,
        InfoTitle = string.Empty,
    };

    private nint ResolveCurrentIconHandle() =>
        _showingRunningIcon && _runningIconHandle != 0
            ? _runningIconHandle
            : _idleIconHandle;

    private nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == TaskbarCreatedMessage && TaskbarCreatedMessage != 0)
        {
            ReAddIconAfterExplorerRestart();
            return 0;
        }

        if (msg == CallbackMessage && wParam == IconId)
        {
            var command = unchecked((uint)lParam.ToInt64());
            if (command == WmLButtonUp)
            {
                ShowRequested?.Invoke(this, EventArgs.Empty);
                return 0;
            }

            if (command == WmRButtonUp)
            {
                ExitRequested?.Invoke(this, EventArgs.Empty);
                return 0;
            }
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private static nint LoadIcon(string iconPath)
    {
        if (!File.Exists(iconPath))
        {
            return 0;
        }

        return LoadImage(
            0,
            iconPath,
            ImageType.Icon,
            0,
            0,
            LoadImageFlags.LoadFromFile | LoadImageFlags.DefaultSize);
    }

    private static string Trim(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..Math.Max(0, maxLength - 3)] + "...";

    private delegate nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WindowClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClass(string className, nint instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parentWindow,
        nint menu,
        nint instance,
        nint param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(NotifyIconMessage message, ref NotifyIconData data);

    private static bool ShellNotifyIcon(NotifyIconMessage message, ref NotifyIconData data) =>
        Shell_NotifyIcon(message, ref data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImage(
        nint instance,
        string name,
        ImageType type,
        int desiredWidth,
        int desiredHeight,
        LoadImageFlags loadFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint icon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClassEx
    {
        public uint Size;
        public uint Style;
        public nint WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public nint Instance;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? MenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string ClassName;
        public nint IconSmall;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint WindowHandle;
        public uint Id;
        public NotifyIconFlags Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public uint VersionOrTimeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [Flags]
    private enum NotifyIconFlags : uint
    {
        Message = 0x1,
        Icon = 0x2,
        Tip = 0x4,
    }

    private enum NotifyIconMessage : uint
    {
        Add = 0,
        Modify = 1,
        Delete = 2,
    }

    private enum ImageType : uint
    {
        Icon = 1,
    }

    [Flags]
    private enum LoadImageFlags : uint
    {
        DefaultSize = 0x40,
        LoadFromFile = 0x10,
    }
}
