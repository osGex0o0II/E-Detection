#requires -Version 7.4
[CmdletBinding()]
param(
    [string]$AppPath = "",

    [string]$OutputDirectory = "",

    [int]$Width = 920,

    [int]$Height = 580,

    [int]$TextScalePercent = 200,

    [switch]$HighContrast,

    [switch]$ReducedMotion,

    [int]$WaitSeconds = 10
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$scriptDir = $PSScriptRoot
$repoRoot = Split-Path -Parent $scriptDir
. (Join-Path $repoRoot "desktop\scripts\DesktopUiAutomation.ps1")

if ([string]::IsNullOrWhiteSpace($AppPath)) {
    $publishPath = Join-Path $repoRoot "artifacts\desktop\win-x64\publish\E-Detection.exe"
    $debugPath = Join-Path $repoRoot "desktop\EDetection.Desktop\bin\Debug\net11.0-windows10.0.26100.0\win-x64\E-Detection.exe"
    $AppPath = if (Test-Path -LiteralPath $publishPath) { $publishPath } else { $debugPath }
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repoRoot "artifacts\desktop\layout-textscale-smoke"
}

$appFull = [System.IO.Path]::GetFullPath((Resolve-Path -LiteralPath $AppPath).Path)
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputFull | Out-Null

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class DesktopLayoutTextScaleNative
{
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref HIGHCONTRAST pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, ref int pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint msg,
        UIntPtr wParam,
        string lParam,
        uint flags,
        uint timeout,
        out UIntPtr result);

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

    [StructLayout(LayoutKind.Sequential)]
    public struct HIGHCONTRAST
    {
        public uint cbSize;
        public uint dwFlags;
        public IntPtr lpszDefaultScheme;
    }
}
"@

[DesktopLayoutTextScaleNative]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null

$SPI_GETHIGHCONTRAST = 0x0042
$SPI_SETHIGHCONTRAST = 0x0043
$SPI_GETCLIENTAREAANIMATION = 0x1042
$SPI_SETCLIENTAREAANIMATION = 0x1043
$HCF_HIGHCONTRASTON = 0x00000001
$SPIF_UPDATEINIFILE = 0x0001
$SPIF_SENDCHANGE = 0x0002
$HWND_TOPMOST = [IntPtr](-1)
$HWND_NOTOPMOST = [IntPtr](-2)
$SWP_NOACTIVATE = 0x0010
$SWP_SHOWWINDOW = 0x0040
$DWMWA_EXTENDED_FRAME_BOUNDS = 9
$PW_RENDERFULLCONTENT = 0x00000002
$setupRailChromeDip = 26

function Send-SettingChangedBroadcast {
    $result = [UIntPtr]::Zero
    [DesktopLayoutTextScaleNative]::SendMessageTimeout(
        [IntPtr]0xFFFF,
        0x001A,
        [UIntPtr]::Zero,
        "Accessibility",
        0x0002,
        5000,
        [ref]$result) | Out-Null
}

function Get-HighContrastFlags {
    $state = New-Object DesktopLayoutTextScaleNative+HIGHCONTRAST
    $state.cbSize = [uint32][System.Runtime.InteropServices.Marshal]::SizeOf(
        [type][DesktopLayoutTextScaleNative+HIGHCONTRAST])
    if (![DesktopLayoutTextScaleNative]::SystemParametersInfo(
            $SPI_GETHIGHCONTRAST,
            $state.cbSize,
            [ref]$state,
            0)) {
        throw "SPI_GETHIGHCONTRAST failed."
    }

    [int]$state.dwFlags
}

function Set-HighContrastFlags([int]$Flags) {
    $state = New-Object DesktopLayoutTextScaleNative+HIGHCONTRAST
    $state.cbSize = [uint32][System.Runtime.InteropServices.Marshal]::SizeOf(
        [type][DesktopLayoutTextScaleNative+HIGHCONTRAST])
    $state.dwFlags = [uint32]$Flags
    if (![DesktopLayoutTextScaleNative]::SystemParametersInfo(
            $SPI_SETHIGHCONTRAST,
            $state.cbSize,
            [ref]$state,
            ($SPIF_UPDATEINIFILE -bor $SPIF_SENDCHANGE))) {
        throw "SPI_SETHIGHCONTRAST failed."
    }

    Send-SettingChangedBroadcast
}

function Get-ClientAreaAnimation {
    $enabled = 0
    if (![DesktopLayoutTextScaleNative]::SystemParametersInfo(
            $SPI_GETCLIENTAREAANIMATION,
            0,
            [ref]$enabled,
            0)) {
        throw "SPI_GETCLIENTAREAANIMATION failed."
    }

    $enabled
}

function Set-ClientAreaAnimation([int]$Enabled) {
    # SPI_SETCLIENTAREAANIMATION disables with a NULL pvParam; a ref-int zero
    # returns success but leaves the setting unchanged.  Enabling is done with
    # the BOOL pointer set to 1.
    $success = if ($Enabled -eq 0) {
        [DesktopLayoutTextScaleNative]::SystemParametersInfo(
            $SPI_SETCLIENTAREAANIMATION,
            0,
            [IntPtr]::Zero,
            ($SPIF_UPDATEINIFILE -bor $SPIF_SENDCHANGE))
    }
    else {
        $value = 1
        [DesktopLayoutTextScaleNative]::SystemParametersInfo(
            $SPI_SETCLIENTAREAANIMATION,
            0,
            [ref]$value,
            ($SPIF_UPDATEINIFILE -bor $SPIF_SENDCHANGE))
    }

    if (!$success) {
        throw "SPI_SETCLIENTAREAANIMATION failed."
    }

    Send-SettingChangedBroadcast
}

function Get-VisibleWindowRect([IntPtr]$Handle) {
    $rect = New-Object DesktopLayoutTextScaleNative+RECT
    $result = [DesktopLayoutTextScaleNative]::DwmGetWindowAttribute(
        $Handle,
        $DWMWA_EXTENDED_FRAME_BOUNDS,
        [ref]$rect,
        [System.Runtime.InteropServices.Marshal]::SizeOf([type][DesktopLayoutTextScaleNative+RECT]))
    if ($result -eq 0) {
        return $rect
    }

    if (![DesktopLayoutTextScaleNative]::GetWindowRect($Handle, [ref]$rect)) {
        throw "Failed to read window rectangle."
    }

    $rect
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
    $windowDc = [DesktopLayoutTextScaleNative]::GetWindowDC($Handle)
    $memoryDc = [IntPtr]::Zero
    $hBitmap = [IntPtr]::Zero
    $oldObject = [IntPtr]::Zero
    try {
        if ($windowDc -eq [IntPtr]::Zero) {
            throw "GetWindowDC returned null."
        }

        $memoryDc = [DesktopLayoutTextScaleNative]::CreateCompatibleDC($windowDc)
        $hBitmap = $bufferBitmap.GetHbitmap()
        $oldObject = [DesktopLayoutTextScaleNative]::SelectObject($memoryDc, $hBitmap)
        $printed = [DesktopLayoutTextScaleNative]::PrintWindow($Handle, $memoryDc, $PW_RENDERFULLCONTENT)
        if (!$printed) {
            $printed = [DesktopLayoutTextScaleNative]::PrintWindow($Handle, $memoryDc, 0)
        }

        if (!$printed) {
            throw "PrintWindow failed for the layout screenshot."
        }

        $bitmap = [System.Drawing.Image]::FromHbitmap($hBitmap)
        $bitmap.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        if ($oldObject -ne [IntPtr]::Zero -and $memoryDc -ne [IntPtr]::Zero) {
            [DesktopLayoutTextScaleNative]::SelectObject($memoryDc, $oldObject) | Out-Null
        }

        if ($hBitmap -ne [IntPtr]::Zero) {
            [DesktopLayoutTextScaleNative]::DeleteObject($hBitmap) | Out-Null
        }

        if ($memoryDc -ne [IntPtr]::Zero) {
            [DesktopLayoutTextScaleNative]::DeleteDC($memoryDc) | Out-Null
        }

        if ($windowDc -ne [IntPtr]::Zero) {
            [DesktopLayoutTextScaleNative]::ReleaseDC($Handle, $windowDc) | Out-Null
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

function Select-WorkbenchTab([IntPtr]$RootHandle, [string]$Header, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Header)

    do {
        $matches = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        foreach ($match in $matches) {
            try {
                $pattern = [System.Windows.Automation.SelectionItemPattern]$match.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern)
                if (!$pattern.Current.IsSelected) {
                    $pattern.Select()
                    Start-Sleep -Milliseconds 300
                }

                if ($pattern.Current.IsSelected) {
                    Start-Sleep -Milliseconds 300
                    return $true
                }
            }
            catch {
                # The tab header also exposes a plain Text element; keep looking.
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    return $false
}

function Find-AutomationElementByIdOrNull([IntPtr]$RootHandle, [string]$AutomationId, [int]$TimeoutSeconds) {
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

    return $null
}

function Get-ElementBounds([System.Windows.Automation.AutomationElement]$Element) {
    $bounds = $Element.Current.BoundingRectangle
    [pscustomobject]@{
        Name = $Element.Current.Name
        AutomationId = $Element.Current.AutomationId
        ControlType = $Element.Current.ControlType.ProgrammaticName
        X = [Math]::Round($bounds.X, 1)
        Y = [Math]::Round($bounds.Y, 1)
        Width = [Math]::Round($bounds.Width, 1)
        Height = [Math]::Round($bounds.Height, 1)
        IsOffscreen = $Element.Current.IsOffscreen
    }
}

function Test-BoundsOverlap($Left, $Right) {
    $margin = 1
    return ($Left.X + $Left.Width -gt $Right.X + $margin) `
        -and ($Right.X + $Right.Width -gt $Left.X + $margin) `
        -and ($Left.Y + $Left.Height -gt $Right.Y + $margin) `
        -and ($Right.Y + $Right.Height -gt $Left.Y + $margin)
}

function Get-AutomationScrollState([System.Windows.Automation.AutomationElement]$Element) {
    if ($null -eq $Element) {
        return $null
    }

    try {
        $pattern = [System.Windows.Automation.ScrollPattern]$Element.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
    }
    catch {
        return $null
    }

    [pscustomobject]@{
        VerticallyScrollable = $pattern.Current.VerticallyScrollable
        HorizontalScrollable = $pattern.Current.HorizontallyScrollable
        VerticalViewSize = [Math]::Round($pattern.Current.VerticalViewSize, 2)
        VerticalScrollPercent = [Math]::Round($pattern.Current.VerticalScrollPercent, 2)
    }
}

function Test-ElementOnScreen(
    [System.Windows.Automation.AutomationElement]$Element,
    [DesktopLayoutTextScaleNative+RECT]$ClientRect) {    if ($null -eq $Element -or $Element.Current.IsOffscreen) {
        return $false
    }

    $bounds = $Element.Current.BoundingRectangle
    if ([double]::IsInfinity($bounds.X) -or [double]::IsInfinity($bounds.Y) -or
        [double]::IsInfinity($bounds.Width) -or [double]::IsInfinity($bounds.Height) -or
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

function Get-InlinePathRowState(
    [System.Windows.Automation.AutomationElement]$TextBox,
    [System.Windows.Automation.AutomationElement]$Button,
    [string]$ExpectedTextBoxName,
    [string]$ExpectedButtonName,
    [string]$ExpectedPath,
    [double]$Scale) {
    $textBoxBounds = Get-ElementBounds $TextBox
    $buttonBounds = Get-ElementBounds $Button
    $textBoxHeightDip = $textBoxBounds.Height / $Scale
    $buttonHeightDip = $buttonBounds.Height / $Scale
    $buttonWidthDip = $buttonBounds.Width / $Scale
    $topDeltaDip = [Math]::Abs($textBoxBounds.Y - $buttonBounds.Y) / $Scale
    $bottomDeltaDip = [Math]::Abs(
        ($textBoxBounds.Y + $textBoxBounds.Height) -
        ($buttonBounds.Y + $buttonBounds.Height)) / $Scale
    $gapDip = ($buttonBounds.X - ($textBoxBounds.X + $textBoxBounds.Width)) / $Scale

    $value = ""
    try {
        $valuePattern = [System.Windows.Automation.ValuePattern]$TextBox.GetCurrentPattern(
            [System.Windows.Automation.ValuePattern]::Pattern)
        $value = $valuePattern.Current.Value
    }
    catch {
        $value = ""
    }

    $helpText = $TextBox.Current.HelpText
    $sameVerticalBand = $topDeltaDip -le 2 -and $bottomDeltaDip -le 2
    $inlineWithoutGap = $gapDip -ge -1.5 -and $gapDip -le 2
    $buttonSizeOk = [Math]::Abs($buttonWidthDip - 32) -le 1 -and $buttonHeightDip -ge 31
    $buttonTracksTextBoxHeight = $buttonHeightDip -ge $textBoxHeightDip - 1.5
    $noSecondRow = $buttonBounds.Y -lt ($textBoxBounds.Y + $textBoxBounds.Height - (4 * $Scale))
    # The browse button only carries a 14 DIP non-text-scaled glyph.  Keeping
    # the 32 DIP width while the text box grows is what prevents the glyph from
    # being clipped; the runtime height check proves the hit area grew too.
    $iconFits = $buttonWidthDip -ge 31

    [pscustomobject]@{
        TextBoxName = $TextBox.Current.Name
        ButtonName = $Button.Current.Name
        TextBoxBounds = $textBoxBounds
        ButtonBounds = $buttonBounds
        TextBoxHeightDip = [Math]::Round($textBoxHeightDip, 1)
        ButtonWidthDip = [Math]::Round($buttonWidthDip, 1)
        ButtonHeightDip = [Math]::Round($buttonHeightDip, 1)
        TopDeltaDip = [Math]::Round($topDeltaDip, 1)
        BottomDeltaDip = [Math]::Round($bottomDeltaDip, 1)
        GapDip = [Math]::Round($gapDip, 1)
        Value = $value
        HelpText = $helpText
        ExpectedPath = $ExpectedPath
        NamesOk = $TextBox.Current.Name -eq $ExpectedTextBoxName `
            -and $Button.Current.Name -eq $ExpectedButtonName
        ValueIsFullPath = $value -eq $ExpectedPath
        PathHiddenFromToolTip = -not [string]::Equals($helpText, $ExpectedPath, [System.StringComparison]::Ordinal) `
            -and -not $helpText.Contains($ExpectedPath, [System.StringComparison]::Ordinal)
        SameVerticalBand = $sameVerticalBand
        InlineWithoutGap = $inlineWithoutGap
        ButtonSizeOk = $buttonSizeOk
        ButtonTracksTextBoxHeight = $buttonTracksTextBoxHeight
        NoSecondRow = $noSecondRow
        IconFits = $iconFits
        Ok = $sameVerticalBand `
            -and $inlineWithoutGap `
            -and $buttonSizeOk `
            -and $buttonTracksTextBoxHeight `
            -and $noSecondRow `
            -and $iconFits `
            -and $TextBox.Current.Name -eq $ExpectedTextBoxName `
            -and $Button.Current.Name -eq $ExpectedButtonName `
            -and $value -eq $ExpectedPath `
            -and -not [string]::Equals($helpText, $ExpectedPath, [System.StringComparison]::Ordinal) `
            -and -not $helpText.Contains($ExpectedPath, [System.StringComparison]::Ordinal)
    }
}

function Set-AutomationScrollPercent(
    [System.Windows.Automation.AutomationElement]$Element,
    [double]$VerticalPercent) {
    if ($null -eq $Element) {
        return $false
    }

    try {
        $pattern = [System.Windows.Automation.ScrollPattern]$Element.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
    }
    catch {
        return $false
    }

    if (!$pattern.Current.VerticallyScrollable) {
        return $false
    }

    $pattern.SetScrollPercent(
        [System.Windows.Automation.ScrollPattern]::NoScroll,
        $VerticalPercent)
    Start-Sleep -Milliseconds 600
    $true
}

function Bring-AutomationElementIntoView([System.Windows.Automation.AutomationElement]$Element) {    if ($null -eq $Element) {
        return $false
    }

    try {
        $scrollItem = [System.Windows.Automation.ScrollItemPattern]$Element.GetCurrentPattern(
            [System.Windows.Automation.ScrollItemPattern]::Pattern)
        $scrollItem.ScrollIntoView()
    }
    catch {
    }

    Start-Sleep -Milliseconds 500
    $true
}

function Get-AutomationTreeOrder(    [System.Windows.Automation.AutomationElement]$Root,
    [string[]]$AutomationIds) {
    $all = $Root.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $order = [System.Collections.Generic.List[string]]::new()
    foreach ($element in $all) {
        $id = $element.Current.AutomationId
        if ($AutomationIds -contains $id -and !$order.Contains($id)) {
            $order.Add($id)
        }
    }

    $order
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

$originalHighContrast = Get-HighContrastFlags
$originalClientAreaAnimation = Get-ClientAreaAnimation
$appliedHighContrast = $originalHighContrast
$appliedClientAreaAnimation = $originalClientAreaAnimation

$settingsEnvironmentVariable = "EDETECTION_DESKTOP_SETTINGS_DIR"
$previousSettingsOverride = $env:EDETECTION_DESKTOP_SETTINGS_DIR
$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$sandboxDir = Join-Path $outputFull "sandbox-$timestamp"
$settingsDirectory = Join-Path $sandboxDir "settings"
$settingsPath = Join-Path $settingsDirectory "settings.json"
$inputPath = Join-Path $sandboxDir "very-long-input-directory-name-for-full-path-tooltip-evidence\csv-root"
$outputPath = Join-Path $sandboxDir "very-long-output-directory-name-for-full-path-tooltip-evidence\reports"
$process = $null
$handle = [IntPtr]::Zero
$keyboardTabVerified = $false
$keyboardTabSkipped = $false

try {
    New-Item -ItemType Directory -Force -Path $inputPath | Out-Null
    New-Item -ItemType Directory -Force -Path $outputPath | Out-Null
    New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
    [ordered]@{
        SettingsVersion = 10
        InputDirectory = $inputPath
        OutputDirectory = $outputPath
        SelectedThemeIndex = 0
        SelectedBackdropIndex = 0
        WriteReport = $false
        EnablePoetryStatus = $true
        EnableDesktopNotifications = $false
        EnableNtfyNotifications = $false
        EnableBarkNotifications = $false
        AutoStartOnSignIn = $false
        CloseToTrayOnClose = $true
    } | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

    if ($TextScalePercent -gt 0) {
        New-Item -ItemType Directory -Force -Path $textScaleKey | Out-Null
        New-ItemProperty -Path $textScaleKey -Name $textScaleValueName -Value ([int]$TextScalePercent) -PropertyType DWord -Force | Out-Null
        Send-SettingChangedBroadcast
    }

    if ($HighContrast) {
        Set-HighContrastFlags ([int]($originalHighContrast -bor $HCF_HIGHCONTRASTON))
        $appliedHighContrast = Get-HighContrastFlags
    }

    if ($ReducedMotion) {
        Set-ClientAreaAnimation 0
        $appliedClientAreaAnimation = Get-ClientAreaAnimation
    }

    Start-Sleep -Milliseconds 500

    $env:EDETECTION_DESKTOP_SETTINGS_DIR = $settingsDirectory
    $process = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    $mainWindow = Wait-ForWindowTitle $process.Id "*E-Detection*" $WaitSeconds
    $handle = $mainWindow.Handle
    [DesktopLayoutTextScaleNative]::ShowWindow($handle, 9) | Out-Null

    $dpi = [DesktopLayoutTextScaleNative]::GetDpiForWindow($handle)
    if ($dpi -eq 0) {
        $dpi = 96
    }

    $scale = $dpi / 96.0
    $workArea = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $requestedWidthPhysical = [Math]::Round($Width * $scale)
    $requestedHeightPhysical = [Math]::Round($Height * $scale)
    if ($requestedWidthPhysical -gt $workArea.Width -or $requestedHeightPhysical -gt $workArea.Height) {
        throw "Requested outer window $($Width)x$($Height) DIP exceeds the work area."
    }

    $initialWindowRect = New-Object DesktopLayoutTextScaleNative+RECT
    $initialClientRect = New-Object DesktopLayoutTextScaleNative+RECT
    if (![DesktopLayoutTextScaleNative]::GetWindowRect($handle, [ref]$initialWindowRect) -or
        ![DesktopLayoutTextScaleNative]::GetClientRect($handle, [ref]$initialClientRect)) {
        throw "Failed to read the initial window rectangles."
    }

    $frameWidthPhysical = ($initialWindowRect.Right - $initialWindowRect.Left) -
        ($initialClientRect.Right - $initialClientRect.Left)
    $frameHeightPhysical = ($initialWindowRect.Bottom - $initialWindowRect.Top) -
        ($initialClientRect.Bottom - $initialClientRect.Top)

    [DesktopLayoutTextScaleNative]::MoveWindow(
        $handle,
        $workArea.Left,
        $workArea.Top,
        $requestedWidthPhysical,
        $requestedHeightPhysical,
        $true) | Out-Null
    [DesktopLayoutTextScaleNative]::SetWindowPos(
        $handle,
        $HWND_TOPMOST,
        $workArea.Left,
        $workArea.Top,
        $requestedWidthPhysical,
        $requestedHeightPhysical,
        ($SWP_SHOWWINDOW -bor $SWP_NOACTIVATE)) | Out-Null
    [DesktopLayoutTextScaleNative]::SetForegroundWindow($handle) | Out-Null
    Start-Sleep -Milliseconds 3000

    $windowRect = New-Object DesktopLayoutTextScaleNative+RECT
    $clientRect = New-Object DesktopLayoutTextScaleNative+RECT
    if (![DesktopLayoutTextScaleNative]::GetWindowRect($handle, [ref]$windowRect) -or
        ![DesktopLayoutTextScaleNative]::GetClientRect($handle, [ref]$clientRect)) {
        throw "Failed to read the resized window rectangles."
    }

    $clientOrigin = New-Object DesktopLayoutTextScaleNative+POINT
    if (![DesktopLayoutTextScaleNative]::ClientToScreen($handle, [ref]$clientOrigin)) {
        throw "Failed to map the client rectangle to screen coordinates."
    }

    $clientScreenRect = New-Object DesktopLayoutTextScaleNative+RECT
    $clientScreenRect.Left = $clientOrigin.X
    $clientScreenRect.Top = $clientOrigin.Y
    $clientScreenRect.Right = $clientOrigin.X + $clientRect.Right
    $clientScreenRect.Bottom = $clientOrigin.Y + $clientRect.Bottom

    $actualOuterWidthDip = ($windowRect.Right - $windowRect.Left) / $scale
    $actualOuterHeightDip = ($windowRect.Bottom - $windowRect.Top) / $scale
    $actualClientWidthDip = ($clientRect.Right - $clientRect.Left) / $scale
    $actualClientHeightDip = ($clientRect.Bottom - $clientRect.Top) / $scale
    $expectedClientWidthDip = ($requestedWidthPhysical - $frameWidthPhysical) / $scale
    $expectedClientHeightDip = ($requestedHeightPhysical - $frameHeightPhysical) / $scale

    $outerSizeOk = [Math]::Abs($actualOuterWidthDip - $Width) -le 1.5 `
        -and [Math]::Abs($actualOuterHeightDip - $Height) -le 1.5
    $clientSizeOk = [Math]::Abs($actualClientWidthDip - $expectedClientWidthDip) -le 1 `
        -and [Math]::Abs($actualClientHeightDip - $expectedClientHeightDip) -le 1

    $setupScroll = Get-AutomationElementById $handle "SetupScroll" $WaitSeconds
    $workbenchScroll = Get-AutomationElementById $handle "WorkbenchScroll" $WaitSeconds
    $inputTextBox = Get-AutomationElementById $handle "InputDirectoryTextBox" $WaitSeconds
    $inputButton = Get-AutomationElementById $handle "InputDirectoryButton" $WaitSeconds
    $outputTextBox = Get-AutomationElementById $handle "OutputDirectoryTextBox" $WaitSeconds
    $outputButton = Get-AutomationElementById $handle "OutputDirectoryButton" $WaitSeconds

    $setupBounds = Get-ElementBounds $setupScroll
    $workbenchBounds = Get-ElementBounds $workbenchScroll
    $setupScrollWidthDip = $setupBounds.Width / $scale
    $setupColumnWidthDip = $setupScrollWidthDip + $setupRailChromeDip
    $expectedSetupColumnWidthDip = [Math]::Min(
        340,
        [Math]::Max(300, $actualClientWidthDip * 0.31))
    $setupColumnWidthMatches = [Math]::Abs(
        $setupColumnWidthDip - $expectedSetupColumnWidthDip) -le 2
    $workbenchPaneWidthDip = $workbenchBounds.Width / $scale
    # WorkbenchLayout padding/spacing shrink with compact height and the
    # reduced-width layout.  Deriving the expected pane from the actual setup
    # column keeps the 920x580 minimum and the 960x700/1080x700 checks valid
    # without hard-coding the old 960 DIP-only range.
    $layoutPaddingDip = if ($actualClientHeightDip -lt 620) {
        12
    }
    elseif ($actualClientWidthDip -lt 1100) {
        16
    }
    else {
        24
    }
    $layoutColumnSpacingDip = if ($actualClientHeightDip -lt 620) {
        12
    }
    elseif ($actualClientWidthDip -lt 1100) {
        16
    }
    else {
        20
    }
    $expectedWorkbenchPaneWidthDip = $actualClientWidthDip -
        (2 * $layoutPaddingDip) - $layoutColumnSpacingDip - $expectedSetupColumnWidthDip
    $workbenchPaneMatches = [Math]::Abs(
        $workbenchPaneWidthDip - $expectedWorkbenchPaneWidthDip) -le 8

    $setupScrollState = Get-AutomationScrollState $setupScroll
    $workbenchScrollState = Get-AutomationScrollState $workbenchScroll
    $setupNoHorizontalScroll = $null -ne $setupScrollState -and -not $setupScrollState.HorizontalScrollable
    $workbenchNoHorizontalScroll = $null -ne $workbenchScrollState -and -not $workbenchScrollState.HorizontalScrollable

    $inputPathRowVisible = (Test-ElementOnScreen $inputTextBox $clientScreenRect) `
        -and (Test-ElementOnScreen $inputButton $clientScreenRect)
    if (!$inputPathRowVisible) {
        [void](Bring-AutomationElementIntoView $inputTextBox)
        $inputPathRowVisible = (Test-ElementOnScreen $inputTextBox $clientScreenRect) `
            -and (Test-ElementOnScreen $inputButton $clientScreenRect)
    }

    $inputScreenshotPath = Join-Path $outputFull "layout-textscale-$($Width)x$($Height)-input-$timestamp.png"
    $inputPathRow = Get-InlinePathRowState `
        $inputTextBox $inputButton "输入目录" "选择输入目录" $inputPath $scale

    $outputPathRowVisible = (Test-ElementOnScreen $outputTextBox $clientScreenRect) `
        -and (Test-ElementOnScreen $outputButton $clientScreenRect)
    if (!$outputPathRowVisible) {
        [void](Bring-AutomationElementIntoView $outputTextBox)
        $outputPathRowVisible = (Test-ElementOnScreen $outputTextBox $clientScreenRect) `
            -and (Test-ElementOnScreen $outputButton $clientScreenRect)
    }

    $outputScreenshotPath = Join-Path $outputFull "layout-textscale-$($Width)x$($Height)-output-$timestamp.png"
    Save-WindowScreenshot $handle $outputScreenshotPath

    $outputPathRow = Get-InlinePathRowState `
        $outputTextBox $outputButton "报告目录" "选择报告目录" $outputPath $scale

    # The first frame can report the input row while the setup scroll is still
    # settling from start-up.  Reset to the top and measure it again so the
    # assertion sees the same steady layout as the output row.
    [void](Set-AutomationScrollPercent $setupScroll 0)
    Start-Sleep -Milliseconds 500
    $inputPathRowVisible = (Test-ElementOnScreen $inputTextBox $clientScreenRect) `
        -and (Test-ElementOnScreen $inputButton $clientScreenRect)
    $inputPathRow = Get-InlinePathRowState `
        $inputTextBox $inputButton "输入目录" "选择输入目录" $inputPath $scale
    Save-WindowScreenshot $handle $inputScreenshotPath

    $pathRowsOk = $inputPathRow.Ok -and $outputPathRow.Ok
    $textBoxesGrew = $inputPathRow.TextBoxHeightDip -gt 32 -and $outputPathRow.TextBoxHeightDip -gt 32
    $pathRowsVisible = $inputPathRowVisible -and $outputPathRowVisible

    $treeOrder = Get-AutomationTreeOrder $setupScroll @(
        "InputDirectoryTextBox",
        "InputDirectoryButton",
        "OutputDirectoryTextBox",
        "OutputDirectoryButton"
    )
    $treeOrderOk = $treeOrder.Count -eq 4 `
        -and $treeOrder[0] -eq "InputDirectoryTextBox" `
        -and $treeOrder[1] -eq "InputDirectoryButton" `
        -and $treeOrder[2] -eq "OutputDirectoryTextBox" `
        -and $treeOrder[3] -eq "OutputDirectoryButton"

    $foreground = [DesktopLayoutTextScaleNative]::GetForegroundWindow()
    if ($foreground -ne $handle) {
        try {
            $rootElement = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
            $rootElement.SetFocus()
        }
        catch {
        }

        [DesktopLayoutTextScaleNative]::SetForegroundWindow($handle) | Out-Null
        Start-Sleep -Milliseconds 400
        $foreground = [DesktopLayoutTextScaleNative]::GetForegroundWindow()
    }

    if ($foreground -eq $handle) {
        try {
            $inputTextBox.SetFocus()
            Start-Sleep -Milliseconds 250
            [System.Windows.Forms.SendKeys]::SendWait("{TAB}")
            Start-Sleep -Milliseconds 300
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $keyboardTabVerified = $null -ne $focused `
                -and $focused.Current.AutomationId -eq "InputDirectoryButton"
        }
        catch {
            $keyboardTabVerified = $false
        }
    }
    else {
        $keyboardTabSkipped = $true
    }

    # At 200% text the shell's effective width is half the window.  Verify the
    # status band gives the status text the room, the detail card layout keeps
    # every header/filter inside the pane, the runtime log filter wraps under
    # its search box, and report history stays usable in its new third tab.
    $statusTextElement = Get-AutomationElementById $handle "StatusBandStatusText" $WaitSeconds
    $statusTextBounds = Get-ElementBounds $statusTextElement
    $statusTextVisible = Test-ElementOnScreen $statusTextElement $clientScreenRect
    $statusTextWidthDip = $statusTextBounds.Width / $scale
    $statusTextPriorityOk = $statusTextVisible `
        -and $statusTextWidthDip -ge ($actualClientWidthDip * 0.6)
    $poetryElement = Find-AutomationElementByIdOrNull $handle "StatusBandPoetry" 2
    # In the folded state the panel must be Collapsed, not merely zero-width:
    # a zero-width element would still be enumerated by a screen reader.
    $poetryFolded = $null -eq $poetryElement -or $poetryElement.Current.IsOffscreen

    $workbenchRight = $workbenchBounds.X + $workbenchBounds.Width
    $detailTabSelected = Select-WorkbenchTab $handle "异常明细" $WaitSeconds
    $sortSeverityElement = Wait-ForAutomationElement $handle "按等级排序" $WaitSeconds
    $sortIssueElement = Wait-ForAutomationElement $handle "按异常排序" $WaitSeconds
    $sortDeviceElement = Wait-ForAutomationElement $handle "按设备排序" $WaitSeconds
    [void](Bring-AutomationElementIntoView $sortDeviceElement)
    Start-Sleep -Milliseconds 300
    $sortSeverityBounds = Get-ElementBounds $sortSeverityElement
    $sortIssueBounds = Get-ElementBounds $sortIssueElement
    $sortDeviceBounds = Get-ElementBounds $sortDeviceElement
    $detailHeaderReflowed = [Math]::Abs($sortSeverityBounds.Y - $sortIssueBounds.Y) -le (12 * $scale) `
        -and $sortDeviceBounds.Y -gt ($sortSeverityBounds.Y + (8 * $scale))
    $detailHeaderFits = ($sortSeverityBounds.X + $sortSeverityBounds.Width) -le ($workbenchRight + 1) `
        -and ($sortIssueBounds.X + $sortIssueBounds.Width) -le ($workbenchRight + 1) `
        -and ($sortDeviceBounds.X + $sortDeviceBounds.Width) -le ($workbenchRight + 1)
    # detail_output defaults to false in this sandbox, so the value sort header
    # must be collapsed instead of reserving an empty fourth column at 200%.
    $detailValueHeader = Find-AutomationElementByIdOrNull $handle "DetailHeaderValueButton" 2
    $detailValueColumnHidden = $null -eq $detailValueHeader -or $detailValueHeader.Current.IsOffscreen

    $detailSearchBox = Get-AutomationElementById $handle "DetailSearchBox" $WaitSeconds
    [void](Bring-AutomationElementIntoView $detailSearchBox)
    Start-Sleep -Milliseconds 300
    $detailSearchBounds = Get-ElementBounds $detailSearchBox
    $severityFilter = Find-AutomationElementByIdOrNull $handle "SeverityFilter" 2
    if ($null -eq $severityFilter) {
        $severityFilter = Wait-ForAutomationElement $handle "筛选异常等级" $WaitSeconds
    }

    $issueFilter = Find-AutomationElementByIdOrNull $handle "IssueTypeFilter" 2
    if ($null -eq $issueFilter) {
        $issueFilter = Wait-ForAutomationElement $handle "筛选异常类型" $WaitSeconds
    }

    $clearDetailFiltersElement = Find-AutomationElementByIdOrNull $handle "ClearDetailFiltersButton" 2
    if ($null -eq $clearDetailFiltersElement) {
        $clearDetailFiltersElement = Wait-ForAutomationElement $handle "清除筛选" $WaitSeconds
    }
    $severityFilterBounds = Get-ElementBounds $severityFilter
    $issueFilterBounds = Get-ElementBounds $issueFilter
    $clearFilterBounds = Get-ElementBounds $clearDetailFiltersElement
    $detailFilterWrapped = $detailSearchBounds.Y + (8 * $scale) -lt $severityFilterBounds.Y `
        -and [Math]::Abs($severityFilterBounds.Y - $issueFilterBounds.Y) -le (12 * $scale) `
        -and [Math]::Abs($severityFilterBounds.Y - $clearFilterBounds.Y) -le (12 * $scale)
    $detailFilterNoOverlap = -not (Test-BoundsOverlap $severityFilterBounds $issueFilterBounds) `
        -and -not (Test-BoundsOverlap $issueFilterBounds $clearFilterBounds) `
        -and -not (Test-BoundsOverlap $severityFilterBounds $clearFilterBounds) `
        -and ($detailSearchBounds.Y + $detailSearchBounds.Height) -le ($severityFilterBounds.Y + 1)
    $detailFilterFits = $detailSearchBounds.X -ge ($workbenchBounds.X - 1) `
        -and ($detailSearchBounds.X + $detailSearchBounds.Width) -le ($workbenchRight + 1) `
        -and ($severityFilterBounds.X + $severityFilterBounds.Width) -le ($workbenchRight + 1) `
        -and ($issueFilterBounds.X + $issueFilterBounds.Width) -le ($workbenchRight + 1) `
        -and ($clearFilterBounds.X + $clearFilterBounds.Width) -le ($workbenchRight + 1) `
        -and ($detailSearchBounds.X + $detailSearchBounds.Width) -ge ($clearFilterBounds.X + $clearFilterBounds.Width - (8 * $scale))
    $detailScreenshotPath = Join-Path $outputFull "layout-textscale-$($Width)x$($Height)-detail-$timestamp.png"
    Save-WindowScreenshot $handle $detailScreenshotPath

    $runtimeTabSelected = Select-WorkbenchTab $handle "运行记录" $WaitSeconds
    $runtimeSearchBox = Get-AutomationElementById $handle "RuntimeLogSearchBox" $WaitSeconds
    $runtimeKindFilter = Get-AutomationElementById $handle "RuntimeLogKindFilter" $WaitSeconds
    [void](Bring-AutomationElementIntoView $runtimeSearchBox)
    Start-Sleep -Milliseconds 300
    $runtimeSearchBounds = Get-ElementBounds $runtimeSearchBox
    $runtimeKindBounds = Get-ElementBounds $runtimeKindFilter
    $runtimeFilterTwoRows = $runtimeSearchBounds.Y + (8 * $scale) -lt $runtimeKindBounds.Y
    $runtimeFilterFits = ($runtimeSearchBounds.X + $runtimeSearchBounds.Width) -le ($workbenchRight + 1) `
        -and ($runtimeKindBounds.X + $runtimeKindBounds.Width) -le ($workbenchRight + 1)

    $reportHistoryTabSelected = Select-WorkbenchTab $handle "报告历史" $WaitSeconds
    $reportSearchBox = Get-AutomationElementById $handle "ReportHistorySearchBox" $WaitSeconds
    $reportFilterCombo = Get-AutomationElementById $handle "ReportHistoryFilterComboBox" $WaitSeconds
    $reportClearButton = Get-AutomationElementById $handle "ClearRecentReportsButton" $WaitSeconds
    [void](Bring-AutomationElementIntoView $reportSearchBox)
    Start-Sleep -Milliseconds 300
    $reportSearchBounds = Get-ElementBounds $reportSearchBox
    $reportFilterBounds = Get-ElementBounds $reportFilterCombo
    $reportClearBounds = Get-ElementBounds $reportClearButton
    $reportFilterWrapped = $reportSearchBounds.Y + (8 * $scale) -lt $reportFilterBounds.Y
    $reportHistoryFits = ($reportSearchBounds.X + $reportSearchBounds.Width) -le ($workbenchRight + 1) `
        -and ($reportFilterBounds.X + $reportFilterBounds.Width) -le ($workbenchRight + 1) `
        -and ($reportClearBounds.X + $reportClearBounds.Width) -le ($workbenchRight + 1)
    [void](Set-AutomationScrollPercent $workbenchScroll 100)
    Start-Sleep -Milliseconds 400
    $reportHistoryEmptyElement = Find-AutomationElementByIdOrNull $handle "ReportHistoryEmptyState" 3
    $reportHistoryEmptyVisible = $null -ne $reportHistoryEmptyElement `
        -and (Test-ElementOnScreen $reportHistoryEmptyElement $clientScreenRect)
    $reportHistoryScreenshotPath = Join-Path $outputFull "layout-textscale-$($Width)x$($Height)-report-history-$timestamp.png"
    Save-WindowScreenshot $handle $reportHistoryScreenshotPath

    # The Settings header must fold the same poem at the same effective width.
    # Open/close it through the title-bar actions so the check uses the same
    # shared visibility decision as the workbench.
    $gear = Get-AutomationElementById $handle "SettingsTitleBarButton" $WaitSeconds
    $gear.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void](Get-AutomationElementById $handle "SettingsPageTitle" $WaitSeconds)
    Start-Sleep -Milliseconds 700
    $settingsPoetryElement = Find-AutomationElementByIdOrNull $handle "PoetryStatusText" 2
    $settingsPoetryFolded = $null -eq $settingsPoetryElement -or $settingsPoetryElement.Current.IsOffscreen
    $settingsScreenshotPath = Join-Path $outputFull "layout-textscale-$($Width)x$($Height)-settings-$timestamp.png"
    Save-WindowScreenshot $handle $settingsScreenshotPath
    $settingsBack = Get-AutomationElementById $handle "SettingsBackButton" $WaitSeconds
    $settingsBack.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void](Get-AutomationElementById $handle "StatusBandStatusText" $WaitSeconds)
    Start-Sleep -Milliseconds 700

    $workbenchCompactOk = $statusTextPriorityOk `
        -and $poetryFolded `
        -and $settingsPoetryFolded `
        -and $detailTabSelected `
        -and $detailHeaderReflowed `
        -and $detailHeaderFits `
        -and $detailValueColumnHidden `
        -and $detailFilterWrapped `
        -and $detailFilterNoOverlap `
        -and $detailFilterFits `
        -and $runtimeTabSelected `
        -and $runtimeFilterTwoRows `
        -and $runtimeFilterFits `
        -and $reportHistoryTabSelected `
        -and $reportFilterWrapped `
        -and $reportHistoryFits `
        -and $reportHistoryEmptyVisible

    $screenshotPath = $inputScreenshotPath

    $layoutOk = $outerSizeOk `
        -and $clientSizeOk `
        -and $setupColumnWidthMatches `
        -and $workbenchPaneMatches `
        -and $setupNoHorizontalScroll `
        -and $workbenchNoHorizontalScroll `
        -and $pathRowsOk `
        -and $textBoxesGrew `
        -and $pathRowsVisible `
        -and $treeOrderOk `
        -and $workbenchCompactOk `
        -and ($keyboardTabVerified -or $keyboardTabSkipped)

    $resultPath = Join-Path $outputFull "layout-textscale-smoke-$($Width)x$($Height)-$timestamp.json"
    [pscustomobject]@{
        AppPath = $appFull
        ProcessId = $process.Id
        WindowTitle = $mainWindow.Title
        Dpi = $dpi
        RequestedOuterWidthDip = $Width
        RequestedOuterHeightDip = $Height
        ActualOuterWidthDip = [Math]::Round($actualOuterWidthDip, 1)
        ActualOuterHeightDip = [Math]::Round($actualOuterHeightDip, 1)
        FrameWidthDip = [Math]::Round($frameWidthPhysical / $scale, 1)
        FrameHeightDip = [Math]::Round($frameHeightPhysical / $scale, 1)
        ActualClientWidthDip = [Math]::Round($actualClientWidthDip, 1)
        ActualClientHeightDip = [Math]::Round($actualClientHeightDip, 1)
        ExpectedClientWidthDip = [Math]::Round($expectedClientWidthDip, 1)
        ExpectedClientHeightDip = [Math]::Round($expectedClientHeightDip, 1)
        OuterSizeOk = $outerSizeOk
        ClientSizeOk = $clientSizeOk
        TextScalePercent = $TextScalePercent
        HighContrastRequested = [bool]$HighContrast
        OriginalHighContrast = $originalHighContrast
        AppliedHighContrast = $appliedHighContrast
        ReducedMotionRequested = [bool]$ReducedMotion
        OriginalClientAreaAnimation = $originalClientAreaAnimation
        AppliedClientAreaAnimation = $appliedClientAreaAnimation
        SetupScrollWidthDip = [Math]::Round($setupScrollWidthDip, 1)
        SetupColumnWidthDip = [Math]::Round($setupColumnWidthDip, 1)
        ExpectedSetupColumnWidthDip = [Math]::Round($expectedSetupColumnWidthDip, 1)
        SetupColumnWidthMatches = $setupColumnWidthMatches
        WorkbenchPaneWidthDip = [Math]::Round($workbenchPaneWidthDip, 1)
        ExpectedWorkbenchPaneWidthDip = [Math]::Round($expectedWorkbenchPaneWidthDip, 1)
        WorkbenchPaneMatches = $workbenchPaneMatches
        SetupNoHorizontalScroll = $setupNoHorizontalScroll
        WorkbenchNoHorizontalScroll = $workbenchNoHorizontalScroll
        PathRowsVisible = $pathRowsVisible
        PathRowsOk = $pathRowsOk
        TextBoxesGrew = $textBoxesGrew
        InputPathRow = $inputPathRow
        OutputPathRow = $outputPathRow
        AutomationTreeOrder = @($treeOrder)
        TreeOrderOk = $treeOrderOk
        KeyboardTabVerified = $keyboardTabVerified
        KeyboardTabSkipped = $keyboardTabSkipped
        StatusTextVisible = $statusTextVisible
        StatusTextWidthDip = [Math]::Round($statusTextWidthDip, 1)
        StatusTextPriorityOk = $statusTextPriorityOk
        PoetryFolded = $poetryFolded
        SettingsPoetryFolded = $settingsPoetryFolded
        SettingsScreenshotPath = $settingsScreenshotPath
        DetailTabSelected = $detailTabSelected
        DetailHeaderReflowed = $detailHeaderReflowed
        DetailHeaderFits = $detailHeaderFits
        DetailValueColumnHidden = $detailValueColumnHidden
        SortSeverityBounds = $sortSeverityBounds
        SortIssueBounds = $sortIssueBounds
        SortDeviceBounds = $sortDeviceBounds
        WorkbenchRightPhysical = [Math]::Round($workbenchRight, 1)
        DetailFilterWrapped = $detailFilterWrapped
        DetailFilterNoOverlap = $detailFilterNoOverlap
        DetailFilterFits = $detailFilterFits
        ClearFilterBounds = $clearFilterBounds
        RuntimeTabSelected = $runtimeTabSelected
        RuntimeFilterTwoRows = $runtimeFilterTwoRows
        RuntimeFilterFits = $runtimeFilterFits
        ReportHistoryTabSelected = $reportHistoryTabSelected
        ReportFilterWrapped = $reportFilterWrapped
        ReportHistoryFits = $reportHistoryFits
        ReportHistoryEmptyVisible = $reportHistoryEmptyVisible
        WorkbenchCompactOk = $workbenchCompactOk
        ScreenshotPath = $screenshotPath
        DetailScreenshotPath = $detailScreenshotPath
        ReportHistoryScreenshotPath = $reportHistoryScreenshotPath
        OutputScreenshotPath = $outputScreenshotPath
        Status = if ($layoutOk) { "Passed" } else { "Failed" }
        Passed = $layoutOk
        CapturedAt = (Get-Date).ToString("o")
    } | ConvertTo-Json -Depth 6 | Set-Content -Path $resultPath -Encoding UTF8

    if (!$outerSizeOk -or !$clientSizeOk) {
        throw "Layout text-scale smoke failed: outer/client size is $([Math]::Round($actualOuterWidthDip, 1))x$([Math]::Round($actualOuterHeightDip, 1)) / $([Math]::Round($actualClientWidthDip, 1))x$([Math]::Round($actualClientHeightDip, 1)) DIP."
    }

    if (!$setupColumnWidthMatches) {
        throw "Layout text-scale smoke failed: setup column $([Math]::Round($setupColumnWidthDip, 1)) DIP, expected $([Math]::Round($expectedSetupColumnWidthDip, 1)) DIP."
    }

    if (!$workbenchPaneMatches -or !$workbenchNoHorizontalScroll -or !$setupNoHorizontalScroll) {
        throw "Layout text-scale smoke failed: workbench pane is $([Math]::Round($workbenchPaneWidthDip, 1)) DIP or a pane scrolls horizontally."
    }

    if (!$pathRowsVisible -or !$pathRowsOk) {
        throw "Layout text-scale smoke failed: a path row is clipped or no longer inline (input=$($inputPathRow | ConvertTo-Json -Compress), output=$($outputPathRow | ConvertTo-Json -Compress))."
    }

    if (!$textBoxesGrew) {
        throw "Layout text-scale smoke failed: the path text boxes did not grow at $($TextScalePercent)% text (input=$($inputPathRow.TextBoxHeightDip), output=$($outputPathRow.TextBoxHeightDip) DIP)."
    }

    if (!$treeOrderOk) {
        throw "Layout text-scale smoke failed: setup traversal order is $($treeOrder -join ', ')."
    }

    if (!$statusTextPriorityOk) {
        throw "Layout text-scale smoke failed: status text is not visible or too narrow at $($TextScalePercent)% text (visible=$statusTextVisible, width=$([Math]::Round($statusTextWidthDip, 1)) DIP)."
    }

    if (!$poetryFolded) {
        throw "Layout text-scale smoke failed: the poetry panel still claims status-band width at $($TextScalePercent)% text."
    }

    if (!$settingsPoetryFolded) {
        throw "Layout text-scale smoke failed: the Settings header still shows the poetry panel at $($TextScalePercent)% text."
    }

    if (!$detailTabSelected -or !$detailHeaderReflowed -or !$detailHeaderFits) {
        throw "Layout text-scale smoke failed: detail headers do not reflow inside the pane (selected=$detailTabSelected, reflowed=$detailHeaderReflowed, fit=$detailHeaderFits)."
    }

    if (!$detailValueColumnHidden) {
        throw "Layout text-scale smoke failed: the anomaly-value sort header still occupies the pane while detail_output is off."
    }

    if (!$detailFilterWrapped -or !$detailFilterNoOverlap -or !$detailFilterFits) {
        throw "Layout text-scale smoke failed: detail filters do not wrap without overlap inside the pane (wrapped=$detailFilterWrapped, noOverlap=$detailFilterNoOverlap, fit=$detailFilterFits)."
    }

    if (!$runtimeTabSelected -or !$runtimeFilterTwoRows -or !$runtimeFilterFits) {
        throw "Layout text-scale smoke failed: runtime log filters do not use the two-row layout (selected=$runtimeTabSelected, twoRows=$runtimeFilterTwoRows, fit=$runtimeFilterFits)."
    }

    if (!$reportHistoryTabSelected -or !$reportFilterWrapped -or !$reportHistoryFits) {
        throw "Layout text-scale smoke failed: report history tab is not usable (selected=$reportHistoryTabSelected, wrapped=$reportFilterWrapped, fit=$reportHistoryFits)."
    }

    if (!$reportHistoryEmptyVisible) {
        throw "Layout text-scale smoke failed: the empty report history state is not visible."
    }

    if (!$keyboardTabVerified -and !$keyboardTabSkipped) {
        throw "Layout text-scale smoke failed: Tab from the input path text box did not land on its browse button."
    }

    Write-Host "Layout text-scale smoke passed at outer $($Width)x$($Height) DIP, client $([Math]::Round($actualClientWidthDip, 1))x$([Math]::Round($actualClientHeightDip, 1)) DIP, $($TextScalePercent)% text, DPI $($dpi): $resultPath"
}
finally {
    if ($handle -ne [IntPtr]::Zero -and $process -ne $null -and !$process.HasExited) {
        [DesktopLayoutTextScaleNative]::SetWindowPos(
            $handle,
            $HWND_NOTOPMOST,
            0,
            0,
            0,
            0,
            0x0001 -bor 0x0002) | Out-Null
    }

    if ($process -ne $null -and !$process.HasExited) {
        $process.CloseMainWindow() | Out-Null
        Start-Sleep -Seconds 2
        if (!$process.HasExited) {
            Stop-Process -Id $process.Id -Force
        }
    }

    if ($HighContrast) {
        Set-HighContrastFlags $originalHighContrast
    }

    if ($ReducedMotion) {
        Set-ClientAreaAnimation $originalClientAreaAnimation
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

    if (Test-Path -LiteralPath $sandboxDir) {
        Remove-Item -LiteralPath $sandboxDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
