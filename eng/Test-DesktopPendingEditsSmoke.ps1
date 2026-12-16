[CmdletBinding()]
param(
    [string]$PackagePath = "",

    [string]$AppPath = "",

    [string]$OutputDirectory = "",

    [int]$WaitSeconds = 12
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptDir "..")
. (Join-Path $repoRoot "desktop\scripts\DesktopUiAutomation.ps1")

if (![string]::IsNullOrWhiteSpace($PackagePath) -and [string]::IsNullOrWhiteSpace($AppPath)) {
    $packageFull = [System.IO.Path]::GetFullPath((Resolve-Path $PackagePath).Path)
    $AppPath = Join-Path $packageFull "E-Detection.exe"
}

if ([string]::IsNullOrWhiteSpace($AppPath)) {
    $localAppPath = Join-Path $scriptDir "E-Detection.exe"
    $AppPath = if (Test-Path $localAppPath) {
        $localAppPath
    }
    else {
        Join-Path $repoRoot "artifacts\desktop\win-x64\publish\E-Detection.exe"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = if (Test-Path (Join-Path $scriptDir "E-Detection.exe")) {
        Join-Path $scriptDir "smoke-results\pending-edits"
    }
    else {
        Join-Path $repoRoot "artifacts\desktop\pending-edits-smoke"
    }
}

$appFull = [System.IO.Path]::GetFullPath((Resolve-Path $AppPath).Path)
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputFull | Out-Null

$settingsDirectory = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)) "E-Detection\Desktop"
$settingsPath = Join-Path $settingsDirectory "settings.json"
$settingsExisted = Test-Path $settingsPath
$settingsBackup = $null
if ($settingsExisted) {
    $settingsBackup = Get-Content -Path $settingsPath -Raw
}

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class DesktopPendingEditsSmokeNative
{
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
}
"@

function Wait-ForProcessExit([System.Diagnostics.Process]$Process, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $Process.Refresh()
        if ($Process.HasExited) {
            return
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for process $($Process.Id) to exit."
}

function Wait-ForWindowHidden([int]$ProcessId, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $window = Get-ProcessWindows $ProcessId | Where-Object { $_.Title -like "*E-Detection*" } | Select-Object -First 1
        if ($null -eq $window) {
            return
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for the E-Detection window to hide."
}

function Get-ElementByName([IntPtr]$RootHandle, [string]$Name, [int]$TimeoutSeconds) {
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

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for automation element '$Name'."
}

function Get-EditByName([IntPtr]$RootHandle, [string]$Name, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty,
            $Name)),
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Edit)))

    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $match) {
            return $match
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for text editor '$Name'."
}

function Get-ElementById([IntPtr]$RootHandle, [string]$AutomationId, [int]$TimeoutSeconds) {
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

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for automation element id '$AutomationId'."
}

function Invoke-Element([System.Windows.Automation.AutomationElement]$Element) {
    $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Set-ElementText([System.Windows.Automation.AutomationElement]$Element, [string]$Value) {
    $pattern = $Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $pattern.SetValue($Value)
}

function Select-SettingsCategory([IntPtr]$RootHandle, [string]$AutomationId) {
    $element = Get-ElementById $RootHandle $AutomationId $WaitSeconds
    $pattern = $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if (!$pattern.Current.IsSelected) {
        $pattern.Select()
    }

    Start-Sleep -Milliseconds 350
}

function Expand-Element([IntPtr]$RootHandle, [string]$Name) {
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        foreach ($match in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
            try {
                $match.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
                Start-Sleep -Milliseconds 300
                return
            }
            catch {
                try {
                    $match.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                    Start-Sleep -Milliseconds 300
                    return
                }
                catch {
                }
            }
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for expandable element '$Name'."
}

function Close-AppWindow([IntPtr]$Handle) {
    [DesktopPendingEditsSmokeNative]::SetForegroundWindow($Handle) | Out-Null
    [DesktopPendingEditsSmokeNative]::PostMessage($Handle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
}

function Write-TestSettings([hashtable]$Overrides) {
    $settings = [ordered]@{
        SettingsVersion = 10
        InputDirectory = ""
        OutputDirectory = ""
        ConfigPath = "config.json"
        WriteReport = $true
        CloseToTrayOnClose = $false
        StartMinimizedToTray = $false
        AutoStartOnSignIn = $false
        EnableDesktopNotifications = $false
        PushPolicy = "all"
        PushChannels = @()
        SelectedLogRetentionIndex = 1
        SelectedRecentReportLimitIndex = 1
        RecentReports = @()
        SelectedThemeIndex = 0
        SelectedBackdropIndex = 0
        SelectedBackdropMaterial = "Mica"
        EnablePoetryStatus = $false
        PoetryServiceUrl = "https://poetry.palemoky.com/"
        SelectedPoetryLanguageIndex = 0
        SelectedPoetryGenre = ""
        WindowLeft = 120
        WindowTop = 80
        WindowWidth = 1240
        WindowHeight = 760
        IsWindowMaximized = $false
    }

    foreach ($key in $Overrides.Keys) {
        $settings[$key] = $Overrides[$key]
    }

    New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
    $settings | ConvertTo-Json -Depth 8 | Set-Content -Path $settingsPath -Encoding UTF8
}

function Read-TestSettings {
    Get-Content -Path $settingsPath -Raw | ConvertFrom-Json
}

function Start-TestApp {
    $process = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    $window = Wait-ForWindowTitle $process.Id "*E-Detection*" $WaitSeconds
    [DesktopPendingEditsSmokeNative]::SetForegroundWindow($window.Handle) | Out-Null
    Start-Sleep -Milliseconds 600
    return [pscustomobject]@{
        Process = $process
        Window = $window
    }
}

function Stop-TestApp([System.Diagnostics.Process]$Process) {
    if ($null -eq $Process) {
        return
    }

    $Process.Refresh()
    if (!$Process.HasExited) {
        Stop-Process -Id $Process.Id -Force
    }
}

function Open-Settings([IntPtr]$RootHandle) {
    $gear = Get-ElementById $RootHandle "SettingsTitleBarButton" $WaitSeconds
    Invoke-Element $gear
    [void](Get-ElementByName $RootHandle "搜索设置" $WaitSeconds)
    Start-Sleep -Milliseconds 500
}

$app1 = $null
$app2 = $null
$app3 = $null
$primary = $null

try {
    if (Get-Process E-Detection,EDetection -ErrorAction SilentlyContinue) {
        throw "Pending-edits smoke failed: close the running E-Detection instance first."
    }

    $root = Join-Path ([System.IO.Path]::GetTempPath()) "EDetectionPendingEdits-$([Guid]::NewGuid().ToString('N'))"
    $inputDirectory = Join-Path $root "input"
    $outputDirectory = Join-Path $root "output"
    [System.IO.Directory]::CreateDirectory($inputDirectory) | Out-Null
    [System.IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
    [System.IO.File]::WriteAllText(
        (Join-Path $inputDirectory "20260712_1TM.csv"),
        "time,Uab,Ubc,Uca`n0,380,380,380`n",
        [System.Text.Encoding]::UTF8)

    # 1. Closing with focus still in the input directory must persist it.
    Write-TestSettings @{}
    $app1 = Start-TestApp
    $inputBox = Get-EditByName $app1.Window.Handle "输入目录" $WaitSeconds
    Set-ElementText $inputBox $inputDirectory
    Close-AppWindow $app1.Window.Handle
    Wait-ForProcessExit $app1.Process $WaitSeconds
    $saved = Read-TestSettings
    if ($saved.InputDirectory -ne $inputDirectory) {
        throw "Pending-edits smoke failed: close lost InputDirectory. Saved='$($saved.InputDirectory)'."
    }

    $closeSavedInput = $saved.InputDirectory

    # 2. Hiding to the tray must persist a focused report-name field.
    $reportFileNameTemplate = "pending_edits_{date}_{time}"
    Write-TestSettings @{
        InputDirectory = $inputDirectory
        OutputDirectory = $outputDirectory
        CloseToTrayOnClose = $true
    }
    $app2 = Start-TestApp
    $primary = $app2.Process
    Open-Settings $app2.Window.Handle
    Select-SettingsCategory $app2.Window.Handle "SettingsNav_Reports"
    $templateBox = Get-EditByName $app2.Window.Handle "报告文件名模板" $WaitSeconds
    Set-ElementText $templateBox $reportFileNameTemplate
    Close-AppWindow $app2.Window.Handle
    Wait-ForWindowHidden $app2.Process.Id $WaitSeconds
    $app2.Process.Refresh()
    if ($app2.Process.HasExited) {
        throw "Pending-edits smoke failed: hiding to tray exited the process."
    }

    Start-Sleep -Milliseconds 800
    $saved = Read-TestSettings
    if ($saved.ReportFileNameTemplate -ne $reportFileNameTemplate) {
        throw "Pending-edits smoke failed: tray hide lost ReportFileNameTemplate. Saved='$($saved.ReportFileNameTemplate)'."
    }

    $hideSavedReportFileNameTemplate = $saved.ReportFileNameTemplate

    # 3. Hiding to the tray must persist a focused push-channel field.
    Stop-TestApp $app2.Process
    $app2 = $null
    $primary = $null

    $topic = "pending-edits-topic"
    Write-TestSettings @{
        InputDirectory = $inputDirectory
        OutputDirectory = $outputDirectory
        CloseToTrayOnClose = $true
        PushChannels = @(
            [ordered]@{
                Id = "pending-edits-channel"
                Provider = "ntfy"
                Name = "推送渠道 E2E"
                Enabled = $true
                ServerUrl = "https://ntfy.sh"
                Topic = "initial-topic"
                PriorityIndex = 2
                Group = ""
                CredentialSlot = 0
            }
        )
    }

    $app3 = Start-TestApp
    $primary = $app3.Process
    Open-Settings $app3.Window.Handle
    Select-SettingsCategory $app3.Window.Handle "SettingsNav_Notifications"
    Expand-Element $app3.Window.Handle "展开编辑"
    $topicBox = Get-EditByName $app3.Window.Handle "ntfy 主题" $WaitSeconds
    Set-ElementText $topicBox $topic
    Close-AppWindow $app3.Window.Handle
    Wait-ForWindowHidden $app3.Process.Id $WaitSeconds
    $app3.Process.Refresh()
    if ($app3.Process.HasExited) {
        throw "Pending-edits smoke failed: hiding to tray with a push channel exited the process."
    }

    Start-Sleep -Milliseconds 800
    $saved = Read-TestSettings
    if ($saved.PushChannels.Count -ne 1 -or $saved.PushChannels[0].Topic -ne $topic) {
        throw "Pending-edits smoke failed: tray hide lost the push-channel topic. Saved='$($saved.PushChannels[0].Topic)'."
    }

    $hideSavedTopic = $saved.PushChannels[0].Topic

    # A normal second launch restores the hidden window; the duplicate must
    # hand activation to the primary and exit.
    $restore = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    Wait-ForProcessExit $restore $WaitSeconds
    $restoredWindow = Wait-ForWindowTitle $app3.Process.Id "*E-Detection*" $WaitSeconds
    [DesktopPendingEditsSmokeNative]::SetForegroundWindow($restoredWindow.Handle) | Out-Null
    Start-Sleep -Milliseconds 400

    $timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $resultPath = Join-Path $outputFull "pending-edits-smoke-$timestamp.json"
    [pscustomobject]@{
        AppPath = $appFull
        CloseSavedInputDirectory = $true
        TrayHideSavedReportFileNameTemplate = $true
        TrayHideSavedPushChannelTopic = $true
        RestoredAfterTrayHide = $true
        InputDirectory = $closeSavedInput
        ReportFileNameTemplate = $hideSavedReportFileNameTemplate
        PushChannelTopic = $hideSavedTopic
        Passed = $true
        CapturedAt = (Get-Date).ToString("o")
    } | ConvertTo-Json -Depth 5 | Set-Content -Path $resultPath -Encoding UTF8

    Write-Host "Pending-edits smoke passed: $resultPath"
}
finally {
    Stop-TestApp $app1.Process
    Stop-TestApp $app2.Process
    Stop-TestApp $app3.Process

    if ($settingsExisted) {
        New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
        Set-Content -Path $settingsPath -Value $settingsBackup -Encoding UTF8
    }
    elseif (Test-Path $settingsPath) {
        Remove-Item -LiteralPath $settingsPath -Force
    }
}
