[CmdletBinding()]
param(
    [string]$PackagePath = "",

    [string]$AppPath = "",

    [string]$OutputDirectory = "",

    [int]$Width = 1600,

    [int]$Height = 1000,

    [int]$WaitSeconds = 20
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptDir "DesktopUiAutomation.ps1")
$repoRoot = Resolve-Path (Join-Path $scriptDir "..\..")

function Find-AutomationIdElement {
    param(
        [IntPtr]$RootHandle,
        [string]$AutomationId
    )

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
        $AutomationId)
    return $root.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        $condition)
}

if (![string]::IsNullOrWhiteSpace($PackagePath) -and [string]::IsNullOrWhiteSpace($AppPath)) {
    $packageFull = [System.IO.Path]::GetFullPath((Resolve-Path $PackagePath).Path)
    $AppPath = Join-Path $packageFull "EDetection.exe"
}

if ([string]::IsNullOrWhiteSpace($AppPath)) {
    $localAppPath = Join-Path $scriptDir "EDetection.exe"
    $AppPath = if (Test-Path $localAppPath) {
        $localAppPath
    }
    else {
        Join-Path $repoRoot "artifacts\desktop\win-x64\publish\EDetection.exe"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = if (Test-Path (Join-Path $scriptDir "EDetection.exe")) {
        Join-Path $scriptDir "smoke-results\run-completion"
    }
    else {
        Join-Path $repoRoot "artifacts\desktop\run-completion-smoke"
    }
}

$appFull = [System.IO.Path]::GetFullPath((Resolve-Path $AppPath).Path)
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputFull | Out-Null

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$sandboxDir = Join-Path $outputFull "sandbox-$timestamp"
$inputDir = Join-Path $sandboxDir "input"
New-Item -ItemType Directory -Force -Path $inputDir | Out-Null
Set-Content -Path (Join-Path $inputDir "demo.csv") -Value "time,Uab`n0,320`n" -Encoding UTF8

$settingsDirectory = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) "E-Detection\Desktop"
$settingsPath = Join-Path $settingsDirectory "settings.json"
$settingsExisted = Test-Path $settingsPath
$settingsBackup = $null
if ($settingsExisted) {
    $settingsBackup = Get-Content -Path $settingsPath -Raw
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class DesktopRunCompletionSmokeNative
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);
}
"@

$process = $null

try {
    New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
    [pscustomobject]@{
        InputDirectory = $inputDir
        OutputDirectory = ""
        ConfigPath = "config.json"
        WriteReport = $false
        CloseToTrayOnClose = $false
        StartMinimizedToTray = $false
        AutoStartOnSignIn = $false
        EnableDesktopNotifications = $false
        SelectedThemeIndex = 0
        SelectedBackdropIndex = 0
        RecentReports = @()
    } | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

    $process = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    $mainWindow = Wait-ForWindowTitle $process.Id "*E-Detection*" $WaitSeconds
    [DesktopRunCompletionSmokeNative]::ShowWindow($mainWindow.Handle, 9) | Out-Null

    $dpi = [DesktopRunCompletionSmokeNative]::GetDpiForWindow($mainWindow.Handle)
    if ($dpi -eq 0) {
        $dpi = 96
    }

    $scale = $dpi / 96.0
    $requestedPhysicalWidth = [Math]::Ceiling($Width * $scale)
    $requestedPhysicalHeight = [Math]::Ceiling($Height * $scale)
    $workArea = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
    $targetWidth = [Math]::Min($requestedPhysicalWidth, $workArea.Width)
    $targetHeight = [Math]::Min($requestedPhysicalHeight, $workArea.Height)
    [DesktopRunCompletionSmokeNative]::MoveWindow($mainWindow.Handle, $workArea.Left, $workArea.Top, $targetWidth, $targetHeight, $true) | Out-Null
    [DesktopRunCompletionSmokeNative]::SetForegroundWindow($mainWindow.Handle) | Out-Null
    Start-Sleep -Milliseconds 500

    $startAction = Invoke-AutomationElement $mainWindow.Handle "开始检测" 2
    if ($startAction -eq $null) {
        # There is no F5 accelerator; sending one only produced a misleading
        # "passed" record for a run that never started.
        throw "开始检测 button was not found, so the run could not be started."
    }

    $sawPreparingFrame = $false
    $sawCompletingFrame = $false
    $sawRunningFrame = $false
    $sawCompletedFrame = $false
    $frameDeadline = (Get-Date).AddSeconds($WaitSeconds)
    while ((Get-Date) -lt $frameDeadline) {
        $progressBar = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "RunTelemetryProgressBar"
        $progressDetail = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "RunTelemetryProgressDetailText"
        $currentFile = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "RunTelemetryCurrentFileText"
        $topStatus = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "StatusBandStatusText"

        $progressDetailText = if ($null -ne $progressDetail) { $progressDetail.Current.Name } else { "" }
        $currentFileText = if ($null -ne $currentFile) { $currentFile.Current.Name } else { "" }
        $topStatusText = if ($null -ne $topStatus) { $topStatus.Current.Name } else { "" }

        if ($null -ne $progressBar -and !$progressBar.Current.IsOffscreen) {
            $sawRunningFrame = $true
        }

        if ($progressDetailText -match "准备中" -or $currentFileText -match "准备中") {
            $sawPreparingFrame = $true
        }

        if ($progressDetailText -match "汇总中" -or $topStatusText -match "正在完成" -or $currentFileText -match "正在完成") {
            $sawCompletingFrame = $true
        }

        if ($topStatusText -eq "检测完成") {
            $sawCompletedFrame = $true
            break
        }

        Start-Sleep -Milliseconds 50
    }

    if (!$sawCompletedFrame) {
        throw "The run never reached the completed top-status copy."
    }

    Start-Sleep -Milliseconds 300
    $finalTopStatusElement = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "StatusBandStatusText"
    $finalTopStatusText = if ($null -ne $finalTopStatusElement) { $finalTopStatusElement.Current.Name } else { "" }
    $completionTitleElement = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "CompletionActionTitle"
    $completionBodyElement = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "CompletionActionBody"
    $badgeElement = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "StatusBandStatusBadge"

    if ($null -ne $completionTitleElement -or $null -ne $completionBodyElement) {
        throw "The completed run still exposed the duplicate completion summary card."
    }

    $badgeText = if ($null -ne $badgeElement) { $badgeElement.Current.Name } else { "" }
    if ($badgeText -eq "待开始") {
        throw "WriteReport=false still showed the stale 待开始 badge after completion."
    }

    $copySummaryAction = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "CopyCompletionSummaryButton"
    $openReportAction = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "OpenCompletionReportButton"
    $completionButtonNames = @()
    if ($null -ne $copySummaryAction) { $completionButtonNames += $copySummaryAction.Current.Name }
    if ($null -ne $openReportAction) { $completionButtonNames += $openReportAction.Current.Name }
    if ($completionButtonNames.Count -ne 2 -or
        $completionButtonNames -notcontains "复制摘要" -or
        $completionButtonNames -notcontains "打开报告") {
        throw "Completion card buttons were '$($completionButtonNames -join ', ')'; expected only 复制摘要 and 打开报告."
    }

    foreach ($removedAction in @("所在目录", "定位首个异常", "复制状态详情")) {
        $condition = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty,
            $removedAction)
        $removedElement = [System.Windows.Automation.AutomationElement]::FromHandle($mainWindow.Handle).FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            $condition)
        if ($null -ne $removedElement) {
            throw "Removed workbench action '$removedAction' is still present."
        }
    }

    # Completion keeps the telemetry panel visible with final values: progress,
    # speed and elapsed time are the product differentiator, not a duplicate
    # anomaly summary that is already shown in the metric cards above.
    $finalProgress = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "RunTelemetryProgressDetailText"
    $finalElapsed = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "RunTelemetryElapsedText"
    $finalSpeed = Find-AutomationIdElement -RootHandle $mainWindow.Handle -AutomationId "RunTelemetrySpeedText"
    foreach ($telemetryElement in @($finalProgress, $finalElapsed, $finalSpeed)) {
        if ($null -eq $telemetryElement -or $telemetryElement.Current.IsOffscreen) {
            throw "Completion telemetry is not visible; expected progress, speed and elapsed values."
        }
    }

    $finalProgressText = $finalProgress.Current.Name
    if ($finalProgressText -notmatch "100%") {
        throw "Completion progress was '$finalProgressText'; expected a final 100% value."
    }

    if ([string]::IsNullOrWhiteSpace($finalElapsed.Current.Name) -or
        [string]::IsNullOrWhiteSpace($finalSpeed.Current.Name)) {
        throw "Completion telemetry left the speed or elapsed value empty."
    }

    if ($finalTopStatusText -ne "检测完成") {
        throw "Top status after completion was '$finalTopStatusText' instead of 检测完成."
    }

    $resultPath = Join-Path $outputFull "run-completion-smoke-$timestamp.json"
    [pscustomobject]@{
        AppPath = $appFull
        ProcessId = $process.Id
        MainWindowTitle = $mainWindow.Title
        InputDirectory = $inputDir
        FinalTopStatusText = $finalTopStatusText
        StatusBadgeText = $badgeText
        CompletionButtons = $completionButtonNames
        FinalProgressText = $finalProgressText
        FinalSpeedText = $finalSpeed.Current.Name
        FinalElapsedText = $finalElapsed.Current.Name
        SawPreparingFrame = $sawPreparingFrame
        SawCompletingFrame = $sawCompletingFrame
        SawRunningFrame = $sawRunningFrame
        TelemetryCollapsed = $false
        CompletionSummaryRemoved = $true
        CopySummaryAction = $copySummaryAction.Current.Name
        OpenReportAction = $openReportAction.Current.Name
        Dpi = $dpi
        RequestedDipWidth = $Width
        RequestedDipHeight = $Height
        TargetWidth = $targetWidth
        TargetHeight = $targetHeight
        Trigger = "UI Automation InvokePattern on 开始检测 with a one-file CSV input"
        Passed = $true
        CapturedAt = (Get-Date).ToString("o")
    } | ConvertTo-Json | Set-Content -Path $resultPath -Encoding UTF8

    Write-Host "Run-completion smoke passed: $resultPath"
}
finally {
    if ($process -ne $null -and !$process.HasExited) {
        $process.CloseMainWindow() | Out-Null
        Start-Sleep -Seconds 2
        if (!$process.HasExited) {
            Stop-Process -Id $process.Id -Force
        }
    }

    if ($settingsExisted) {
        New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
        Set-Content -Path $settingsPath -Value $settingsBackup -Encoding UTF8
    }
    elseif (Test-Path $settingsPath) {
        Remove-Item -LiteralPath $settingsPath -Force
    }
}
