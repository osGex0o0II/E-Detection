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

function Find-AutomationElementByIdOrNull([IntPtr]$RootHandle, [string]$AutomationId, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
        $AutomationId)
    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($match -ne $null) {
            return $match
        }
        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    return $null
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
        EnablePoetryStatus = $true
        EnableDesktopNotifications = $false
        PushPolicy = "all"
        PushChannels = @(
            [ordered]@{
                Id = "textscale-ntfy-1"
                Provider = "ntfy"
                Name = "ntfy 主渠道"
                Enabled = $true
                ServerUrl = "https://ntfy.sh"
                Topic = "edetection-textscale"
                PriorityIndex = 2
                Group = ""
                CredentialSlot = 0
            },
            [ordered]@{
                Id = "textscale-bark-1"
                Provider = "bark"
                Name = "Bark 主渠道"
                Enabled = $true
                ServerUrl = "https://api.day.app"
                Topic = ""
                PriorityIndex = 2
                Group = "E-Detection"
                CredentialSlot = 0
            }
        )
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

    $effectiveWidthDip = (($clientRect.Right - $clientRect.Left) / $scale) / ($TextScalePercent / 100.0)
    $expectedPoetryVisible = $effectiveWidthDip -ge 900
    $homePoetryElement = Find-AutomationElementByIdOrNull $mainWindow.Handle "PoetryStatusText" 2
    $homePoetryVisible = $null -ne $homePoetryElement -and !$homePoetryElement.Current.IsOffscreen
    if ($homePoetryVisible -ne $expectedPoetryVisible) {
        throw "Text-scale smoke: the workbench poem visible=$homePoetryVisible at $([Math]::Round($effectiveWidthDip, 1)) effective DIP (expected $expectedPoetryVisible)."
    }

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
    $backVisible = Test-ElementOnScreen $backButton $clientScreenRect
    if (!$backVisible) {
        throw "Text-scale smoke: the title-bar back action is clipped at ${TextScalePercent}% text."
    }

    # The page header carries the title and poem; the back action stays in the
    # shell title bar and the old Apply/hint pair is gone.
    $backBounds = $backButton.Current.BoundingRectangle
    $settingsScroll = Get-AutomationElementById $mainWindow.Handle "SettingsScroll" $WaitSeconds
    $scrollBounds = $settingsScroll.Current.BoundingRectangle
    $backRight = $backBounds.Right
    $backBottom = $backBounds.Bottom
    $headerAboveContent = $backBottom -le ($scrollBounds.Top + 1)
    $headerFullyVisible = $backBounds.Left -ge $clientScreenRect.Left -and
        $backBounds.Top -ge $clientScreenRect.Top -and
        $backRight -le $clientScreenRect.Right -and
        $backBottom -le $clientScreenRect.Bottom
    if (!$headerAboveContent -or !$headerFullyVisible) {
        throw "Text-scale smoke: the title-bar back action leaves the viewport at ${TextScalePercent}% text (aboveContent=$headerAboveContent, fullyVisible=$headerFullyVisible)."
    }
    $backWidthDip = $backBounds.Width / $scale
    $backHeightDip = $backBounds.Height / $scale
    if ($backWidthDip -lt 46 -or $backHeightDip -lt 32) {
        throw "Text-scale smoke: the title-bar back target shrinks at ${TextScalePercent}% text (back=$([Math]::Round($backWidthDip, 1))x$([Math]::Round($backHeightDip, 1)))."
    }
    Start-Sleep -Milliseconds 500
    $settingsPoetry = Find-AutomationElementByIdOrNull $mainWindow.Handle "PoetryStatusText" 2
    $settingsPoetryVisible = $null -ne $settingsPoetry -and !$settingsPoetry.Current.IsOffscreen
    if ($settingsPoetryVisible -ne $expectedPoetryVisible) {
        throw "Text-scale smoke: the Settings poem visible=$settingsPoetryVisible at $([Math]::Round($effectiveWidthDip, 1)) effective DIP (expected $expectedPoetryVisible)."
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
    $aboutVersion = Get-AutomationElementById $mainWindow.Handle "AboutVersionText" $WaitSeconds
    $aboutOs = Get-AutomationElementById $mainWindow.Handle "AboutOsText" $WaitSeconds
    $aboutVersionVisible = Test-ElementOnScreen $aboutVersion $clientScreenRect

    # At 200% the project block must move below the identity block instead of
    # fighting the build grid for the same row.  Capture the top card as About
    # evidence while both GitHub actions are on screen.
    $aboutRepositoryLink = Get-AutomationElementById $mainWindow.Handle "AboutRepositoryLink" $WaitSeconds
    $aboutUpdateButton = Get-AutomationElementById $mainWindow.Handle "AboutCheckForUpdatesButton" $WaitSeconds
    # The top card now also carries technical information; at 200% text the
    # equal project actions stack and may span more than one viewport.  Read
    # their layout positions first, then prove each action is reachable and
    # fully rendered by scrolling to it.
    $aboutVersionBounds = $aboutVersion.Current.BoundingRectangle
    $aboutRepositoryBounds = $aboutRepositoryLink.Current.BoundingRectangle
    try {
        $aboutRepositoryLink.GetCurrentPattern(
            [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 400
    $aboutRepositoryVisible = Test-ElementOnScreen $aboutRepositoryLink $clientScreenRect
    try {
        $aboutUpdateButton.GetCurrentPattern(
            [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 400
    $aboutUpdateVisible = Test-ElementOnScreen $aboutUpdateButton $clientScreenRect
    if (!$aboutRepositoryVisible -or !$aboutUpdateVisible) {
        throw "Text-scale smoke: the About project actions are clipped at ${TextScalePercent}% text (repository=$aboutRepositoryVisible, update=$aboutUpdateVisible)."
    }
    if ($aboutRepositoryBounds.Y -lt ($aboutVersionBounds.Y + $aboutVersionBounds.Height - 2)) {
        throw "Text-scale smoke: the About project block did not move below the identity block at ${TextScalePercent}% text."
    }
    $aboutScreenshotPath = Join-Path $outputFull "settings-text$($TextScalePercent)-about-$timestamp.png"
    Save-WindowScreenshot $mainWindow.Handle $aboutScreenshotPath

    $aboutHealthSummary = Get-AutomationElementById $mainWindow.Handle "AboutHealthSummary" $WaitSeconds
    $aboutRefreshDiagnostics = Get-AutomationElementById $mainWindow.Handle "AboutRefreshDiagnosticsButton" $WaitSeconds
    $aboutCopyDiagnostics = Get-AutomationElementById $mainWindow.Handle "AboutCopyDiagnosticsButton" $WaitSeconds
    $aboutHealthNotification = Get-AutomationElementById $mainWindow.Handle "AboutHealthNotificationText" $WaitSeconds
    $aboutHealthStartup = Get-AutomationElementById $mainWindow.Handle "AboutHealthStartupText" $WaitSeconds
    try {
        $aboutHealthNotification.GetCurrentPattern(
            [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 400
    if ($aboutRefreshDiagnostics.Current.Name -ne "刷新诊断" -or
        $aboutCopyDiagnostics.Current.Name -ne "复制诊断信息") {
        throw "Text-scale smoke: the About diagnostics icon actions are missing their accessible names."
    }
    $healthNotificationBounds = $aboutHealthNotification.Current.BoundingRectangle
    $healthStartupBounds = $aboutHealthStartup.Current.BoundingRectangle
    $healthRowsStacked = $healthStartupBounds.Y -gt ($healthNotificationBounds.Y + ($healthNotificationBounds.Height * 0.5))
    if (!$healthRowsStacked) {
        throw "Text-scale smoke: the About health grid did not become a single column at ${TextScalePercent}% text."
    }
    if ([string]::IsNullOrWhiteSpace($aboutHealthSummary.Current.Name)) {
        throw "Text-scale smoke: the About health summary is empty at ${TextScalePercent}% text."
    }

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

    # Push-channel rows must stack the action group below the summary at 200%
    # text, and the expanded editor must stay inside the no-horizontal-scroll
    # settings viewport.
    Select-SettingsCategory $mainWindow.Handle "SettingsNav_Notifications"
    Start-Sleep -Milliseconds 500
    $pushSection = Get-AutomationElementByName $mainWindow.Handle "外部消息推送" $WaitSeconds
    $pushPolicy = Get-AutomationElementByName $mainWindow.Handle "推送策略" $WaitSeconds
    $addPushChannel = Get-AutomationElementById $mainWindow.Handle "AddPushChannelToolbarButton" $WaitSeconds
    $pushChannelList = Get-AutomationElementById $mainWindow.Handle "PushChannelList" $WaitSeconds
    $pushChannelTitle = Get-AutomationElementByName $mainWindow.Handle "ntfy 主渠道" $WaitSeconds
    $pushChannelToggle = Get-AutomationElementByName $mainWindow.Handle "启用 ntfy 主渠道" $WaitSeconds
    try {
        $pushChannelToggle.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 500
    $pushChannelTitleBounds = $pushChannelTitle.Current.BoundingRectangle
    $pushChannelToggleBounds = $pushChannelToggle.Current.BoundingRectangle
    $pushRowsStacked = $pushChannelToggleBounds.Top -gt ($pushChannelTitleBounds.Top + ($pushChannelTitleBounds.Height * 0.5))
    if (!$pushRowsStacked) {
        throw "Text-scale smoke: push-channel actions did not stack below the summary at ${TextScalePercent}% text (title top=$([Math]::Round($pushChannelTitleBounds.Top, 1)), actions top=$([Math]::Round($pushChannelToggleBounds.Top, 1)))."
    }
    try {
        $pushChannelList.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 300
    $expandButton = Get-AutomationElementByName $mainWindow.Handle "展开编辑" $WaitSeconds
    $expandButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 500
    $channelName = Get-AutomationElementByName $mainWindow.Handle "渠道名称" $WaitSeconds
    $channelTopic = Get-AutomationElementByName $mainWindow.Handle "ntfy 主题" $WaitSeconds
    $pushTestStatus = Get-AutomationElementById $mainWindow.Handle "PushChannelTestStatus_textscale-ntfy-1" $WaitSeconds
    $pushSummaryVisible = (Test-ElementOnScreen $pushChannelTitle $clientScreenRect) -and
        (Test-ElementOnScreen $pushChannelToggle $clientScreenRect)
    try {
        $channelName.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 300
    $pushEditorVisible = Test-ElementOnScreen $channelName $clientScreenRect
    try {
        $pushTestStatus.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    catch {
    }
    Start-Sleep -Milliseconds 300
    $pushTestStatusVisible = Test-ElementOnScreen $pushTestStatus $clientScreenRect
    $pushChannelControlsVisible = $pushSummaryVisible -and $pushEditorVisible -and $pushTestStatusVisible
    if (!$pushChannelControlsVisible) {
        throw "Text-scale smoke: push-channel summary/editor controls are clipped at ${TextScalePercent}% text (summary=$pushSummaryVisible, editor=$pushEditorVisible, status=$pushTestStatusVisible)."
    }
    $pushChannelsScreenshotPath = Join-Path $outputFull "settings-text${TextScalePercent}-push-channels-$timestamp.png"
    Save-WindowScreenshot $mainWindow.Handle $pushChannelsScreenshotPath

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
        SettingsPoetryVisible = $settingsPoetryVisible
        HomePoetryVisible = $homePoetryVisible
        ExpectedPoetryVisible = $expectedPoetryVisible
        EffectiveWidthDip = [Math]::Round($effectiveWidthDip, 1)
        HeaderAboveContent = $headerAboveContent
        HeaderFullyVisible = $headerFullyVisible
        HeaderBackSizeDip = "$([Math]::Round($backWidthDip, 1))x$([Math]::Round($backHeightDip, 1))"
        ContentUsesFooterSpace = $contentUsesFooterSpace
        ThresholdsStacked = $thresholdsStacked
        NoHorizontalScroll = $noHorizontalScroll
        ImportVisible = $importVisible
        ExportVisible = $exportVisible
        AboutVisible = $aboutVisible
        AboutHealthRowsStacked = $healthRowsStacked
        PushChannelsStacked = $pushRowsStacked
        PushChannelsVisible = $pushChannelControlsVisible
        PushChannelsScreenshot = $pushChannelsScreenshotPath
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
