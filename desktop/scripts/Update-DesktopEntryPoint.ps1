[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$InstallDirectory)

$ErrorActionPreference = 'Stop'
$folder = (Resolve-Path -LiteralPath $InstallDirectory).ProviderPath
$oldExe = Join-Path $folder 'EDetection.exe'
$newExe = Join-Path $folder 'E-Detection.exe'
if (!(Test-Path -LiteralPath $newExe -PathType Leaf)) { throw "Missing $newExe" }

# Preserve the user's opt-in. Never create an absent login entry.
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$argument = '--background-startup'
if (Test-Path -LiteralPath $run) {
    $command = (Get-Item -LiteralPath $run).GetValue('EDetection')
    if ($command -eq ('"{0}" {1}' -f $oldExe, $argument) -and
        $PSCmdlet.ShouldProcess($run, 'Update existing EDetection executable path')) {
        Set-ItemProperty -LiteralPath $run -Name EDetection -Value ('"{0}" {1}' -f $newExe, $argument)
    }
}

$legacyKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\EDetection.exe'
if (Test-Path -LiteralPath $legacyKey) {
    $key = Get-Item -LiteralPath $legacyKey
    if ($key.GetValue('') -eq $oldExe -and $key.SubKeyCount -eq 0 -and
        !($key.GetValueNames() | Where-Object { $_ -notin @('', 'Path') }) -and
        $PSCmdlet.ShouldProcess($legacyKey, 'Remove superseded App Paths registration')) {
        Remove-Item -LiteralPath $legacyKey
    }
}

if (!(Get-Command Get-ScheduledTask -ErrorAction SilentlyContinue)) { return }
$task = Get-ScheduledTask -TaskPath '\' -TaskName 'EDetection Autostart' -ErrorAction SilentlyContinue
if ($task -and @($task.Actions).Count -eq 1) {
    $action = $task.Actions[0]
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    if ($task.Principal.UserId -in @($identity.Name, $identity.User.Value) -and
        $action.Execute -eq $oldExe -and $action.Arguments -eq $argument -and
        $PSCmdlet.ShouldProcess($task.TaskName, 'Update existing executable path')) {
        $action.Execute = $newExe
        Set-ScheduledTask -TaskName $task.TaskName -TaskPath '\' -Action $action | Out-Null
    }
}
