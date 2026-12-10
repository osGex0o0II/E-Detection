[CmdletBinding()]
param(
    [string]$PackagePath = "",

    [string]$AppPath = "",

    [string]$OutputDirectory = "",

    [int]$Width = 960,

    [int]$Height = 520,

    [int]$TextScalePercent = 200,

    [int]$WaitSeconds = 8
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptDir "DesktopUiAutomation.ps1")
$repoRoot = $scriptDir
do {
    $repoRoot = Split-Path -Parent $repoRoot
} while (![string]::IsNullOrWhiteSpace($repoRoot) -and !(Test-Path (Join-Path $repoRoot "desktop\EDetection.Desktop.slnx")))

if ([string]::IsNullOrWhiteSpace($PackagePath) -and [string]::IsNullOrWhiteSpace($AppPath)) {
    $AppPath = Join-Path $repoRoot "artifacts\desktop\win-x64\publish\EDetection.exe"
}
elseif (![string]::IsNullOrWhiteSpace($PackagePath) -and [string]::IsNullOrWhiteSpace($AppPath)) {
    $packageFull = [System.IO.Path]::GetFullPath((Resolve-Path $PackagePath).Path)
    $AppPath = Join-Path $packageFull "EDetection.exe"
}

$appFull = [System.IO.Path]::GetFullPath((Resolve-Path $AppPath).Path)
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot "artifacts\desktop\settings-textscale-smoke"
}
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputFull | Out-Null

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class DesktopTextScaleNative
{
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hWnd, int dwAttribute, out RECT rect, int cbAttribute);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint Msg,
        UIntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }
}
"@

[DesktopTextScaleNative]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null

function Send-SettingChangedBroadcast {
    $result = [UIntPtr]::Zero
    [DesktopTextScaleNative]::SendMessageTimeout(
        [IntPtr]0xFFFF,
        0x001A,
        [UIntPtr]::Zero,
        "Accessibility",
        0x0002,
        5000,
        [ref]$result) | Out-Null
}

function Get-VisibleWindowRect([IntPtr]$Handle) {
    $rect = New-Object DesktopTextScaleNative+RECT
    $result = [DesktopTextScaleNative]::DwmGetWindowAttribute(
        $Handle,
        9,
        [ref]$rect,
        [System.Runtime.InteropServices.Marshal]::SizeOf([type][DesktopTextScaleNative+RECT]))
    if ($result -eq 0) {
        return $rect
    }

    if (![DesktopTextScaleNative]::GetWindowRect($Handle, [ref]$rect)) {
        throw "Failed to read window rectangle."
    }

    return $rect
}

function Save-WindowScreenshot([IntPtr]$Handle, [string]$Path) {
    $rect = Get-VisibleWindowRect $Handle
    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    if ($width -le 0 -or $height -le 0) {
        throw "Invalid window rectangle for screenshot: $width x $height"
    }

    $bufferBitmap = New-Object System.Drawing.Bitmap $width, $height
    $bitmap = $null
    $windowDc = [DesktopTextScaleNative]::GetWindowDC($Handle)
    $memoryDc = [IntPtr]::Zero
    $hBitmap = [IntPtr]::Zero
    $oldObject = [IntPtr]::Zero
    try {
        $memoryDc = [DesktopTextScaleNative]::CreateCompatibleDC($windowDc)
        $hBitmap = $bufferBitmap.GetHbitmap()
        $oldObject = [DesktopTextScaleNative]::SelectObject($memoryDc, $hBitmap)
        $printed = [DesktopTextScaleNative]::PrintWindow($Handle, $memoryDc, 2)
        if (!$printed) {
            $printed = [DesktopTextScaleNative]::PrintWindow($Handle, $memoryDc, 0)
        }

        if (!$printed) {
            throw "PrintWindow failed for the text-scale screenshot."
        }

        $bitmap = [System.Drawing.Image]::FromHbitmap($hBitmap)
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        if ($oldObject -ne [IntPtr]::Zero) {
            [DesktopTextScaleNative]::SelectObject($memoryDc, $oldObject) | Out-Null
        }
        if ($hBitmap -ne [IntPtr]::Zero) {
            [DesktopTextScaleNative]::DeleteObject($hBitmap) | Out-Null
        }
        if ($memoryDc -ne [IntPtr]::Zero) {
            [DesktopTextScaleNative]::DeleteDC($memoryDc) | Out-Null
        }
        if ($windowDc -ne [IntPtr]::Zero) {
            [DesktopTextScaleNative]::ReleaseDC($Handle, $windowDc) | Out-Null
        }
        if ($null -ne $bitmap) {
            $bitmap.Dispose()
        }
        $bufferBitmap.Dispose()
    }
}

function Get-AutomationElementById([IntPtr]$RootHandle, [string]$AutomationId, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
        $AutomationId)
    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $match) {
            return $match
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for automation element '$AutomationId'."
}

function Get-AutomationElementByName([IntPtr]$RootHandle, [string]$Name, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)
    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $match) {
            return $match
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for automation element '$Name'."
}

function Select-SettingsCategory([IntPtr]$RootHandle, [string]$AutomationId) {
    $element = Get-AutomationElementById $RootHandle $AutomationId $WaitSeconds
    $pattern = $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if (!$pattern.Current.IsSelected) {
        $pattern.Select()
    }
    Start-Sleep -Milliseconds 700
}

function Test-ElementOnScreen(
    [System.Windows.Automation.AutomationElement]$Element,
    [DesktopTextScaleNative+RECT]$ClientRect) {
    if ($null -eq $Element -or $Element.Current.IsOffscreen) {
        return $false
    }

    $bounds = $Element.Current.BoundingRectangle
    if ([double]::IsInfinity($bounds.X) -or [double]::IsInfinity($bounds.Y) -or
        $bounds.Width -le 0 -or $bounds.Height -le 0) {
        return $false
    }

    $left = [Math]::Max($bounds.Left, $ClientRect.Left)
    $top = [Math]::Max($bounds.Top, $ClientRect.Top)
    $right = [Math]::Min($bounds.Right, $ClientRect.Right)
    $bottom = [Math]::Min($bounds.Bottom, $ClientRect.Bottom)
    return $right - $left -ge [Math]::Min(8, $bounds.Width) -and
        $bottom - $top -ge [Math]::Min(8, $bounds.Height)
}

$textScaleKey = "HKCU:\Software\Microsoft\Accessibility"
$textScaleValueName = "TextScaleFactor"
$textScaleExisted = $false
$textScaleBackup = $null
if (Test-Path $textScaleKey) {
    $existing = Get-ItemProperty -Path $textScaleKey -Name $textScaleValueName -ErrorAction SilentlyContinue
    if ($null -ne $existing) {
        $textScaleExisted = $true
        $textScaleBackup = $existing.PSObject.Properties[$textScaleValueName].Value
    }
}

$settingsEnvironmentVariable = "EDETECTION_DESKTOP_SETTINGS_DIR"
$previousSettingsOverride = $env:EDETECTION_DESKTOP_SETTINGS_DIR
$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$sandboxDir = Join-Path $outputFull "sandbox-$timestamp"
$settingsDirectory = Join-Path $sandboxDir "settings"
$settingsPath = Join-Path $settingsDirectory "settings.json"
$process = $null

try {
    New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
    [ordered]@{
        SettingsVersion = 10
        SelectedThemeIndex = 0
        SelectedBackdropIndex = 0
        WriteReport = $false
        EnablePoetryStatus = $false
        EnableDesktopNotifications = $false
        EnableNtfyNotifications = $false
        EnableBarkNotifications = $false
        AutoStartOnSignIn = $false
        CloseToTrayOnClose = $true
    } | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

    New-Item -ItemType Directory -Force -Path $textScaleKey | Out-Null
    New-ItemProperty -Path $textScaleKey -Name $textScaleValueName -Value ([int]$TextScalePercent) -PropertyType DWord -Force | Out-Null
    Send-SettingChangedBroadcast
    Start-Sleep -Milliseconds 500

    $env:EDETECTION_DESKTOP_SETTINGS_DIR = $settingsDirectory
    $process = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    $mainWindow = Wait-ForWindowTitle $process.Id "*E-Detection*" $WaitSeconds
    [DesktopTextScaleNative]::ShowWindow($mainWindow.Handle, 9) | Out-Null
    [DesktopTextScaleNative]::SetForegroundWindow($mainWindow.Handle) | Out-Null

    $dpi = [DesktopTextScaleNative]::GetDpiForWindow($mainWindow.Handle)
    if ($dpi -eq 0) { $dpi = 96 }
    $scale = $dpi / 96.0

    $initialWindowRect = New-Object DesktopTextScaleNative+RECT
    $initialClientRect = New-Object DesktopTextScaleNative+RECT
    [DesktopTextScaleNative]::GetWindowRect($mainWindow.Handle, [ref]$initialWindowRect) | Out-Null
    [DesktopTextScaleNative]::GetClientRect($mainWindow.Handle, [ref]$initialClientRect) | Out-Null
    $frameWidth = ($initialWindowRect.Right - $initialWindowRect.Left) - ($initialClientRect.Right - $initialClientRect.Left)
    $frameHeight = ($initialWindowRect.Bottom - $initialWindowRect.Top) - ($initialClientRect.Bottom - $initialClientRect.Top)
    $workArea = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $desiredWidth = [Math]::Ceiling($Width * $scale) + [Math]::Max(0, $frameWidth)
    $desiredHeight = [Math]::Ceiling($Height * $scale) + [Math]::Max(0, $frameHeight)
    $targetWidth = [Math]::Min($desiredWidth, $workArea.Width)
    $targetHeight = [Math]::Min($desiredHeight, $workArea.Height)
    [DesktopTextScaleNative]::MoveWindow($mainWindow.Handle, $workArea.Left, $workArea.Top, $targetWidth, $targetHeight, $true) | Out-Null
    Start-Sleep -Milliseconds 800

    $clientRect = New-Object DesktopTextScaleNative+RECT
    [DesktopTextScaleNative]::GetClientRect($mainWindow.Handle, [ref]$clientRect) | Out-Null
    $clientOrigin = New-Object DesktopTextScaleNative+POINT
    [DesktopTextScaleNative]::ClientToScreen($mainWindow.Handle, [ref]$clientOrigin) | Out-Null
    $clientScreenRect = New-Object DesktopTextScaleNative+RECT
    $clientScreenRect.Left = $clientOrigin.X
    $clientScreenRect.Top = $clientOrigin.Y
    $clientScreenRect.Right = $clientOrigin.X + $clientRect.Right
    $clientScreenRect.Bottom = $clientOrigin.Y + $clientRect.Bottom

    $gear = Get-AutomationElementById $mainWindow.Handle "SettingsTitleBarButton" $WaitSeconds
    $gear.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $settingsTitle = Get-AutomationElementByName $mainWindow.Handle "设置" $WaitSeconds
    $settingsSearch = Get-AutomationElementByName $mainWindow.Handle "搜索设置" $WaitSeconds
    $settingsTitleBounds = $settingsTitle.Current.BoundingRectangle
    $settingsSearchVisible = Test-ElementOnScreen $settingsSearch $clientScreenRect
    $minimumScaledTitleHeight = 28 * ($TextScalePercent / 100.0) * $scale * 0.65
    $titleScaled = $settingsTitleBounds.Height -ge $minimumScaledTitleHeight
    if (!$titleScaled) {
        throw "Text-scale smoke: settings title height $([Math]::Round($settingsTitleBounds.Height, 1)) did not reflect ${TextScalePercent}% text scaling (minimum $([Math]::Round($minimumScaledTitleHeight, 1)))."
    }
    if (!$settingsSearchVisible) {
        throw "Text-scale smoke: the settings search box is not visible at ${Width}x${Height} DIP with ${TextScalePercent}% text."
    }

    $backButton = Get-AutomationElementById $mainWindow.Handle "SettingsBackButton" $WaitSeconds
    $applyButton = Get-AutomationElementById $mainWindow.Handle "ApplyDetectionSettingsButton" $WaitSeconds
    $applyHint = Get-AutomationElementById $mainWindow.Handle "SettingsApplyHint" $WaitSeconds
    $backVisible = Test-ElementOnScreen $backButton $clientScreenRect
    $applyVisible = Test-ElementOnScreen $applyButton $clientScreenRect
    $applyHintVisible = Test-ElementOnScreen $applyHint $clientScreenRect
    $applyHintText = $applyHint.Current.Name
    if (!$backVisible -or !$applyVisible) {
        throw "Text-scale smoke: header actions are clipped at ${TextScalePercent}% text."
    }
    if (!$applyHintVisible) {
        throw "Text-scale smoke: the detector apply hint is hidden at ${TextScalePercent}% text."
    }
    if ($applyHintText -notmatch '检测设置修改后点击' -or $applyHintText -notmatch '其他设置自动保存') {
        throw "Text-scale smoke: the detector apply hint is truncated at ${TextScalePercent}% text: '$applyHintText'."
    }

    # The fixed header must stay one row at 200% text: title trims with an
    # ellipsis, back/apply keep their full target and never overlap it, and
    # the row ends above the scrolling content.
    $backBounds = $backButton.Current.BoundingRectangle
    $applyBounds = $applyButton.Current.BoundingRectangle
    $settingsScroll = Get-AutomationElementById $mainWindow.Handle "SettingsScroll" $WaitSeconds
    $scrollBounds = $settingsScroll.Current.BoundingRectangle
    $backRight = $backBounds.Right
    $backBottom = $backBounds.Bottom
    $applyLeft = $applyBounds.Left
    $applyBottom = $applyBounds.Bottom
    $titleRightForHeader = $settingsTitleBounds.X + $settingsTitleBounds.Width
    $headerTitleSeparated = $backRight -le ($settingsTitleBounds.X + 1) -and
        $titleRightForHeader -le ($applyLeft + 1)
    $headerActionsOnOneRow = [Math]::Abs(
        ($backBounds.Top + $backBounds.Height / 2) -
        ($applyBounds.Top + $applyBounds.Height / 2)) -le (4 * $scale)
    $headerAboveContent = $backBottom -le ($scrollBounds.Top + 1) -and
        $applyBottom -le ($scrollBounds.Top + 1)
    $headerFullyVisible = $backBounds.Left -ge $clientScreenRect.Left -and
        $backBounds.Top -ge $clientScreenRect.Top -and
        $backRight -le $clientScreenRect.Right -and
        $backBottom -le $clientScreenRect.Bottom -and
        $applyBounds.Left -ge $clientScreenRect.Left -and
        $applyBounds.Top -ge $clientScreenRect.Top -and
        $applyBounds.Right -le $clientScreenRect.Right -and
        $applyBottom -le $clientScreenRect.Bottom
    if (!$headerTitleSeparated -or !$headerActionsOnOneRow -or !$headerAboveContent -or !$headerFullyVisible) {
        throw "Text-scale smoke: the header overlaps or leaves the viewport at ${TextScalePercent}% text (titleSeparated=$headerTitleSeparated, oneRow=$headerActionsOnOneRow, aboveContent=$headerAboveContent, fullyVisible=$headerFullyVisible)."
    }
    $backWidthDip = $backBounds.Width / $scale
    $backHeightDip = $backBounds.Height / $scale
    $applyWidthDip = $applyBounds.Width / $scale
    $applyHeightDip = $applyBounds.Height / $scale
    if ($backWidthDip -lt 32 -or $backHeightDip -lt 32 -or
        $applyWidthDip -lt 128 -or $applyHeightDip -lt 40) {
        throw "Text-scale smoke: header targets shrink at ${TextScalePercent}% text (back=$([Math]::Round($backWidthDip, 1))x$([Math]::Round($backHeightDip, 1)), apply=$([Math]::Round($applyWidthDip, 1))x$([Math]::Round($applyHeightDip, 1)))."
    }

    $scroll = $settingsScroll
    $scrollPattern = [System.Windows.Automation.ScrollPattern]$scroll.GetCurrentPattern(
        [System.Windows.Automation.ScrollPattern]::Pattern)
    $noHorizontalScroll = $scrollPattern.Current.HorizontallyScrollable -eq $false -or
        $scrollPattern.Current.HorizontalScrollPercent -eq [System.Windows.Automation.ScrollPattern]::NoScroll -or
        $scrollPattern.Current.HorizontalViewSize -ge 100
    if (!$noHorizontalScroll) {
        throw "Text-scale smoke: settings content scrolls horizontally at ${TextScalePercent}% text."
    }

    # Removing the footer lets the scroll surface use the full remaining
    # height.  A persistent footer would leave a visible band at the bottom.
    $contentUsesFooterSpace = $scrollBounds.Bottom -ge ($clientScreenRect.Bottom - (16 * $scale))
    if (!$contentUsesFooterSpace) {
        throw "Text-scale smoke: a footer-like band still covers the bottom of the settings content (scroll bottom=$([Math]::Round($scrollBounds.Bottom, 1)), client bottom=$($clientScreenRect.Bottom))."
    }

    Select-SettingsCategory $mainWindow.Handle "SettingsNav_Detection"
    Start-Sleep -Milliseconds 500
    $voltageMinControl = Get-AutomationElementByName $mainWindow.Handle "电压下限" $WaitSeconds
    $voltageMaxControl = Get-AutomationElementByName $mainWindow.Handle "电压上限" $WaitSeconds
    try {
        $voltageMinControl.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 300
    $voltageMinBounds = $voltageMinControl.Current.BoundingRectangle
    $voltageMaxBounds = $voltageMaxControl.Current.BoundingRectangle
    $thresholdsStacked = [Math]::Abs($voltageMinBounds.X - $voltageMaxBounds.X) -le 4 -and
        $voltageMaxBounds.Y -gt $voltageMinBounds.Y + 8
    if (!$thresholdsStacked) {
        throw "Text-scale smoke: threshold editors did not become one column at ${TextScalePercent}% text (min=$($voltageMinBounds.X),$($voltageMinBounds.Y) max=$($voltageMaxBounds.X),$($voltageMaxBounds.Y))."
    }

    $importButton = Get-AutomationElementById $mainWindow.Handle "ImportDetectionConfigButton" $WaitSeconds
    $exportButton = Get-AutomationElementById $mainWindow.Handle "ExportDetectionConfigButton" $WaitSeconds
    try {
        $importButton.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 500
    $importVisible = Test-ElementOnScreen $importButton $clientScreenRect
    try {
        $exportButton.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 500
    $exportVisible = Test-ElementOnScreen $exportButton $clientScreenRect
    if (!$importVisible -or !$exportVisible) {
        throw "Text-scale smoke: detection import/export are unreachable at ${TextScalePercent}% text (import=$importVisible, export=$exportVisible)."
    }

    Select-SettingsCategory $mainWindow.Handle "SettingsNav_About"
    Start-Sleep -Milliseconds 500
    $applyHiddenInAbout = -not (Test-ElementOnScreen $applyButton $clientScreenRect)
    $hintHiddenInAbout = -not (Test-ElementOnScreen $applyHint $clientScreenRect)
    if (!$applyHiddenInAbout -or !$hintHiddenInAbout) {
        throw "Text-scale smoke: Apply and the detector hint must be hidden in About (applyHidden=$applyHiddenInAbout, hintHidden=$hintHiddenInAbout)."
    }
    $aboutVersion = Get-AutomationElementById $mainWindow.Handle "AboutVersionText" $WaitSeconds
    $aboutOs = Get-AutomationElementById $mainWindow.Handle "AboutOsText" $WaitSeconds
    $aboutVersionVisible = Test-ElementOnScreen $aboutVersion $clientScreenRect
    try {
        $aboutOs.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 500
    $aboutOsVisible = Test-ElementOnScreen $aboutOs $clientScreenRect
    $aboutVisible = $aboutVersionVisible -and
        ($aboutOsVisible -or ![string]::IsNullOrWhiteSpace($aboutOs.Current.Name))
    if (!$aboutVisible) {
        throw "Text-scale smoke: the About page is not readable at ${TextScalePercent}% text."
    }

    $screenshotPath = Join-Path $outputFull "settings-text${TextScalePercent}-$timestamp.png"
    Save-WindowScreenshot $mainWindow.Handle $screenshotPath
    $resultPath = Join-Path $outputFull "settings-textscale-smoke-$timestamp.json"
    [pscustomobject]@{
        AppPath = $appFull
        ProcessId = $process.Id
        MainWindowTitle = $mainWindow.Title
        SettingsTitle = $settingsTitle.Current.Name
        TextScalePercent = $TextScalePercent
        Dpi = $dpi
        RequestedDipWidth = $Width
        RequestedDipHeight = $Height
        ActualClientWidthDip = [Math]::Round(($clientRect.Right - $clientRect.Left) / $scale, 1)
        ActualClientHeightDip = [Math]::Round(($clientRect.Bottom - $clientRect.Top) / $scale, 1)
        SettingsTitleHeight = [Math]::Round($settingsTitleBounds.Height, 1)
        MinimumScaledTitleHeight = [Math]::Round($minimumScaledTitleHeight, 1)
        TitleScaled = $titleScaled
        SearchVisible = $settingsSearchVisible
        BackVisible = $backVisible
        ApplyVisible = $applyVisible
        ApplyHintVisible = $applyHintVisible
        ApplyHintText = $applyHintText
        HeaderTitleSeparated = $headerTitleSeparated
        HeaderActionsOnOneRow = $headerActionsOnOneRow
        HeaderAboveContent = $headerAboveContent
        HeaderFullyVisible = $headerFullyVisible
        HeaderBackSizeDip = "$([Math]::Round($backWidthDip, 1))x$([Math]::Round($backHeightDip, 1))"
        HeaderApplySizeDip = "$([Math]::Round($applyWidthDip, 1))x$([Math]::Round($applyHeightDip, 1))"
        ContentUsesFooterSpace = $contentUsesFooterSpace
        ApplyHiddenInAbout = $applyHiddenInAbout
        HintHiddenInAbout = $hintHiddenInAbout
        ThresholdsStacked = $thresholdsStacked
        NoHorizontalScroll = $noHorizontalScroll
        ImportVisible = $importVisible
        ExportVisible = $exportVisible
        AboutVisible = $aboutVisible
        Screenshot = $screenshotPath
        Passed = $true
        CapturedAt = (Get-Date).ToString("o")
    } | ConvertTo-Json -Depth 4 | Set-Content -Path $resultPath -Encoding UTF8

    Write-Host "Text-scale smoke passed at ${TextScalePercent}% text and ${Width}x${Height} DIP: $resultPath"
}
finally {
    if ($null -ne $process -and !$process.HasExited) {
        $process.CloseMainWindow() | Out-Null
        Start-Sleep -Seconds 2
        if (!$process.HasExited) {
            Stop-Process -Id $process.Id -Force
        }
    }

    if ($textScaleExisted) {
        New-Item -ItemType Directory -Force -Path $textScaleKey | Out-Null
        New-ItemProperty -Path $textScaleKey -Name $textScaleValueName -Value $textScaleBackup -PropertyType DWord -Force | Out-Null
    }
    else {
        Remove-ItemProperty -Path $textScaleKey -Name $textScaleValueName -Force -ErrorAction SilentlyContinue
    }
    Send-SettingChangedBroadcast

    if ($null -eq $previousSettingsOverride) {
        Remove-Item -Path "Env:$settingsEnvironmentVariable" -ErrorAction SilentlyContinue
    }
    else {
        $env:EDETECTION_DESKTOP_SETTINGS_DIR = $previousSettingsOverride
    }

    if (Test-Path $sandboxDir) {
        Remove-Item -LiteralPath $sandboxDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

$global:LASTEXITCODE = 0
exit 0
