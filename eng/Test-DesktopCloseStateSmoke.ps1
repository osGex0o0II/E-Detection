[CmdletBinding()]
param(
    [string]$PackagePath = "",

    [string]$AppPath = "",

    [string]$OutputDirectory = "",

    [int]$WaitSeconds = 15,

    [int]$RunFixtureFiles = 240,

    [int]$RunFixtureRows = 4000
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
        Join-Path $scriptDir "smoke-results\close-state"
    }
    else {
        Join-Path $repoRoot "artifacts\desktop\close-state-smoke"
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

public static class DesktopCloseStateSmokeNative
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

function Invoke-Element([System.Windows.Automation.AutomationElement]$Element) {
    $Element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Set-NumberBoxValue([IntPtr]$RootHandle, [string]$Name, [string]$Value) {
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        foreach ($match in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)) {
            try {
                $range = [System.Windows.Automation.RangeValuePattern]$match.GetCurrentPattern(
                    [System.Windows.Automation.RangeValuePattern]::Pattern)
                $range.SetValue([double]$Value)
                return
            }
            catch {
                try {
                    $edit = $match.FindFirst(
                        [System.Windows.Automation.TreeScope]::Descendants,
                        (New-Object System.Windows.Automation.PropertyCondition(
                            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                            [System.Windows.Automation.ControlType]::Edit)))
                    if ($null -ne $edit) {
                        $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value)
                        return
                    }
                }
                catch {
                }
            }
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Timed out setting detector value '$Name'."
}

function Open-Settings([IntPtr]$RootHandle) {
    $gear = Get-ElementById $RootHandle "SettingsTitleBarButton" $WaitSeconds
    Invoke-Element $gear
    [void](Get-ElementByName $RootHandle "搜索设置" $WaitSeconds)
    Start-Sleep -Milliseconds 500
}

function Select-SettingsCategory([IntPtr]$RootHandle, [string]$AutomationId) {
    $element = Get-ElementById $RootHandle $AutomationId $WaitSeconds
    $pattern = $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if (!$pattern.Current.IsSelected) {
        $pattern.Select()
    }

    Start-Sleep -Milliseconds 350
}

function Close-AppWindow([IntPtr]$Handle) {
    [DesktopCloseStateSmokeNative]::SetForegroundWindow($Handle) | Out-Null
    [DesktopCloseStateSmokeNative]::PostMessage($Handle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
}

function Write-TestSettings([hashtable]$Overrides) {
    $settings = [ordered]@{
        SettingsVersion = 10
        InputDirectory = ""
        OutputDirectory = ""
        ConfigPath = "config.json"
        WriteReport = $false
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

function Start-TestApp {
    $process = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    $window = Wait-ForWindowTitle $process.Id "*E-Detection*" $WaitSeconds
    [DesktopCloseStateSmokeNative]::SetForegroundWindow($window.Handle) | Out-Null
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

function New-RunFixture([string]$Root, [int]$Files, [int]$Rows) {
    [System.IO.Directory]::CreateDirectory($Root) | Out-Null
    for ($file = 0; $file -lt $Files; $file++) {
        $path = Join-Path $Root ("20260712_1TM_{0:D4}.csv" -f $file)
        $writer = [System.IO.StreamWriter]::new($path, $false, [System.Text.Encoding]::UTF8)
        try {
            $writer.WriteLine("time,Uab,Ubc,Uca")
            for ($row = 0; $row -lt $Rows; $row++) {
                $writer.WriteLine("$row,380,381,379")
            }
        }
        finally {
            $writer.Dispose()
        }
    }
}

$dirtyApp = $null
$runApp = $null
$hideApp = $null
$restore = $null

try {
    if (Get-Process E-Detection,EDetection -ErrorAction SilentlyContinue) {
        throw "Close-state smoke failed: close the running E-Detection instance first."
    }

    $tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) "EDetectionCloseState-$([Guid]::NewGuid().ToString('N'))"
    [System.IO.Directory]::CreateDirectory($tempRoot) | Out-Null

    # 1. A validation failure keeps the settings dirty.  Cancel must keep the
    # app alive and visible, the next close must prompt again, and a confirmed
    # close must exit instead of hiding to the tray.
    Write-TestSettings @{ CloseToTrayOnClose = $false }
    $dirtyApp = Start-TestApp
    Open-Settings $dirtyApp.Window.Handle
    Select-SettingsCategory $dirtyApp.Window.Handle "SettingsNav_Detection"
    Set-NumberBoxValue $dirtyApp.Window.Handle "电压下限" "500"
    Start-Sleep -Milliseconds 1200

    Close-AppWindow $dirtyApp.Window.Handle
    [void](Get-ElementByName $dirtyApp.Window.Handle "检测阈值尚未保存" $WaitSeconds)
    Invoke-Element (Get-ElementByName $dirtyApp.Window.Handle "返回设置" $WaitSeconds)
    Start-Sleep -Milliseconds 600
    $dirtyApp.Process.Refresh()
    if ($dirtyApp.Process.HasExited) {
        throw "Close-state smoke failed: cancelling the dirty-settings prompt exited the app."
    }

    $visibleAfterCancel = Get-ProcessWindows $dirtyApp.Process.Id |
        Where-Object { $_.Title -like "*E-Detection*" } |
        Select-Object -First 1
    if ($null -eq $visibleAfterCancel) {
        throw "Close-state smoke failed: cancelling the prompt did not leave the window visible."
    }

    Close-AppWindow $dirtyApp.Window.Handle
    [void](Get-ElementByName $dirtyApp.Window.Handle "检测阈值尚未保存" $WaitSeconds)
    $secondPromptShown = $true
    Invoke-Element (Get-ElementByName $dirtyApp.Window.Handle "放弃修改并关闭" $WaitSeconds)
    Wait-ForProcessExit $dirtyApp.Process $WaitSeconds
    $dirtyApp = $null

    # 2. A running detection must ask before termination, and the confirmed
    # close must exit with no visible window left behind.
    $runInput = Join-Path $tempRoot "run-input"
    New-RunFixture $runInput $RunFixtureFiles $RunFixtureRows
    Write-TestSettings @{
        CloseToTrayOnClose = $false
        InputDirectory = $runInput
        OutputDirectory = (Join-Path $tempRoot "run-output")
        WriteReport = $false
    }
    $runApp = Start-TestApp
    $inputBox = Get-EditByName $runApp.Window.Handle "输入目录" $WaitSeconds
    $inputBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($runInput)
    $startButton = Get-ElementByName $runApp.Window.Handle "开始检测" $WaitSeconds
    Invoke-Element $startButton
    [void](Get-ElementByName $runApp.Window.Handle "取消" $WaitSeconds)

    Close-AppWindow $runApp.Window.Handle
    [void](Get-ElementByName $runApp.Window.Handle "检测正在运行" $WaitSeconds)
    Invoke-Element (Get-ElementByName $runApp.Window.Handle "终止并关闭" $WaitSeconds)
    Wait-ForProcessExit $runApp.Process $WaitSeconds
    $runApp = $null

    # 3. A clean close-to-tray close hides without exiting and a second
    # instance restores the window.  The native tray context menu cannot be
    # driven reliably from UIA in every shell session, so the ExitFromTray
    # decision and its show-before-close path are covered by
    # ShellClosePolicy unit tests and source contracts.
    Write-TestSettings @{
        CloseToTrayOnClose = $true
        InputDirectory = $runInput
        OutputDirectory = (Join-Path $tempRoot "run-output")
        WriteReport = $false
    }
    $hideApp = Start-TestApp
    Close-AppWindow $hideApp.Window.Handle
    Wait-ForWindowHidden $hideApp.Process.Id $WaitSeconds
    Start-Sleep -Milliseconds 1000
    $hideApp.Process.Refresh()
    if ($hideApp.Process.HasExited) {
        throw "Close-state smoke failed: a clean close-to-tray close exited the process."
    }

    $restore = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    Wait-ForProcessExit $restore $WaitSeconds
    $restoredWindow = Wait-ForWindowTitle $hideApp.Process.Id "*E-Detection*" $WaitSeconds
    [DesktopCloseStateSmokeNative]::SetForegroundWindow($restoredWindow.Handle) | Out-Null
    Start-Sleep -Milliseconds 500
    $trayScenario = "hide-show-passed"

    $timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $resultPath = Join-Path $outputFull "close-state-smoke-$timestamp.json"
    [pscustomobject]@{
        AppPath = $appFull
        DirtySettingsCancelKeptAlive = $true
        DirtySettingsSecondClosePrompted = $secondPromptShown
        DirtySettingsConfirmedExited = $true
        RunningCloseConfirmedExited = $true
        TrayScenario = $trayScenario
        CloseToTrayHidTheWindow = $true
        SecondInstanceRestoredTheWindow = $true
        TrayExitRuntime = "covered-by-ShellClosePolicy-tests"
        RunFixtureFiles = $RunFixtureFiles
        RunFixtureRows = $RunFixtureRows
        Passed = $true
        CapturedAt = (Get-Date).ToString("o")
    } | ConvertTo-Json -Depth 5 | Set-Content -Path $resultPath -Encoding UTF8

    Write-Host "Close-state smoke passed: $resultPath"
}
finally {
    Stop-TestApp $dirtyApp.Process
    Stop-TestApp $runApp.Process
    Stop-TestApp $hideApp.Process
    Stop-TestApp $restore

    if ($settingsExisted) {
        New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
        Set-Content -Path $settingsPath -Value $settingsBackup -Encoding UTF8
    }
    elseif (Test-Path $settingsPath) {
        Remove-Item -LiteralPath $settingsPath -Force
    }
}
