[CmdletBinding()]
param(
    [string]$PackagePath = "",

    [string]$AppPath = "",

    [string]$OutputDirectory = "",

    [int]$Width = 1600,

    [int]$Height = 1000,

    [int]$WaitSeconds = 8,

    [int]$ThemeIndex = 0,

    [switch]$SkipStartupIntegrationMutation,

    [switch]$AllowClampedSize
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
. (Join-Path $scriptDir "DesktopUiAutomation.ps1")
# The published copy lives under artifacts/desktop/win-x64/publish, so the
# source itself is an ancestor rather than exactly two levels up.  Walk up
# until the solution marker is found; installed copies have no source tree and
# will still fail their static checks explicitly.
$repoRoot = $scriptDir
do {
    $repoRoot = Split-Path -Parent $repoRoot
} while (![string]::IsNullOrWhiteSpace($repoRoot) -and !(Test-Path (Join-Path $repoRoot "desktop\EDetection.Desktop.slnx")))

# Static motion/material assertions live in the smoke gate so a future edit
# cannot silently restore the list animation storm or the opaque Mica tint.
$workbenchXamlPath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\DetectionWorkbenchView.xaml"
$runSetupXamlPath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\RunSetupView.xaml"
$settingsXamlPath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\SettingsView.xaml"
$settingsCodePath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\SettingsView.xaml.cs"
$shellCodePath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\AppShellView.xaml.cs"
$settingsNavigationPath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\SettingsView.Navigation.cs"
$settingsResponsivePath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\SettingsView.Responsive.cs"
$settingsSearchPath = Join-Path $repoRoot "desktop\EDetection.Desktop\Views\SettingsView.Search.cs"
$runSetupXaml = Get-Content -LiteralPath $runSetupXamlPath -Raw
$motionXaml = (Get-Content -LiteralPath $workbenchXamlPath -Raw) + $runSetupXaml
$settingsXaml = Get-Content -LiteralPath $settingsXamlPath -Raw
$settingsCode = Get-Content -LiteralPath $settingsCodePath -Raw
$settingsNavigation = Get-Content -LiteralPath $settingsNavigationPath -Raw
$settingsResponsive = Get-Content -LiteralPath $settingsResponsivePath -Raw
$settingsSearch = Get-Content -LiteralPath $settingsSearchPath -Raw
$shellCode = Get-Content -LiteralPath $shellCodePath -Raw
$listTransitionCount = ([regex]::Matches($motionXaml, '<ListView\.ItemContainerTransitions>')).Count
if ($listTransitionCount -lt 3) {
    throw "Settings smoke: expected three ListViews with ItemContainerTransitions cleared, found $listTransitionCount."
}
if ($motionXaml -match 'RepositionThemeTransition') {
    throw "Settings smoke: RepositionThemeTransition must not be reintroduced."
}
if ($settingsXaml -match 'Opacity="0"' -or $settingsXaml -match 'CompositeTransform') {
    throw "Settings smoke: the settings page must not start collapsed or use CompositeTransform."
}
if ($settingsXaml -match '<ComboBoxItem Content="(励志|遗憾|经典)"') {
    throw "Settings smoke: poetry genres must come from /api/types, not thematic pseudo genres."
}
if ($shellCode -match 'EnableDependentAnimation' -or $shellCode -match 'Storyboard') {
    throw "Settings smoke: page transitions must not use Storyboard or dependent animations."
}
if ($shellCode -notmatch 'OpacityTransition' -or $shellCode -notmatch 'PrepareWorkbenchExitAnimation') {
    throw "Settings smoke: the settings page must cross-fade while the workbench is still visible."
}

# Category switching must keep one persistent section instance per category
# panel and use the platform ContentThemeTransition, not a hand-rolled fade.
if ($settingsXaml -notmatch 'x:Name="SettingsCategoryHost"') {
    throw "Settings smoke: the category ContentControl host is missing."
}
if (([regex]::Matches($settingsXaml, '<ContentThemeTransition')).Count -ne 1) {
    throw "Settings smoke: expected exactly one ContentThemeTransition on the category host."
}
if ($settingsXaml -notmatch 'x:Name="SettingsCategoryPanelCache"') {
    throw "Settings smoke: the cached category panel host is missing."
}
foreach ($panel in @(
    'DetectionCategoryPanel',
    'ReportsCategoryPanel',
    'GeneralCategoryPanel',
    'NotificationsCategoryPanel',
    'IntegrationsCategoryPanel',
    'MaintenanceCategoryPanel'
)) {
    $panelPattern = 'x:Name="' + [regex]::Escape($panel) + '"'
    if (([regex]::Matches($settingsXaml, $panelPattern)).Count -ne 1) {
        throw "Settings smoke: category panel '$panel' must be declared exactly once."
    }
}
if ($settingsXaml -match 'CategoryFadeDuration' -or $settingsNavigation -match 'BeginCategoryFadeIn') {
    throw "Settings smoke: the manual section opacity fade must not be reintroduced."
}
if ($settingsNavigation -notmatch 'SettingsCategoryHost\.ContentTransitions = categoryChanged' -or
    $settingsNavigation -notmatch '_motionSettings\.AnimationsEnabled') {
    throw "Settings smoke: category transitions must be removed when reduced motion is requested."
}
if ($settingsNavigation -notmatch 'SettingsCategoryPanelCache\.Children\.Remove\(panel\)' -or
    $settingsNavigation -notmatch 'SettingsCategoryHost\.Content = panel') {
    throw "Settings smoke: the cached panel must be moved into the ContentControl host."
}

# The pane is always expanded: the search field lives in the pane header and
# About is a regular seventh menu item, not a pane-footer action.
foreach ($required in @(
    'PaneDisplayMode="Left"',
    'OpenPaneLength="216"',
    'IsPaneOpen="True"',
    'IsPaneToggleButtonVisible="False"',
    'IsSettingsVisible="False"',
    '<NavigationView.PaneHeader>',
    '<NavigationView.MenuItems>',
    'x:Name="SettingsSearchPanel"',
    'x:Name="SettingsSearchBox"'
)) {
    if ($settingsXaml -notmatch [regex]::Escape($required)) {
        throw "Settings smoke: the expanded pane contract is missing '$required'."
    }
}
foreach ($forbidden in @(
    'CompactModeThresholdWidth',
    'ExpandedModeThresholdWidth',
    'SettingsCompactSearchHost',
    'SyncSettingsSearchHost',
    '<NavigationView.FooterMenuItems>',
    '<NavigationView.PaneFooter>',
    'SettingsAboutButton',
    'AboutDialog'
)) {
    if ($settingsXaml -match [regex]::Escape($forbidden) -or $settingsNavigation -match [regex]::Escape($forbidden)) {
        throw "Settings smoke: obsolete pane/search host '$forbidden' must not return."
    }
}

$navigationItems = [regex]::Matches($settingsXaml, '<NavigationViewItem\s')
if ($navigationItems.Count -ne 7) {
    throw "Settings smoke: expected seven NavigationView menu items, found $($navigationItems.Count)."
}
$aboutNavigationPattern = '<NavigationViewItem\s+Tag="AboutSection"[^>]*Content="关于"[^>]*AutomationProperties\.AutomationId="SettingsNav_About"'
if ($settingsXaml -notmatch $aboutNavigationPattern) {
    throw "Settings smoke: About must be a seventh NavigationViewItem named 关于."
}
if ($settingsXaml -match 'ContentDialog') {
    throw "Settings smoke: About must be a settings page, not a ContentDialog."
}

# Import/export are the last controls in the Detection category; the old
# config-path row, browse, load, and Save As actions are gone.
foreach ($forbidden in @(
    'SaveAsDetectionConfigButton',
    'ThresholdConfigPathRow',
    'PendingConfigPath',
    'ConfigPath, Mode=TwoWay',
    'BrowseConfigPath_Click',
    'LoadDetectionConfig_Click',
    'SaveDetectionConfigAs_Click'
)) {
    if ($settingsXaml -match [regex]::Escape($forbidden) -or $settingsCode -match [regex]::Escape($forbidden)) {
        throw "Settings smoke: obsolete detection-config action '$forbidden' must not return."
    }
}
$detectionPanelIndex = $settingsXaml.IndexOf('x:Name="DetectionCategoryPanel"', [System.StringComparison]::Ordinal)
$reportsPanelIndex = $settingsXaml.IndexOf('x:Name="ReportsCategoryPanel"', [System.StringComparison]::Ordinal)
$importButtonIndex = $settingsXaml.IndexOf('x:Name="ImportDetectionConfigButton"', [System.StringComparison]::Ordinal)
$exportButtonIndex = $settingsXaml.IndexOf('x:Name="ExportDetectionConfigButton"', [System.StringComparison]::Ordinal)
if ($detectionPanelIndex -lt 0 -or $reportsPanelIndex -lt 0 -or $importButtonIndex -lt 0 -or $exportButtonIndex -lt 0) {
    throw "Settings smoke: detection import/export controls could not be located."
}
if (!($detectionPanelIndex -lt $importButtonIndex -and
      $importButtonIndex -lt $exportButtonIndex -and
      $exportButtonIndex -lt $reportsPanelIndex)) {
    throw "Settings smoke: import/export must remain at the bottom of the Detection category, before the Reports category."
}
if ($settingsXaml -notmatch 'x:Name="AboutCategoryPanel"' -or
    $settingsXaml -notmatch 'settings:AboutSettingsSection') {
    throw "Settings smoke: the About page contract is incomplete."
}

# Page actions live in one fixed header row: back on the leading edge, the
# title in the middle, and the detection-only Apply action on the trailing
# edge.  The old footer (hint, button grid, stacking code) must not return.
$settingsHeader = [regex]::Match(
    $settingsXaml,
    '<Grid x:Name="SettingsHeaderLayout"[\s\S]*?</Grid>').Value
if ([string]::IsNullOrWhiteSpace($settingsHeader)) {
    throw "Settings smoke: the fixed settings header layout is missing."
}
if (([regex]::Matches($settingsHeader, '<ColumnDefinition')).Count -ne 3) {
    throw "Settings smoke: the settings header must be a single three-column row."
}
foreach ($required in @(
    'x:Name="SettingsBackButton"',
    'Click="BackButton_Click"',
    'AutomationProperties.Name="返回工作台"',
    'Width="32"',
    'Height="32"',
    'x:Name="SettingsPageTitle"',
    'TextTrimming="CharacterEllipsis"',
    'x:Name="ApplyDetectionSettingsButton"',
    'Command="{Binding ApplyDetectionSettingsCommand}"',
    'Style="{StaticResource AccentButtonStyle}"',
    'AutomationProperties.Name="应用检测设置"',
    'Text="应用"',
    'MinHeight="40"',
    'Padding="12,8"'
)) {
    if ($settingsHeader -notmatch [regex]::Escape($required)) {
        throw "Settings smoke: the fixed header contract is missing '$required'."
    }
}
foreach ($forbidden in @(
    'SettingsFooter',
    'SettingsFooterHint',
    'SettingsFooterButtonGrid',
    'FooterStackedBreakpoint',
    'UpdateFooterLayout',
    'ApplyFooterButtonLayout'
)) {
    if ($settingsXaml -match [regex]::Escape($forbidden) -or
        $settingsResponsive -match [regex]::Escape($forbidden) -or
        $settingsNavigation -match [regex]::Escape($forbidden)) {
        throw "Settings smoke: obsolete footer contract '$forbidden' must not return."
    }
}
$settingsHintIndex = $settingsXaml.IndexOf('x:Name="SettingsApplyHint"', [System.StringComparison]::Ordinal)
$settingsThresholdsIndex = $settingsXaml.IndexOf('x:Name="ThresholdsSection"', [System.StringComparison]::Ordinal)
if ($settingsHintIndex -lt 0 -or $settingsThresholdsIndex -lt 0 -or
    $settingsHintIndex -ge $settingsThresholdsIndex) {
    throw "Settings smoke: the apply hint must open the Detection content exactly once."
}
if ($settingsXaml -notmatch [regex]::Escape('Text="{Binding DetectionApplyHintText}"') -or
    $settingsXaml -notmatch 'TextWrapping="Wrap"') {
    throw "Settings smoke: the Detection apply hint must stay wrapping and bound."
}
if ($settingsResponsive -notmatch 'GetTextScaleFactor' -or
    $settingsNavigation -notmatch 'ApplyDetectionSettingsButton.Visibility = _isDetectionCategory') {
    throw "Settings smoke: the header must keep text-scale-aware layout and detection-only Apply."
}
if ($settingsXaml -match 'IsOn="\{Binding WriteReport') {
    throw "Settings smoke: the report-generation switch must only live on the main run-setup page."
}
if ($runSetupXaml -notmatch 'IsOn="\{Binding WriteReport, Mode=TwoWay\}"' -or
    $runSetupXaml -notmatch 'AutomationProperties.AutomationId="WriteReportDescription"') {
    throw "Settings smoke: the run-setup page must keep the single report-generation switch with its description."
}
foreach ($forbidden in @('ClearReportHistoryCard', 'x:Name="ClearSavedSecretsCard"')) {
    $aboutStart = $settingsXaml.IndexOf('x:Name="AboutCategoryPanel"', [System.StringComparison]::Ordinal)
    if ($forbidden -eq 'x:Name="ClearSavedSecretsCard"') {
        if ($aboutStart -lt 0 -or $settingsXaml.IndexOf($forbidden, [System.StringComparison]::Ordinal) -lt $aboutStart) {
            throw "Settings smoke: secret cleanup must live in the About maintenance section."
        }
        continue
    }

    if ($settingsXaml -match [regex]::Escape($forbidden)) {
        throw "Settings smoke: obsolete duplicate '$forbidden' must not return."
    }
}
if ($settingsXaml -notmatch 'x:Name="AboutMaintenanceSection"' -or
    $settingsXaml -notmatch 'x:Name="ResetSettingsCard"' -or
    $settingsXaml -notmatch 'x:Name="ClearSavedSecretsCard"') {
    throw "Settings smoke: About must own 维护与安全 with reset and secret cleanup."
}

# Search must index the new About page and import/export actions.
foreach ($required in @(
    'new("导入检测设置"',
    'new("导出检测设置"',
    'new("关闭窗口时隐藏到托盘"',
    'new("启动时隐藏到托盘"',
    'new("登录后自动启动"',
    'new("桌面通知"',
    'new("启用智能助手"',
    'new("启用 ntfy 推送"',
    'new("启用 Bark 推送"',
    'new("检查更新"',
    'new("获取更新"',
    'new("更新状态"',
    'new("生成 Excel 报告"',
    'new("重置设置"',
    'new("清除已保存的密钥"',
    'new("诗词来源"',
    'new("诗词语言"',
    'new("LLM 模型"',
    'new("ntfy 主题（Topic）"',
    'new("ntfy 优先级"',
    'new("Bark 分组"',
    'new("关于"',
    'new("电脑配置"',
    'new("构建信息"',
    'new("仓库地址"',
    'new("安装方式"',
    'new("诊断"'
)) {
    if ($settingsSearch -notmatch [regex]::Escape($required)) {
        throw "Settings smoke: the settings search index is missing '$required'."
    }
}

if ($settingsXaml -notmatch 'HorizontalScrollMode="Disabled"' -or
    $settingsXaml -notmatch 'x:Name="SettingsContentStack" MinWidth="0"') {
    throw "Settings smoke: the settings content must not scroll horizontally."
}
if ($settingsCode -notmatch 'DetectionNumberBox_PreviewKeyDown' -or
    $settingsCode -notmatch 'DetectionNumberBox_ValueChanged' -or
    $settingsCode -notmatch 'DetectionNumberBox_LostFocus' -or
    $settingsCode -notmatch 'ApplyDetectionSettingsButton\.Focus') {
    throw "Settings smoke: Apply must commit the detector editor and track pending text."
}
if ($settingsCode -notmatch 'if \(_motionSettings\.AnimationsEnabled\)' -or
    $settingsCode -notmatch 'AnimatedIcon\.SetState\(SettingsBackAnimatedIcon, "PointerOver"\)') {
    throw "Settings smoke: the back icon PointerOver animation must respect reduced motion."
}
if ($settingsXaml -match 'x:Name="SaveDetectionSettingsButton"') {
    throw "Settings smoke: the old save button must not return."
}
if ($settingsXaml -notmatch 'x:Name="SettingsHeaderLayout"' -or
    $settingsXaml -notmatch 'x:Name="SettingsBackButton"' -or
    $settingsXaml -notmatch 'x:Name="ApplyDetectionSettingsButton"') {
    throw "Settings smoke: the header must keep the back and apply actions."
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
        Join-Path $scriptDir "smoke-results\settings"
    }
    else {
        Join-Path $repoRoot "artifacts\desktop\settings-smoke"
    }
}

$appFull = [System.IO.Path]::GetFullPath((Resolve-Path $AppPath).Path)
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputFull | Out-Null

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$sandboxDir = Join-Path $outputFull "sandbox-$timestamp"
$inputDir = Join-Path $sandboxDir "input"
New-Item -ItemType Directory -Force -Path $inputDir | Out-Null

# Report-history E2E uses only generated sandbox files, never the user's real
# history.  Two reports exist and one deliberately does not, so search,
# anomaly/availability filters, open-enabled state, remove and clear can all be
# exercised with deterministic data.
$reportHistoryDir = Join-Path $sandboxDir "report-history"
New-Item -ItemType Directory -Force -Path $reportHistoryDir | Out-Null
$historyReportOne = Join-Path $reportHistoryDir "电气异常报告_20260101_010101.xlsx"
$historyReportTwo = Join-Path $reportHistoryDir "电气异常报告_20260102_020202.xlsx"
$historyReportMissing = Join-Path $reportHistoryDir "电气异常报告_20260103_030303.xlsx"
Set-Content -LiteralPath $historyReportOne -Value "sandbox report one" -Encoding UTF8
Set-Content -LiteralPath $historyReportTwo -Value "sandbox report two" -Encoding UTF8
$historyReports = @(
    [ordered]@{
        Path = $historyReportOne
        CreatedAt = "2026-01-01 01:01"
        CompletedAt = "2026-01-01 01:01:01"
        InputDirectory = $inputDir
        OutputDirectory = $reportHistoryDir
        TotalFiles = 10
        ProcessedFiles = 10
        AnomalyRecords = 2
        AnomalyFiles = 1
        SkippedFiles = 0
        DurationSeconds = 1.5
        DeviceCount = 2
    },
    [ordered]@{
        Path = $historyReportTwo
        CreatedAt = "2026-01-02 02:02"
        CompletedAt = "2026-01-02 02:02:02"
        InputDirectory = $inputDir
        OutputDirectory = $reportHistoryDir
        TotalFiles = 8
        ProcessedFiles = 8
        AnomalyRecords = 0
        AnomalyFiles = 0
        SkippedFiles = 0
        DurationSeconds = 0.8
        DeviceCount = 1
    },
    [ordered]@{
        Path = $historyReportMissing
        CreatedAt = "2026-01-03 03:03"
        CompletedAt = "2026-01-03 03:03:03"
        InputDirectory = $inputDir
        OutputDirectory = $reportHistoryDir
        TotalFiles = 6
        ProcessedFiles = 6
        AnomalyRecords = 1
        AnomalyFiles = 1
        SkippedFiles = 0
        DurationSeconds = 1.1
        DeviceCount = 1
    }
)

# A non-trivial CSV keeps the run active while the smoke opens Settings; an
# empty input would let the run finish before the running-state assertion.
$runInputPath = Join-Path $inputDir "run-state.csv"
$runInputBlock = [System.Text.StringBuilder]::new()
for ($row = 0; $row -lt 1000; $row++) {
    [void]$runInputBlock.Append("$row,380,380,380`n")
}
$runInputWriter = [System.IO.StreamWriter]::new($runInputPath, $false, [System.Text.UTF8Encoding]::new($false))
try {
    $runInputWriter.WriteLine("time,Uab,Ubc,Uca")
    for ($block = 0; $block -lt 1000; $block++) {
        $runInputWriter.Write($runInputBlock.ToString())
    }
}
finally {
    $runInputWriter.Dispose()
}

$settingsEnvironmentVariable = "EDETECTION_DESKTOP_SETTINGS_DIR"
$previousSettingsOverride = $env:EDETECTION_DESKTOP_SETTINGS_DIR
$settingsDirectory = Join-Path $sandboxDir "settings"
$settingsPath = Join-Path $settingsDirectory "settings.json"
$settingsExisted = Test-Path $settingsPath
$settingsBackup = $null
if ($settingsExisted) {
    $settingsBackup = Get-Content -Path $settingsPath -Raw
}

$runKeyPath = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$runEntryName = "EDetection"
$runEntryExisted = $false
$runEntryBackup = $null
if (Test-Path $runKeyPath) {
    $runEntry = Get-ItemProperty -Path $runKeyPath -Name $runEntryName -ErrorAction SilentlyContinue
    if ($runEntry -ne $null) {
        $runEntryExisted = $true
        $runEntryBackup = $runEntry.PSObject.Properties[$runEntryName].Value
    }
}

$taskName = "EDetection Autostart"

function Get-StartupTaskXml {
    try {
        $output = & schtasks.exe /Query /TN $taskName /XML 2>$null
    }
    catch {
        $global:LASTEXITCODE = 0
        return $null
    }

    if ($LASTEXITCODE -ne 0) {
        return $null
    }

    return ($output -join [Environment]::NewLine)
}

function Remove-StartupTask {
    try {
        & schtasks.exe /Delete /TN $taskName /F 2>$null | Out-Null
    }
    catch {
    }
}

function Restore-StartupTask([string]$TaskXml) {
    if ([string]::IsNullOrWhiteSpace($TaskXml)) {
        return
    }

    $tempPath = Join-Path ([System.IO.Path]::GetTempPath()) "EDetectionDesktopTaskRestore-$([Guid]::NewGuid().ToString('N')).xml"
    try {
        Set-Content -Path $tempPath -Value $TaskXml -Encoding Unicode
        & schtasks.exe /Create /TN $taskName /XML $tempPath /F | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to restore scheduled task '$taskName'."
        }
    }
    finally {
        Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
    }
}

$taskBackup = if ($SkipStartupIntegrationMutation) { $null } else { Get-StartupTaskXml }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class DesktopSettingsSmokeNative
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
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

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
}
"@

# WinUI uses per-monitor DPI awareness.  A DPI-unaware test host sees the
# virtualized 1280x752 work area and MoveWindow silently scales the request,
# so requested DIP sizes would not be the sizes actually tested.
[DesktopSettingsSmokeNative]::SetThreadDpiAwarenessContext([IntPtr](-4)) | Out-Null

if ($null -eq ('DesktopSettingsInputDesktop' -as [type])) {
    Add-Type @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class DesktopSettingsInputDesktop
{
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern bool GetUserObjectInformation(
        IntPtr hObj,
        int nIndex,
        StringBuilder pvInfo,
        int nLength,
        out int lpnLengthNeeded);
}
"@
}

function Test-DesktopSessionLocked {
    # The input desktop is "Winlogon" while the workstation is locked and
    # "Default" during an interactive desktop session.  File pickers are
    # hosted on the interactive desktop, so their automation cannot run while
    # the session is locked.
    $handle = [DesktopSettingsInputDesktop]::OpenInputDesktop(0, $false, 0x0001)
    if ($handle -eq [IntPtr]::Zero) {
        return $false
    }

    try {
        $builder = [System.Text.StringBuilder]::new(256)
        $needed = 0
        if (![DesktopSettingsInputDesktop]::GetUserObjectInformation($handle, 2, $builder, $builder.Capacity, [ref]$needed)) {
            return $false
        }

        return ![string]::Equals($builder.ToString(), "Default", [System.StringComparison]::OrdinalIgnoreCase)
    }
    finally {
        [DesktopSettingsInputDesktop]::CloseDesktop($handle) | Out-Null
    }
}

$desktopSessionLocked = Test-DesktopSessionLocked

function Test-LockScreenForeground {
    $handle = [DesktopSettingsSmokeNative]::GetForegroundWindow()
    if ($handle -eq [IntPtr]::Zero) {
        return $false
    }

    try {
        $element = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
        return $element.Current.ClassName -eq 'Windows.UI.Core.CoreWindow'
    }
    catch {
        return $false
    }
}

if ($desktopSessionLocked) {
    Write-Warning "The interactive desktop is locked; file-picker automation (import/export) will be skipped."
}

Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class DesktopSettingsMouseNative
{
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
}
"@

$DWMWA_EXTENDED_FRAME_BOUNDS = 9
$PW_RENDERFULLCONTENT = 0x00000002

function Get-VisibleWindowRect([IntPtr]$Handle) {
    $rect = New-Object DesktopSettingsSmokeNative+RECT
    $result = [DesktopSettingsSmokeNative]::DwmGetWindowAttribute(
        $Handle,
        $DWMWA_EXTENDED_FRAME_BOUNDS,
        [ref]$rect,
        [System.Runtime.InteropServices.Marshal]::SizeOf([type][DesktopSettingsSmokeNative+RECT]))
    if ($result -eq 0) {
        return $rect
    }

    if (![DesktopSettingsSmokeNative]::GetWindowRect($Handle, [ref]$rect)) {
        throw "Failed to read window rectangle."
    }

    return $rect
}

function Capture-WindowBitmap([IntPtr]$Handle, [DesktopSettingsSmokeNative+RECT]$Rect) {
    $captureWidth = $Rect.Right - $Rect.Left
    $captureHeight = $Rect.Bottom - $Rect.Top
    if ($captureWidth -le 0 -or $captureHeight -le 0) {
        throw "Invalid window rectangle: $captureWidth x $captureHeight"
    }

    $bufferBitmap = New-Object System.Drawing.Bitmap $captureWidth, $captureHeight
    $bitmap = $null
    $windowDc = [DesktopSettingsSmokeNative]::GetWindowDC($Handle)
    $memoryDc = [IntPtr]::Zero
    $hBitmap = [IntPtr]::Zero
    $oldObject = [IntPtr]::Zero

    try {
        if ($windowDc -eq [IntPtr]::Zero) {
            throw "GetWindowDC returned null."
        }

        $memoryDc = [DesktopSettingsSmokeNative]::CreateCompatibleDC($windowDc)
        if ($memoryDc -eq [IntPtr]::Zero) {
            throw "CreateCompatibleDC returned null."
        }

        $hBitmap = $bufferBitmap.GetHbitmap()
        $oldObject = [DesktopSettingsSmokeNative]::SelectObject($memoryDc, $hBitmap)
        $printed = [DesktopSettingsSmokeNative]::PrintWindow($Handle, $memoryDc, $PW_RENDERFULLCONTENT)
        if (!$printed) {
            $printed = [DesktopSettingsSmokeNative]::PrintWindow($Handle, $memoryDc, 0)
        }

        if (!$printed) {
            $bitmap = $bufferBitmap
            $bufferBitmap = $null
            return [pscustomobject]@{
                Bitmap = $bitmap
                Method = "PrintWindowFailed"
            }
        }

        $bitmap = [System.Drawing.Image]::FromHbitmap($hBitmap)
    }
    finally {
        if ($oldObject -ne [IntPtr]::Zero -and $memoryDc -ne [IntPtr]::Zero) {
            [DesktopSettingsSmokeNative]::SelectObject($memoryDc, $oldObject) | Out-Null
        }

        if ($hBitmap -ne [IntPtr]::Zero) {
            [DesktopSettingsSmokeNative]::DeleteObject($hBitmap) | Out-Null
        }

        if ($memoryDc -ne [IntPtr]::Zero) {
            [DesktopSettingsSmokeNative]::DeleteDC($memoryDc) | Out-Null
        }

        if ($windowDc -ne [IntPtr]::Zero) {
            [DesktopSettingsSmokeNative]::ReleaseDC($Handle, $windowDc) | Out-Null
        }

        if ($bufferBitmap -ne $null) {
            $bufferBitmap.Dispose()
        }
    }

    [pscustomobject]@{
        Bitmap = $bitmap
        Method = "PrintWindow"
    }
}

function Test-BitmapIsUseful([System.Drawing.Bitmap]$Bitmap) {
    $samples = 0
    $unique = New-Object 'System.Collections.Generic.HashSet[int]'
    $stepX = [Math]::Max(1, [Math]::Floor($Bitmap.Width / 64))
    $stepY = [Math]::Max(1, [Math]::Floor($Bitmap.Height / 64))

    for ($y = 0; $y -lt $Bitmap.Height; $y += $stepY) {
        for ($x = 0; $x -lt $Bitmap.Width; $x += $stepX) {
            [void]$unique.Add($Bitmap.GetPixel($x, $y).ToArgb())
            $samples += 1
        }
    }

    [pscustomobject]@{
        Samples = $samples
        UniqueColors = $unique.Count
        # 960x520 DIP is 962x521 physical pixels at 100% DPI.  The sanity
        # threshold must stay below that real minimum; it guards against a
        # blank or collapsed capture, not against a legitimate small window.
        IsUseful = $Bitmap.Width -ge 900 -and $Bitmap.Height -ge 500 -and $unique.Count -gt 12
    }
}

function Test-ElementOnScreen(
    [System.Windows.Automation.AutomationElement]$Element,
    [DesktopSettingsSmokeNative+RECT]$ClientRect) {
    if ($Element -eq $null) {
        return $false
    }

    if ($Element.Current.IsOffscreen) {
        return $false
    }

    $bounds = $Element.Current.BoundingRectangle
    if ([double]::IsInfinity($bounds.X) -or [double]::IsInfinity($bounds.Y) -or [double]::IsInfinity($bounds.Width) -or [double]::IsInfinity($bounds.Height) -or $bounds.Width -le 0 -or $bounds.Height -le 0) {
        return $false
    }

    $left = [Math]::Max($bounds.Left, $ClientRect.Left)
    $top = [Math]::Max($bounds.Top, $ClientRect.Top)
    $right = [Math]::Min($bounds.Right, $ClientRect.Right)
    $bottom = [Math]::Min($bounds.Bottom, $ClientRect.Bottom)
    return $right - $left -ge [Math]::Min(8, $bounds.Width) -and $bottom - $top -ge [Math]::Min(8, $bounds.Height)
}

function Get-ElementBounds([System.Windows.Automation.AutomationElement]$Element) {
    if ($Element -eq $null) {
        return $null
    }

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

function Get-AutomationElementById([IntPtr]$RootHandle, [string]$AutomationId, [int]$TimeoutSeconds) {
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

    throw "Timed out waiting for automation element with AutomationId '$AutomationId'."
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

function Get-SettingsSurfaceElementByName([IntPtr]$RootHandle, [string]$Name) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $settingsCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        "设置类别")
    $settingsRoot = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $settingsCondition)
    if ($null -eq $settingsRoot) {
        $settingsRoot = $root
    }

    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)
    return $settingsRoot.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-AutomationElementByName([IntPtr]$RootHandle, [string]$Name, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($match -ne $null) {
            return $match
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for automation element '$Name'."
}

function Save-WindowScreenshot(
    [IntPtr]$Handle,
    [string]$OutputDirectory,
    [string]$Label,
    [string]$Timestamp) {
    $rect = Get-VisibleWindowRect $Handle
    $capture = Capture-WindowBitmap $Handle $rect
    $bitmap = $capture.Bitmap
    try {
        $analysis = Test-BitmapIsUseful $bitmap
        $headlessSession = [DesktopSettingsSmokeNative]::GetForegroundWindow() -eq [IntPtr]::Zero
        if (!$analysis.IsUseful -and !$desktopSessionLocked -and !$headlessSession) {
            throw "Settings screenshot '$Label' appears blank or undersized (bitmap=$($bitmap.Width)x$($bitmap.Height), uniqueColors=$($analysis.UniqueColors), locked=$desktopSessionLocked)."
        }

        if (!$analysis.IsUseful) {
            Write-Warning "Settings screenshot '$Label' is blank because the session has no interactive foreground; UIA/layout evidence is still recorded in JSON."
        }

        $path = Join-Path $OutputDirectory "$Label-$Timestamp.png"
        $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
        return [pscustomobject]@{
            Path = $path
            Method = $capture.Method
            Width = $bitmap.Width
            Height = $bitmap.Height
            UniqueColors = $analysis.UniqueColors
        }
    }
    finally {
        if ($bitmap -ne $null) {
            $bitmap.Dispose()
        }
    }
}

function Bring-AutomationElementIntoView([IntPtr]$RootHandle, [string]$Name, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($match -ne $null) {
            try {
                $pattern = $match.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
                $pattern.ScrollIntoView()
            }
            catch {
                try {
                    $match.SetFocus()
                }
                catch {
                }
            }

            return $match.Current.Name
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting to bring automation element '$Name' into view."
}

function Wait-ForAutomationNameLike([IntPtr]$RootHandle, [string]$Pattern, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)

    do {
        $matches = $root.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($match in $matches) {
            if ($match.Current.Name -like $Pattern) {
                return $match.Current.Name
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for automation element pattern '$Pattern'."
}

function Expand-AutomationElement([IntPtr]$RootHandle, [string]$Name, [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        # A toolkit SettingsExpander exposes its header text on the outer
        # SettingsExpander group peer and on the inner Expander button peer, so
        # the first name match is not necessarily the expandable node.  Try
        # every match and report the one that accepted a pattern.
        $matches = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        foreach ($match in $matches) {
            try {
                $pattern = $match.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $pattern.Expand()
                return $match.Current.Name
            }
            catch {
                try {
                    $invoke = $match.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
                    $invoke.Invoke()
                    return $match.Current.Name
                }
                catch {
                }
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out waiting for expandable automation element '$Name'."
}

function Select-SettingsCategory([IntPtr]$RootHandle, [string]$Name) {
    $identifiers = @{
        "检测" = "SettingsNav_Detection"
        "报告与数据" = "SettingsNav_Reports"
        "常规" = "SettingsNav_General"
        "通知" = "SettingsNav_Notifications"
        "智能助手" = "SettingsNav_Integrations"
        "应用更新" = "SettingsNav_Maintenance"
        "关于" = "SettingsNav_About"
    }

    if (!$identifiers.ContainsKey($Name)) {
        throw "Unknown settings category '$Name'."
    }

    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
        $identifiers[$Name])
    $deadline = (Get-Date).AddSeconds($WaitSeconds)

    do {
        $match = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($null -ne $match) {
            try {
                $pattern = $match.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                if (!$pattern.Current.IsSelected) {
                    $pattern.Select()
                }
                Start-Sleep -Milliseconds 200
                if ($pattern.Current.IsSelected) {
                    return
                }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {
                # A WinUI navigation item may be re-created while its layout updates.
            }
            catch [System.InvalidOperationException] {
                throw "Settings category '$Name' has no valid UIA selection pattern."
            }
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "Settings category '$Name' was not selected (AutomationId=$($identifiers[$Name]))."
}

function Test-SettingsPageVisible([IntPtr]$RootHandle) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $back = $root.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
            "SettingsBackButton")))
    return $back -ne $null -and !$back.Current.IsOffscreen
}

function Test-EscapePopupVisible([IntPtr]$RootHandle) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $match = $root.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::NameProperty,
            "Esc")))
    return $match -ne $null -and !$match.Current.IsOffscreen
}

function Send-EscapeToWindow([IntPtr]$Handle) {
    if ($desktopSessionLocked -or $headlessSession) {
        # The lock screen or a session with no interactive foreground owns
        # keyboard input, so the Escape key can never reach the app.  Use the
        # footer back action to exercise the same close-and-restore path.
        try {
            $back = Get-AutomationElementById $Handle "SettingsBackButton" 2
            $back.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 900
            return
        }
        catch {
        }
    }

    [DesktopSettingsSmokeNative]::SetForegroundWindow($Handle) | Out-Null
    Start-Sleep -Milliseconds 250
    if ([DesktopSettingsSmokeNative]::GetForegroundWindow() -eq $Handle) {
        [System.Windows.Forms.SendKeys]::SendWait("{ESC}")
    }
    else {
        [DesktopSettingsSmokeNative]::PostMessage($Handle, 0x0100, [IntPtr]0x1B, [IntPtr]0) | Out-Null
    }

    Start-Sleep -Milliseconds 900
}

function Open-SettingsFromGear([IntPtr]$RootHandle) {
    $gear = Get-AutomationElementById $RootHandle "SettingsTitleBarButton" $WaitSeconds
    $gear.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void](Wait-ForAutomationName $RootHandle "搜索设置" $WaitSeconds)
    Start-Sleep -Milliseconds 300
}

function Get-AutomationElementByNameAndControlType(
    [IntPtr]$RootHandle,
    [string]$Name,
    [string]$ControlTypeProgrammaticName,
    [int]$TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        $matches = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        foreach ($match in $matches) {
            if ($match.Current.ControlType.ProgrammaticName -eq $ControlTypeProgrammaticName) {
                return $match
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    $foundTypes = (@($matches | ForEach-Object { $_.Current.ControlType.ProgrammaticName }) -join ", ")
    throw "Timed out waiting for automation element '$Name' of type '$ControlTypeProgrammaticName' (found types: $foundTypes)."
}

function Set-SettingsSearchFocus([IntPtr]$RootHandle) {
    $search = Get-AutomationElementByName $RootHandle "搜索设置" $WaitSeconds
    try {
        $search.SetFocus()
        return $true
    }
    catch {
        # AutoSuggestBox exposes its text editor as a child element.
        $editCondition = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Edit)
        $edit = $search.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
        if ($edit -ne $null) {
            try {
                $edit.SetFocus()
                return $true
            }
            catch {
            }
        }
    }

    return $false
}

function Set-SettingsSearchText([IntPtr]$RootHandle, [string]$Text) {
    $search = Get-AutomationElementByName $RootHandle "搜索设置" $WaitSeconds
    $editCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $target = $search.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
    if ($target -eq $null) {
        $target = $search
    }

    try {
        $valuePattern = [System.Windows.Automation.ValuePattern]$target.GetCurrentPattern(
            [System.Windows.Automation.ValuePattern]::Pattern)
        $valuePattern.SetValue($Text)
        return $true
    }
    catch {
        return $false
    }
}

function Select-SettingsSearchSuggestion(
    [IntPtr]$RootHandle,
    [string]$Title,
    [int]$TimeoutSeconds = 4) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $listItemCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    do {
        $roots = @(
            [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle),
            [System.Windows.Automation.AutomationElement]::RootElement
        )
        foreach ($root in $roots) {
            $items = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listItemCondition)
            foreach ($item in $items) {
                if ($item.Current.Name -notlike "*$Title*") {
                    continue
                }

                try {
                    $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
                    $selection.Select()
                    Start-Sleep -Milliseconds 500
                    return $true
                }
                catch {
                }

                try {
                    $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                    Start-Sleep -Milliseconds 500
                    return $true
                }
                catch {
                }
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    return $false
}

function Submit-SettingsSearch([IntPtr]$RootHandle) {
    [DesktopSettingsSmokeNative]::SetForegroundWindow($RootHandle) | Out-Null
    Start-Sleep -Milliseconds 200
    if ([DesktopSettingsSmokeNative]::GetForegroundWindow() -eq $RootHandle) {
        [System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
    }
    else {
        # The desktop can be locked (or another process can own the
        # foreground).  Deliver Enter to the focused search editor directly so
        # the QuerySubmitted path still runs.
        [DesktopSettingsSmokeNative]::PostMessage($RootHandle, 0x0100, [IntPtr]0x0D, [IntPtr]0) | Out-Null
        Start-Sleep -Milliseconds 100
        [DesktopSettingsSmokeNative]::PostMessage($RootHandle, 0x0101, [IntPtr]0x0D, [IntPtr]0) | Out-Null
        Start-Sleep -Milliseconds 100
    }

    Start-Sleep -Milliseconds 1200
}

function Get-ReportHistoryStatusText([IntPtr]$RootHandle) {
    (Get-AutomationElementById $RootHandle "ReportHistoryStatusText" $WaitSeconds).Current.Name
}

function Wait-ForReportHistoryStatus(
    [IntPtr]$RootHandle,
    [string]$Expected,
    [int]$TimeoutSeconds = 5) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        try {
            if ((Get-ReportHistoryStatusText $RootHandle) -eq $Expected) {
                return $true
            }
        }
        catch {
        }

        Start-Sleep -Milliseconds 150
    } while ((Get-Date) -lt $deadline)

    return $false
}

function Get-ReportHistoryItems([IntPtr]$RootHandle) {
    $list = Get-AutomationElementById $RootHandle "ReportHistoryList" $WaitSeconds
    $itemCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::ListItem)
    $list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCondition)
}

function Select-ReportHistoryFilter([IntPtr]$RootHandle, [string]$Text) {
    $filter = Get-AutomationElementById $RootHandle "ReportHistoryFilterComboBox" $WaitSeconds
    $expand = [System.Windows.Automation.ExpandCollapsePattern]$filter.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $expand.Expand()
    Start-Sleep -Milliseconds 300
    $itemCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Text)
    $item = $filter.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $itemCondition)
    if ($null -eq $item) {
        $item = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            $itemCondition)
    }

    if ($null -eq $item) {
        throw "Settings smoke: report history filter item '$Text' was not found."
    }

    $selection = [System.Windows.Automation.SelectionItemPattern]$item.GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern)
    $selection.Select()
    $expand.Collapse()
    Start-Sleep -Milliseconds 400
}

function Confirm-ReportHistoryDialog([IntPtr]$RootHandle, [string]$PrimaryButtonText) {
    $primary = Get-AutomationElementByNameAndControlType `
        $RootHandle $PrimaryButtonText "ControlType.Button" $WaitSeconds
    $primary.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 800
}

function Get-PickerHostWindows {
    $windows = [System.Collections.Generic.List[object]]::new()
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $children = $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($child in $children) {
        if ($child.Current.ClassName -ne '#32770') {
            continue
        }

        $process = Get-Process -Id $child.Current.ProcessId -ErrorAction SilentlyContinue
        if ($null -eq $process -or $process.ProcessName -ne 'PickerHost') {
            continue
        }

        $windows.Add([pscustomobject]@{
            Element = $child
            Handle = $child.Current.NativeWindowHandle
            ProcessId = $child.Current.ProcessId
            Name = $child.Current.Name
        })
    }

    return $windows
}

function Wait-AppFileDialog([int]$TimeoutSeconds = 8) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $window = Get-PickerHostWindows | Select-Object -First 1
        if ($null -ne $window) {
            return $window.Element
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    return $null
}

function Get-FileDialogFileNameEdit(
    [System.Windows.Automation.AutomationElement]$Dialog) {
    $byId = $Dialog.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
            "1148")))
    if ($null -ne $byId) {
        return $byId
    }

    $editCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $edits = $Dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
    foreach ($edit in $edits) {
        if ($edit.Current.Name -match '文件名|File name') {
            return $edit
        }
    }

    return $edits | Select-Object -First 1
}

function Set-FileDialogFileName(
    [System.Windows.Automation.AutomationElement]$Dialog,
    [string]$Path) {
    $edit = Get-FileDialogFileNameEdit $Dialog
    if ($null -eq $edit) {
        throw "File dialog did not expose a file name editor."
    }

    try {
        $valuePattern = [System.Windows.Automation.ValuePattern]$edit.GetCurrentPattern(
            [System.Windows.Automation.ValuePattern]::Pattern)
        $valuePattern.SetValue($Path)
        return
    }
    catch {
        $edit.SetFocus()
        [System.Windows.Forms.SendKeys]::SendWait($Path)
    }
}

function Invoke-FileDialogPrimary(
    [System.Windows.Automation.AutomationElement]$Dialog) {
    $byId = $Dialog.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
            "1")))
    if ($null -ne $byId) {
        $byId.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return
    }

    $buttonCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $buttons = $Dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition)
    foreach ($button in $buttons) {
        if ($button.Current.Name -match '^(打开|保存|Open|Save)' -and $button.Current.Name -notmatch '取消|Cancel') {
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return
        }
    }

    throw "File dialog did not expose an Open/Save button."
}

function Close-AppFileDialog(
    [System.Windows.Automation.AutomationElement]$Dialog) {
    $cancel = $Dialog.FindFirst(
        [System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty,
            "2")))
    if ($null -ne $cancel) {
        $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        return
    }

    $buttonCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Button)
    $buttons = $Dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition)
    foreach ($button in $buttons) {
        if ($button.Current.Name -match '取消|Cancel') {
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return
        }
    }

    [DesktopSettingsSmokeNative]::PostMessage($Dialog.Current.NativeWindowHandle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
}

function Wait-AppFileDialogClosed(
    [int]$ExistingHandle,
    [int]$TimeoutSeconds = 8) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $stillOpen = Get-PickerHostWindows | Where-Object { $_.Handle -eq $ExistingHandle } | Select-Object -First 1
        if ($null -eq $stillOpen) {
            return
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    throw "File dialog did not close within $TimeoutSeconds seconds."
}

function Open-DetectionFileDialog(
    [string]$ButtonAutomationId,
    [int]$TimeoutSeconds = 8) {
    $element = Get-AutomationElementById $mainWindow.Handle $ButtonAutomationId $WaitSeconds
    $existingHandles = @(Get-PickerHostWindows | ForEach-Object { $_.Handle })
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        $window = Get-PickerHostWindows | Where-Object { $_.Handle -notin $existingHandles } | Select-Object -First 1
        if ($null -ne $window) {
            return $window.Element
        }

        Start-Sleep -Milliseconds 200
    } while ((Get-Date) -lt $deadline)

    return $null
}

function Invoke-DetectionImport([string]$Path) {
    $dialog = Open-DetectionFileDialog "ImportDetectionConfigButton"
    if ($null -eq $dialog) {
        return $false
    }

    $handle = $dialog.Current.NativeWindowHandle
    Set-FileDialogFileName $dialog $Path
    Start-Sleep -Milliseconds 300
    Invoke-FileDialogPrimary $dialog
    Wait-AppFileDialogClosed $handle
    return $true
}

function Invoke-DetectionExport([string]$Path) {
    $dialog = Open-DetectionFileDialog "ExportDetectionConfigButton"
    if ($null -eq $dialog) {
        return $false
    }

    $handle = $dialog.Current.NativeWindowHandle
    Set-FileDialogFileName $dialog $Path
    Start-Sleep -Milliseconds 300
    Invoke-FileDialogPrimary $dialog
    Wait-AppFileDialogClosed $handle
    return $true
}

function Cancel-DetectionFileDialog([string]$ButtonAutomationId) {
    $dialog = Open-DetectionFileDialog $ButtonAutomationId
    if ($null -eq $dialog) {
        return $false
    }

    $handle = $dialog.Current.NativeWindowHandle
    Close-AppFileDialog $dialog
    Wait-AppFileDialogClosed $handle
    return $true
}

function Assert-NoVisiblePathOrFileNameLeak(
    [IntPtr]$RootHandle,
    [DesktopSettingsSmokeNative+RECT]$ClientRect,
    [string]$Context) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $settingsRootCondition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        "设置类别")
    $settingsRoot = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $settingsRootCondition)
    if ($null -ne $settingsRoot) {
        # Scan the settings surface, not the workbench behind it: the workbench
        # intentionally shows input/output folder paths while it is not the
        # active page.
        $root = $settingsRoot
    }

    $elements = $root.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition)
    $leaks = [System.Collections.Generic.List[string]]::new()
    foreach ($element in $elements) {
        $name = $element.Current.Name
        if ([string]::IsNullOrWhiteSpace($name) -or $element.Current.IsOffscreen) {
            continue
        }

        if (!(Test-ElementOnScreen $element $ClientRect)) {
            continue
        }

        if ($name -match '[A-Za-z]:\\' -or
            $name -match '(?i)(settings|detection-config|release-info|install-files)\.json' -or
            $name -match '(?i)\.(json|csv|xlsx|txt)$') {
            $leaks.Add($name)
        }
    }

    if ($leaks.Count -gt 0) {
        throw "Settings smoke: $Context exposes a path or file name: $($leaks -join '; ')"
    }
}

function Get-DetectionNumberBoxValue([IntPtr]$RootHandle, [string]$Name) {
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        $matches = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        foreach ($match in $matches) {
            try {
                $range = [System.Windows.Automation.RangeValuePattern]$match.GetCurrentPattern(
                    [System.Windows.Automation.RangeValuePattern]::Pattern)
                return $range.Current.Value
            }
            catch {
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    throw "Timed out reading detector value '$Name'."
}

function Set-DetectionNumberBoxValue([IntPtr]$RootHandle, [string]$Name, [string]$Value) {
    $deadline = (Get-Date).AddSeconds($WaitSeconds)
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($RootHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::NameProperty,
        $Name)

    do {
        $matches = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
        foreach ($match in $matches) {
            try {
                $range = [System.Windows.Automation.RangeValuePattern]$match.GetCurrentPattern(
                    [System.Windows.Automation.RangeValuePattern]::Pattern)
                $range.SetValue([double]$Value)
                return $true
            }
            catch {
            }

            try {
                $editCondition = New-Object System.Windows.Automation.PropertyCondition(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Edit)
                $edit = $match.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $editCondition)
                if ($edit -ne $null) {
                    $valuePattern = [System.Windows.Automation.ValuePattern]$edit.GetCurrentPattern(
                        [System.Windows.Automation.ValuePattern]::Pattern)
                    $valuePattern.SetValue($Value)
                    return $true
                }
            }
            catch {
            }
        }

        Start-Sleep -Milliseconds 250
    } while ((Get-Date) -lt $deadline)

    return $false
}

$process = $null

try {
    $env:EDETECTION_DESKTOP_SETTINGS_DIR = $settingsDirectory
    New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null

    if (!$SkipStartupIntegrationMutation) {
        if (!(Test-Path $runKeyPath)) {
            New-Item -Path $runKeyPath -Force | Out-Null
        }

        Remove-ItemProperty -Path $runKeyPath -Name $runEntryName -ErrorAction SilentlyContinue
        Remove-StartupTask
    }

    $seedSettings = [ordered]@{
        InputDirectory = $inputDir
        OutputDirectory = ""
        ConfigPath = "config.json"
        WriteReport = $false
        CloseToTrayOnClose = $true
        StartMinimizedToTray = $false
        AutoStartOnSignIn = $false
        EnableDesktopNotifications = $false
        EnableLlmAssistant = $true
        LlmEndpoint = "https://api.example.test/v1/chat/completions"
        LlmModel = "example-model"
        EnableNtfyNotifications = $true
        NtfyServerUrl = "https://ntfy.sh"
        NtfyTopic = "edetection-smoke"
        SelectedNtfyPriorityIndex = 2
        EnableBarkNotifications = $true
        BarkServerUrl = "https://api.day.app"
        BarkGroup = "E-Detection"
        EnableUpdateChecks = $true
        SelectedUpdateChannelIndex = 1
        UpdateFeedUrl = "https://github.com/osGex0o0II/E-Detection/releases/latest"
        SelectedLogRetentionIndex = 2
        SelectedRecentReportLimitIndex = 2
        SelectedThemeIndex = $ThemeIndex
        SelectedBackdropIndex = 0
        EnablePoetryStatus = $true
        PoetryServiceUrl = "https://poetry.palemoky.com/"
        SelectedPoetryLanguageIndex = 0
        RecentReports = $historyReports
    }
    [pscustomobject]$seedSettings | ConvertTo-Json -Depth 8 | Set-Content -Path $settingsPath -Encoding UTF8

    $process = Start-Process -FilePath $appFull -WorkingDirectory (Split-Path -Parent $appFull) -PassThru
    $mainWindow = Wait-ForWindowTitle $process.Id "*E-Detection*" $WaitSeconds
    [DesktopSettingsSmokeNative]::ShowWindow($mainWindow.Handle, 9) | Out-Null
    if (Test-LockScreenForeground) {
        $desktopSessionLocked = $true
    }
    $foregroundHandle = [DesktopSettingsSmokeNative]::GetForegroundWindow()
    $foregroundDescription = if ($foregroundHandle -eq [IntPtr]::Zero) {
        "none"
    }
    else {
        try {
            $foregroundElement = [System.Windows.Automation.AutomationElement]::FromHandle($foregroundHandle)
            "[$($foregroundElement.Current.Name)] class=$($foregroundElement.Current.ClassName)"
        }
        catch {
            "handle=$foregroundHandle"
        }
    }
    $headlessSession = $foregroundHandle -eq [IntPtr]::Zero
    $appOwnsForegroundAtStart = $foregroundHandle -eq $mainWindow.Handle
    $interactiveDesktopUnavailable = $desktopSessionLocked -or $headlessSession -or !$appOwnsForegroundAtStart
    Write-Host "Desktop session locked=$desktopSessionLocked headless=$headlessSession appForeground=$appOwnsForegroundAtStart foreground=$foregroundDescription"

    $dpi = [DesktopSettingsSmokeNative]::GetDpiForWindow($mainWindow.Handle)
    if ($dpi -eq 0) {
        $dpi = 96
    }

    $scale = $dpi / 96.0
    $workArea = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea

    # Measure the non-client frame before resizing so the requested size is a
    # client-size request. MoveWindow sizes the outer window.
    $initialWindowRect = New-Object DesktopSettingsSmokeNative+RECT
    if (![DesktopSettingsSmokeNative]::GetWindowRect($mainWindow.Handle, [ref]$initialWindowRect)) {
        throw "Settings smoke: failed to read the initial window rectangle."
    }

    $initialClientRect = New-Object DesktopSettingsSmokeNative+RECT
    if (![DesktopSettingsSmokeNative]::GetClientRect($mainWindow.Handle, [ref]$initialClientRect)) {
        throw "Settings smoke: failed to read the initial client rectangle."
    }

    $frameWidthPhysical = ($initialWindowRect.Right - $initialWindowRect.Left) - ($initialClientRect.Right - $initialClientRect.Left)
    $frameHeightPhysical = ($initialWindowRect.Bottom - $initialWindowRect.Top) - ($initialClientRect.Bottom - $initialClientRect.Top)
    $requestedClientWidthPhysical = [Math]::Ceiling($Width * $scale)
    $requestedClientHeightPhysical = [Math]::Ceiling($Height * $scale)
    $desiredOuterWidth = $requestedClientWidthPhysical + [Math]::Max(0, $frameWidthPhysical)
    $desiredOuterHeight = $requestedClientHeightPhysical + [Math]::Max(0, $frameHeightPhysical)
    $targetWidth = [Math]::Min($desiredOuterWidth, $workArea.Width)
    $targetHeight = [Math]::Min($desiredOuterHeight, $workArea.Height)
    [DesktopSettingsSmokeNative]::MoveWindow($mainWindow.Handle, $workArea.Left, $workArea.Top, $targetWidth, $targetHeight, $true) | Out-Null
    [DesktopSettingsSmokeNative]::SetForegroundWindow($mainWindow.Handle) | Out-Null
    Start-Sleep -Milliseconds 700

    $windowRect = Get-VisibleWindowRect $mainWindow.Handle
    $clientRect = New-Object DesktopSettingsSmokeNative+RECT
    if (![DesktopSettingsSmokeNative]::GetClientRect($mainWindow.Handle, [ref]$clientRect)) {
        throw "Settings smoke: failed to read the client rectangle."
    }

    $clientOrigin = New-Object DesktopSettingsSmokeNative+POINT
    if (![DesktopSettingsSmokeNative]::ClientToScreen($mainWindow.Handle, [ref]$clientOrigin)) {
        throw "Settings smoke: failed to map the client rectangle to screen coordinates."
    }

    $clientScreenRect = New-Object DesktopSettingsSmokeNative+RECT
    $clientScreenRect.Left = $clientOrigin.X
    $clientScreenRect.Top = $clientOrigin.Y
    $clientScreenRect.Right = $clientOrigin.X + $clientRect.Right
    $clientScreenRect.Bottom = $clientOrigin.Y + $clientRect.Bottom

    $actualOuterWidthDip = ($windowRect.Right - $windowRect.Left) / $scale
    $actualOuterHeightDip = ($windowRect.Bottom - $windowRect.Top) / $scale
    $actualClientWidthDip = ($clientRect.Right - $clientRect.Left) / $scale
    $actualClientHeightDip = ($clientRect.Bottom - $clientRect.Top) / $scale
    $sizeToleranceDip = 2
    $clampReasons = [System.Collections.Generic.List[string]]::new()
    if ($desiredOuterWidth -gt $workArea.Width) { $clampReasons.Add("requested width exceeds the work area") }
    if ($desiredOuterHeight -gt $workArea.Height) { $clampReasons.Add("requested height exceeds the work area") }
    if ($actualClientWidthDip -gt $Width + $sizeToleranceDip) { $clampReasons.Add("window minimum width is larger than requested") }
    if ($actualClientWidthDip -lt $Width - $sizeToleranceDip) { $clampReasons.Add("window manager reduced the requested width") }
    if ($actualClientHeightDip -gt $Height + $sizeToleranceDip) { $clampReasons.Add("window minimum height is larger than requested") }
    if ($actualClientHeightDip -lt $Height - $sizeToleranceDip) { $clampReasons.Add("window manager reduced the requested height") }
    $sizeClamped = $clampReasons.Count -gt 0

    $screenshotTimestamp = Get-Date -Format "yyyyMMdd-HHmmss"
    $settingsScreenshots = [ordered]@{}
    $mainScreenshot = Save-WindowScreenshot $mainWindow.Handle $outputFull "main-before-settings" $screenshotTimestamp
    $settingsScreenshots["Main"] = $mainScreenshot.Path

    $settingsButtonElement = Get-AutomationElementById $mainWindow.Handle "SettingsTitleBarButton" 2
    if ($settingsButtonElement -eq $null) {
        throw "Settings control cannot be found through UI Automation."
    }

    # Report history lives in the workbench's third tab now. Select it before
    # reading its accessible names, then return to the detail tab.
    if (!(Select-WorkbenchTab $mainWindow.Handle "报告历史" $WaitSeconds)) {
        throw "Settings smoke: the report history workbench tab could not be selected."
    }

    $reportHistorySearchElement = Get-AutomationElementById $mainWindow.Handle "ReportHistorySearchBox" $WaitSeconds
    $reportHistoryFilterElement = Get-AutomationElementById $mainWindow.Handle "ReportHistoryFilterComboBox" $WaitSeconds
    if (!(Select-WorkbenchTab $mainWindow.Handle "异常明细" $WaitSeconds)) {
        throw "Settings smoke: the anomaly detail workbench tab could not be selected."
    }

    $detailTableElement = Get-AutomationElementById $mainWindow.Handle "DetailTable" $WaitSeconds
    $workbenchAccessibleNames = [ordered]@{
        "ReportHistorySearch" = $reportHistorySearchElement.Current.Name
        "ReportHistoryFilter" = $reportHistoryFilterElement.Current.Name
        "DetailTable" = $detailTableElement.Current.Name
    }
    if ($workbenchAccessibleNames["ReportHistorySearch"] -ne "搜索报告历史") {
        throw "Settings smoke: report history search accessible name is '$($workbenchAccessibleNames["ReportHistorySearch"])'."
    }

    if ($workbenchAccessibleNames["ReportHistoryFilter"] -ne "筛选报告历史") {
        throw "Settings smoke: report history filter accessible name is '$($workbenchAccessibleNames["ReportHistoryFilter"])'."
    }

    if ($workbenchAccessibleNames["DetailTable"] -ne "异常明细表") {
        throw "Settings smoke: detail table accessible name is '$($workbenchAccessibleNames["DetailTable"])'."
    }

    # Report-history non-empty E2E against the sandbox history seeded above.
    # The assertions never read the developer's real history and never launch
    # Excel: they verify that the open commands become executable when a
    # report is selected, then exercise remove/clear with their dialogs.
    if (!(Select-WorkbenchTab $mainWindow.Handle "报告历史" $WaitSeconds)) {
        throw "Settings smoke: the report history tab could not be selected for the non-empty E2E."
    }
    $reportHistoryInitialItems = @(Get-ReportHistoryItems $mainWindow.Handle)
    $reportHistoryInitialStatus = Get-ReportHistoryStatusText $mainWindow.Handle
    $reportHistorySeededOk = $reportHistoryInitialItems.Count -eq 3 `
        -and $reportHistoryInitialStatus -eq "3/3 个报告"
    if (!$reportHistorySeededOk) {
        throw "Settings smoke: sandbox report history is not visible (count=$($reportHistoryInitialItems.Count), status='$reportHistoryInitialStatus')."
    }

    # Keyboard reachability: the search box accepts focus, the filter is
    # focusable, and the first report row exposes a keyboard-focusable peer.
    # The list container itself reports IsKeyboardFocusable=false in WinUI.
    $reportHistorySearchElement.SetFocus()
    Start-Sleep -Milliseconds 250
    $reportHistoryFocused = [System.Windows.Automation.AutomationElement]::FocusedElement
    $reportHistoryKeyboardReachable = $reportHistorySearchElement.Current.IsKeyboardFocusable `
        -and $reportHistoryFilterElement.Current.IsKeyboardFocusable `
        -and $reportHistoryInitialItems.Count -gt 0 `
        -and $reportHistoryInitialItems[0].Current.IsKeyboardFocusable `
        -and ($reportHistoryFocused.Current.AutomationId -eq "ReportHistorySearchBox" `
            -or $reportHistoryFocused.Current.Name -eq "搜索报告历史")
    if (!$reportHistoryKeyboardReachable) {
        throw "Settings smoke: report history controls are not keyboard reachable."
    }

    $searchPattern = [System.Windows.Automation.ValuePattern]$reportHistorySearchElement.GetCurrentPattern(
        [System.Windows.Automation.ValuePattern]::Pattern)
    $searchPattern.SetValue("20260102")
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "1/3 个报告")) {
        throw "Settings smoke: report history search did not narrow to the sandbox match."
    }

    $searchPattern.SetValue("")
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "3/3 个报告")) {
        throw "Settings smoke: clearing report history search did not restore all rows."
    }

    Select-ReportHistoryFilter $mainWindow.Handle "缺失"
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "1/3 个报告")) {
        throw "Settings smoke: the missing-report filter did not select the missing sandbox report."
    }

    Select-ReportHistoryFilter $mainWindow.Handle "可打开"
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "2/3 个报告")) {
        throw "Settings smoke: the availability filter did not select the two sandbox reports."
    }

    Select-ReportHistoryFilter $mainWindow.Handle "全部"
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "3/3 个报告")) {
        throw "Settings smoke: resetting the report history filter did not restore all rows."
    }

    $reportHistoryItems = @(Get-ReportHistoryItems $mainWindow.Handle)
    $availableReportItem = $reportHistoryItems | Where-Object {
        $_.Current.Name -like "*20260101*"
    } | Select-Object -First 1
    if ($null -eq $availableReportItem) {
        $availableReportItem = $reportHistoryItems[0]
    }

    $reportSelection = [System.Windows.Automation.SelectionItemPattern]$availableReportItem.GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern)
    $reportSelection.Select()
    Start-Sleep -Milliseconds 400
    $openSelectedReportElement = Get-AutomationElementById $mainWindow.Handle "OpenSelectedReportButton" $WaitSeconds
    $openSelectedFolderElement = Get-AutomationElementById $mainWindow.Handle "OpenSelectedReportFolderButton" $WaitSeconds
    $reuseSelectedReportElement = Get-AutomationElementById $mainWindow.Handle "ReuseSelectedReportButton" $WaitSeconds
    $removeSelectedReportElement = Get-AutomationElementById $mainWindow.Handle "RemoveSelectedReportButton" $WaitSeconds
    $reportHistoryOpenCommandsExecutable = $openSelectedReportElement.Current.IsEnabled `
        -and $openSelectedFolderElement.Current.IsEnabled `
        -and $reuseSelectedReportElement.Current.IsEnabled `
        -and $removeSelectedReportElement.Current.IsEnabled
    if (!$reportHistoryOpenCommandsExecutable) {
        throw "Settings smoke: selecting a sandbox report did not enable its open/reuse/remove commands."
    }

    # Remove one sandbox entry through the confirmation dialog.
    $removeSelectedReportElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Confirm-ReportHistoryDialog $mainWindow.Handle "移除"
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "2/2 个报告")) {
        throw "Settings smoke: removing a sandbox report did not update the history."
    }

    # Clear the remaining sandbox history through its confirmation dialog.
    $clearRecentReportsElement = Get-AutomationElementById $mainWindow.Handle "ClearRecentReportsButton" $WaitSeconds
    $clearRecentReportsElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Confirm-ReportHistoryDialog $mainWindow.Handle "清空历史"
    if (!(Wait-ForReportHistoryStatus $mainWindow.Handle "暂无报告历史")) {
        throw "Settings smoke: clearing the sandbox report history did not reach the empty state."
    }

    $reportHistoryEmptyAfterClear = $null -ne (Get-AutomationElementById `
        $mainWindow.Handle "ReportHistoryEmptyState" $WaitSeconds)
    if (!$reportHistoryEmptyAfterClear -or $clearRecentReportsElement.Current.IsEnabled) {
        throw "Settings smoke: cleared report history still shows rows or keeps clear enabled."
    }

    # The clear step intentionally leaves the sandbox history empty; the
    # remaining settings checks do not depend on history, and every smoke run
    # gets a fresh sandbox copy.
    $reportHistoryE2E = [ordered]@{
        SeededCount = $reportHistoryInitialItems.Count
        InitialStatus = $reportHistoryInitialStatus
        KeyboardReachable = $reportHistoryKeyboardReachable
        OpenCommandsExecutable = $reportHistoryOpenCommandsExecutable
        RemovedStatus = "2/2 个报告"
        ClearedStatus = "暂无报告历史"
    }

    $settingsButtonElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $settingsTitle = Wait-ForAutomationName $mainWindow.Handle "设置" $WaitSeconds
    $settingsSearchBox = Wait-ForAutomationName $mainWindow.Handle "搜索设置" $WaitSeconds
    # Capture as soon as the page exists: the workbench must still be visible
    # behind the entering settings page, so this frame can never be blank.
    $settingsScreenshots["OpenTransition"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-open-transition" $screenshotTimestamp).Path

    $settingsNavExpected = [ordered]@{
        "SettingsNav_Detection" = "检测"
        "SettingsNav_Reports" = "报告与数据"
        "SettingsNav_General" = "常规"
        "SettingsNav_Notifications" = "通知"
        "SettingsNav_Integrations" = "智能助手"
        "SettingsNav_Maintenance" = "应用更新"
        "SettingsNav_About" = "关于"
    }
    $settingsNavigationNames = [ordered]@{}
    foreach ($entry in $settingsNavExpected.GetEnumerator()) {
        $navElement = Get-AutomationElementById $mainWindow.Handle $entry.Key $WaitSeconds
        $settingsNavigationNames[$entry.Key] = $navElement.Current.Name
        if ($navElement.Current.Name -ne $entry.Value) {
            throw "Settings smoke: navigation item $($entry.Key) is named '$($navElement.Current.Name)', expected '$($entry.Value)'."
        }
    }

    $backElement = Get-AutomationElementByName $mainWindow.Handle "返回工作台" $WaitSeconds
    $backBounds = Get-ElementBounds $backElement
    $applyElement = Get-AutomationElementById $mainWindow.Handle "ApplyDetectionSettingsButton" $WaitSeconds
    $applyBounds = Get-ElementBounds $applyElement
    $settingsTitleElement = Get-AutomationElementById $mainWindow.Handle "SettingsPageTitle" $WaitSeconds
    $settingsTitleBounds = Get-ElementBounds $settingsTitleElement
    $settingsScrollElementForHeader = Get-AutomationElementById $mainWindow.Handle "SettingsScroll" $WaitSeconds
    $settingsScrollBoundsForHeader = Get-ElementBounds $settingsScrollElementForHeader
    $windowCenterX = ($windowRect.Left + $windowRect.Right) / 2
    $windowCenterY = ($windowRect.Top + $windowRect.Bottom) / 2
    # Native page actions stay in the fixed header: back on the leading edge,
    # title in the middle, Apply on the trailing edge and above the content.
    $backRight = $backBounds.X + $backBounds.Width
    $backBottom = $backBounds.Y + $backBounds.Height
    $applyRight = $applyBounds.X + $applyBounds.Width
    $applyBottom = $applyBounds.Y + $applyBounds.Height
    $titleRight = $settingsTitleBounds.X + $settingsTitleBounds.Width
    $backInHeader = $backBounds.Y -lt $windowCenterY -and
        $applyBounds.Y -lt $windowCenterY -and
        $backBottom -le ($settingsScrollBoundsForHeader.Y + 1)
    if (!$backInHeader) {
        throw "Settings smoke: page actions are not in the fixed header (back Y=$($backBounds.Y), apply Y=$($applyBounds.Y), scroll top=$($settingsScrollBoundsForHeader.Y))."
    }
    $backCenterY = $backBounds.Y + ($backBounds.Height / 2)
    $applyCenterY = $applyBounds.Y + ($applyBounds.Height / 2)
    $headerActionsOnOneRow = [Math]::Abs($backCenterY - $applyCenterY) -le (4 * $scale)
    if (!$headerActionsOnOneRow) {
        throw "Settings smoke: back and Apply are not on the same header row (centers $backCenterY / $applyCenterY)."
    }
    $headerTitleSeparated = $backRight -le ($settingsTitleBounds.X + 1) -and
        $titleRight -le ($applyBounds.X + 1)
    if (!$headerTitleSeparated) {
        throw "Settings smoke: the header title overlaps back or Apply (back right=$backRight, title=$($settingsTitleBounds.X)..$titleRight, apply left=$($applyBounds.X))."
    }
    $headerFullyVisible = $backBounds.X -ge $clientScreenRect.Left -and
        $backBounds.Y -ge $clientScreenRect.Top -and
        $backRight -le $clientScreenRect.Right -and
        $backBottom -le $clientScreenRect.Bottom -and
        $applyBounds.X -ge $clientScreenRect.Left -and
        $applyBounds.Y -ge $clientScreenRect.Top -and
        $applyRight -le $clientScreenRect.Right -and
        $applyBottom -le $clientScreenRect.Bottom
    if (!$headerFullyVisible) {
        throw "Settings smoke: the header actions are clipped by the client area."
    }

    $settingsSearchElement = Get-AutomationElementByName $mainWindow.Handle "搜索设置" $WaitSeconds
    $settingsSearchVisible = Test-ElementOnScreen $settingsSearchElement $clientScreenRect
    $settingsSearchBounds = Get-ElementBounds $settingsSearchElement
    $settingsSearchInPane = ($settingsSearchBounds.X + $settingsSearchBounds.Width) -lt $windowCenterX
    if (!$settingsSearchInPane) {
        throw "Settings smoke: the search field is not in the expanded left pane (search X=$($settingsSearchBounds.X), width=$($settingsSearchBounds.Width), center=$windowCenterX)."
    }

    # Settings search must explain a zero-result query instead of silently
    # leaving an empty suggestion popup.
    [DesktopSettingsSmokeNative]::SetForegroundWindow($mainWindow.Handle) | Out-Null
    Start-Sleep -Milliseconds 250
    $settingsSearchFocusedForNoResults = Set-SettingsSearchFocus $mainWindow.Handle
    if (!$settingsSearchFocusedForNoResults) {
        throw "Settings smoke: could not focus the Settings search box for the no-results check."
    }
    # Typing through SendKeys is blocked by some endpoint-protection setups,
    # so drive the same code path through the automation value pattern.
    if (!(Set-SettingsSearchText $mainWindow.Handle "zzzz")) {
        throw "Settings smoke: could not type into the Settings search box for the no-results check."
    }
    Start-Sleep -Milliseconds 700
    $settingsSearchNoResultsElement = Get-AutomationElementById $mainWindow.Handle "SettingsSearchNoResults" 3
    $settingsSearchNoResultsVisible = Test-ElementOnScreen $settingsSearchNoResultsElement $clientScreenRect
    if (!$settingsSearchNoResultsVisible) {
        throw "Settings smoke: a zero-result search did not show the no-results state."
    }
    $settingsScreenshots["SearchNoResults"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-search-no-results" $screenshotTimestamp).Path
    Set-SettingsSearchText $mainWindow.Handle "" | Out-Null
    Start-Sleep -Milliseconds 700
    $settingsSearchNoResultsCleared = $false
    try {
        $settingsSearchNoResultsAfterClear = Get-AutomationElementById $mainWindow.Handle "SettingsSearchNoResults" 1
        $settingsSearchNoResultsCleared = $settingsSearchNoResultsAfterClear.Current.IsOffscreen
    }
    catch {
        $settingsSearchNoResultsCleared = $true
    }
    if (!$settingsSearchNoResultsCleared) {
        throw "Settings smoke: clearing the Settings search did not hide the no-results state."
    }

    # Choosing a search result must move keyboard focus to the target section,
    # not leave it stranded in the navigation rail.  Typing via SendKeys is
    # blocked by some endpoint-protection setups, so set the text through the
    # value pattern and only send the Enter keystroke.  The keystroke can also
    # be dropped when another process steals the foreground, so retry.
    $settingsSearchNavigationFocus = ""
    $settingsSearchNavigationTargetVisible = $false
    if ($interactiveDesktopUnavailable) {
        $settingsSearchNavigationFocus = "skipped-session-locked"
        Write-Warning "Skipping the Enter/focus search navigation check because the session has no interactive keyboard focus."
    }
    else {
        for ($attempt = 1; $attempt -le 3; $attempt++) {
            [DesktopSettingsSmokeNative]::SetForegroundWindow($mainWindow.Handle) | Out-Null
            Start-Sleep -Milliseconds 200
            Set-SettingsSearchFocus $mainWindow.Handle | Out-Null
            Set-SettingsSearchText $mainWindow.Handle "mica" | Out-Null
            Start-Sleep -Milliseconds 400
            $suggestionSelected = Select-SettingsSearchSuggestion $mainWindow.Handle "应用主题" 2
            if (!$suggestionSelected) {
                Submit-SettingsSearch $mainWindow.Handle
            }
            else {
                Start-Sleep -Milliseconds 1200
            }
            $settingsSearchFocusedElement = [System.Windows.Automation.AutomationElement]::FocusedElement
            $settingsSearchNavigationFocus = if ($settingsSearchFocusedElement -eq $null) {
                ""
            }
            else {
                $settingsSearchFocusedElement.Current.Name
            }
            try {
                $searchTarget = Get-AutomationElementByName $mainWindow.Handle "应用主题" 2
                $settingsSearchNavigationTargetVisible = Test-ElementOnScreen $searchTarget $clientScreenRect
            }
            catch {
                $settingsSearchNavigationTargetVisible = $false
            }
            if ($settingsSearchNavigationFocus -eq "应用主题") {
                break
            }
        }
        if ($settingsSearchNavigationFocus -ne "应用主题") {
            $focusCodes = ($settingsSearchNavigationFocus.ToCharArray() | ForEach-Object { [int]$_ }) -join ','
            throw "Settings smoke: searching for a setting did not move focus to its target (focused '$settingsSearchNavigationFocus', codes=$focusCodes)."
        }
    }

    # The new About category must be reachable from search.  Focus may land on
    # the section container, so assert the category selection and the About
    # version text rather than the focused element's name.
    $aboutSearchSelected = $false
    $aboutSearchVersionVisible = $false
    if (!$interactiveDesktopUnavailable) {
        Set-SettingsSearchFocus $mainWindow.Handle | Out-Null
        Set-SettingsSearchText $mainWindow.Handle "电脑配置" | Out-Null
        Start-Sleep -Milliseconds 400
        if (!(Select-SettingsSearchSuggestion $mainWindow.Handle "电脑配置" 3)) {
            Submit-SettingsSearch $mainWindow.Handle
        }
        else {
            Start-Sleep -Milliseconds 1200
        }
        $aboutSearchNav = Get-AutomationElementById $mainWindow.Handle "SettingsNav_About" $WaitSeconds
        $aboutSearchSelected = $aboutSearchNav.GetCurrentPattern(
            [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
        $aboutSearchVersion = Get-AutomationElementById $mainWindow.Handle "AboutVersionText" $WaitSeconds
        $aboutSearchVersionVisible = Test-ElementOnScreen $aboutSearchVersion $clientScreenRect
        if (!$aboutSearchSelected -or !$aboutSearchVersionVisible) {
            throw "Settings smoke: searching for 电脑配置 did not open the About category (selected=$aboutSearchSelected, versionVisible=$aboutSearchVersionVisible)."
        }
    }
    else {
        Write-Warning "Skipping About search navigation because the lock screen owns keyboard focus."
    }

    Select-SettingsCategory $mainWindow.Handle "检测"
    Start-Sleep -Milliseconds 500
    $settingsScreenshots["Detection"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-detection" $screenshotTimestamp).Path
    $applySettingsElement = Get-AutomationElementById $mainWindow.Handle "ApplyDetectionSettingsButton" $WaitSeconds
    $settingsSaveVisible = Test-ElementOnScreen $applySettingsElement $clientScreenRect
    $applyInitiallyDisabled = -not $applySettingsElement.Current.IsEnabled
    if (!$settingsSaveVisible -or !$settingsSearchVisible) {
        throw "Settings smoke: key settings controls are not on-screen at $([Math]::Round($actualClientWidthDip, 1))x$([Math]::Round($actualClientHeightDip, 1)) DIP."
    }
    if (!$applyInitiallyDisabled) {
        throw "Settings smoke: Apply must start disabled when the loaded detector settings are clean."
    }

    $applyHintElement = Get-AutomationElementById $mainWindow.Handle "SettingsApplyHint" $WaitSeconds
    $settingsApplyHintVisible = Test-ElementOnScreen $applyHintElement $clientScreenRect
    if (!$settingsApplyHintVisible) {
        throw "Settings smoke: the detector manual-save hint is not visible on the Detection category."
    }
    $applyHintText = $applyHintElement.Current.Name
    if ($applyHintText -notmatch '检测设置修改后点击' -or $applyHintText -notmatch '其他设置自动保存') {
        throw "Settings smoke: the detector apply hint is truncated or incomplete: '$applyHintText'."
    }
    $applyHintBounds = Get-ElementBounds $applyHintElement
    if ($applyHintBounds.Y -lt ($backBottom - 1)) {
        throw "Settings smoke: the apply hint overlaps the fixed header (hint Y=$($applyHintBounds.Y), header bottom=$backBottom)."
    }

    $backWidthDip = $backBounds.Width / $scale
    $backHeightDip = $backBounds.Height / $scale
    $applyWidthDip = $applyBounds.Width / $scale
    $applyHeightDip = $applyBounds.Height / $scale
    if ($backWidthDip -lt 32 -or $backHeightDip -lt 32 -or
        $applyWidthDip -lt 128 -or $applyHeightDip -lt 40) {
        throw "Settings smoke: header targets are undersized (back=$([Math]::Round($backWidthDip, 1))x$([Math]::Round($backHeightDip, 1)), apply=$([Math]::Round($applyWidthDip, 1))x$([Math]::Round($applyHeightDip, 1)))."
    }

    $thresholdsSection = Wait-ForAutomationName $mainWindow.Handle "检测设置" $WaitSeconds
    $rulesSection = Wait-ForAutomationName $mainWindow.Handle "检测规则" $WaitSeconds
    $importDetectionElement = Get-AutomationElementById $mainWindow.Handle "ImportDetectionConfigButton" $WaitSeconds
    $exportDetectionElement = Get-AutomationElementById $mainWindow.Handle "ExportDetectionConfigButton" $WaitSeconds
    $importDetectionButton = $importDetectionElement.Current.Name
    $exportDetectionButton = $exportDetectionElement.Current.Name
    Bring-AutomationElementIntoView $mainWindow.Handle "导出检测设置" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 500
    $importVisibleInDetection = Test-ElementOnScreen $importDetectionElement $clientScreenRect
    $exportVisibleInDetection = Test-ElementOnScreen $exportDetectionElement $clientScreenRect
    $importBounds = Get-ElementBounds $importDetectionElement
    $exportBounds = Get-ElementBounds $exportDetectionElement
    $importExportBelowHeader = $importBounds.Y -gt $backBottom -and $exportBounds.Y -gt $backBottom
    $importExportWithinClient = ($importBounds.Y + $importBounds.Height) -le ($clientScreenRect.Bottom + 1) -and
        ($exportBounds.Y + $exportBounds.Height) -le ($clientScreenRect.Bottom + 1)
    if (!$importVisibleInDetection -or !$exportVisibleInDetection -or !$importExportBelowHeader -or !$importExportWithinClient) {
        throw "Settings smoke: import/export are not visible in the Detection content below the header (import Y=$($importBounds.Y), export Y=$($exportBounds.Y), header bottom=$backBottom, client bottom=$($clientScreenRect.Bottom))."
    }
    if ($importBounds.Y -gt $exportBounds.Y) {
        throw "Settings smoke: import must precede export in the Detection category."
    }

    Assert-NoVisiblePathOrFileNameLeak $mainWindow.Handle $clientScreenRect "the Detection category"
    $voltageMinThreshold = Wait-ForAutomationName $mainWindow.Handle "电压下限" $WaitSeconds
    $voltageMaxThreshold = Wait-ForAutomationName $mainWindow.Handle "电压上限" $WaitSeconds
    $currentMaxThreshold = Wait-ForAutomationName $mainWindow.Handle "电流上限" $WaitSeconds
    $powerFactorMinThreshold = Wait-ForAutomationName $mainWindow.Handle "功率因数下限" $WaitSeconds
    $temperatureMaxThreshold = Wait-ForAutomationName $mainWindow.Handle "温度上限" $WaitSeconds
    $freezeCountThreshold = Wait-ForAutomationName $mainWindow.Handle "连续不变化点数" $WaitSeconds
    $moreThresholdsExpander = Expand-AutomationElement $mainWindow.Handle "更多阈值" $WaitSeconds
    Start-Sleep -Milliseconds 700
    Bring-AutomationElementIntoView $mainWindow.Handle "更多阈值" $WaitSeconds | Out-Null
    $currentUnbalanceMaxThreshold = Wait-ForAutomationName $mainWindow.Handle "电流不平衡上限" $WaitSeconds
    $activePowerMinThreshold = Wait-ForAutomationName $mainWindow.Handle "有功功率下限" $WaitSeconds
    $temperatureMinThreshold = Wait-ForAutomationName $mainWindow.Handle "温度下限" $WaitSeconds
    $currentActiveMinThreshold = Wait-ForAutomationName $mainWindow.Handle "电流激活下限" $WaitSeconds
    $freezeStdThreshold = Wait-ForAutomationName $mainWindow.Handle "数据波动容差" $WaitSeconds
    $voltageImbalanceThreshold = Wait-ForAutomationName $mainWindow.Handle "相电压不平衡阈值" $WaitSeconds
    $voltageUnitHint = Wait-ForAutomationName $mainWindow.Handle "单位 V · 0-1000" $WaitSeconds
    $currentUnitHint = Wait-ForAutomationName $mainWindow.Handle "单位 A" $WaitSeconds
    $ratioUnitHint = Wait-ForAutomationNameLike $mainWindow.Handle "比例 · 0-1*" $WaitSeconds
    $sampleCountHint = Wait-ForAutomationName $mainWindow.Handle "采样点数 · 1-1000" $WaitSeconds
    $currentOverloadRule = Wait-ForAutomationName $mainWindow.Handle "电流过载检测" $WaitSeconds
    $currentUnbalanceRule = Wait-ForAutomationName $mainWindow.Handle "电流不平衡检测" $WaitSeconds
    $powerFactorRule = Wait-ForAutomationName $mainWindow.Handle "功率因数检测" $WaitSeconds
    $detailOutputRule = Wait-ForAutomationName $mainWindow.Handle "详细异常输出" $WaitSeconds
    $applySettingsButton = Wait-ForAutomationName $mainWindow.Handle "应用检测设置" $WaitSeconds

    # Apply is driven by the dirty comparison plus pending editor text.  Edit a
    # detector value, commit by moving focus, revert it, then save and apply.
    if (!(Set-DetectionNumberBoxValue $mainWindow.Handle "电压下限" "354")) {
        throw "Settings smoke: could not edit the voltage-min detector value."
    }
    Set-SettingsSearchFocus $mainWindow.Handle | Out-Null
    Start-Sleep -Milliseconds 900
    $applyEditedEnabled = $applySettingsElement.Current.IsEnabled
    if (!$applyEditedEnabled) {
        throw "Settings smoke: Apply stayed disabled after a detector value changed."
    }

    if (!(Set-DetectionNumberBoxValue $mainWindow.Handle "电压下限" "353")) {
        throw "Settings smoke: could not revert the voltage-min detector value."
    }
    Set-SettingsSearchFocus $mainWindow.Handle | Out-Null
    Start-Sleep -Milliseconds 900
    $applyRevertedDisabled = -not $applySettingsElement.Current.IsEnabled
    if (!$applyRevertedDisabled) {
        throw "Settings smoke: Apply stayed enabled after the detector value was reverted."
    }

    if (!(Set-DetectionNumberBoxValue $mainWindow.Handle "电压下限" "354")) {
        throw "Settings smoke: could not stage the detector value for Apply."
    }
    Set-SettingsSearchFocus $mainWindow.Handle | Out-Null
    Start-Sleep -Milliseconds 900
    if (!$applySettingsElement.Current.IsEnabled) {
        throw "Settings smoke: Apply is disabled before the staged save."
    }
    $settingsScrollElement = Get-AutomationElementById $mainWindow.Handle "SettingsScroll" $WaitSeconds
    $settingsScrollBoundsBeforeFeedback = Get-ElementBounds $settingsScrollElement
    $applySettingsElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 1400
    $applyAfterSaveDisabled = -not $applySettingsElement.Current.IsEnabled
    if (!$applyAfterSaveDisabled) {
        throw "Settings smoke: Apply stayed enabled after a successful save."
    }
    $applyFeedbackElement = Get-AutomationElementById $mainWindow.Handle "SettingsFeedbackBar" 3
    $applyFeedbackVisible = Test-ElementOnScreen $applyFeedbackElement $clientScreenRect
    if (!$applyFeedbackVisible) {
        throw "Settings smoke: Apply did not show the saved-and-applied feedback."
    }
    $settingsScrollBoundsAfterFeedback = Get-ElementBounds $settingsScrollElement
    $feedbackDidNotCompressContent = [Math]::Abs(
        $settingsScrollBoundsAfterFeedback.Height - $settingsScrollBoundsBeforeFeedback.Height) -le 1 `
        -and [Math]::Abs(
            $settingsScrollBoundsAfterFeedback.Y - $settingsScrollBoundsBeforeFeedback.Y) -le 1
    if (!$feedbackDidNotCompressContent) {
        throw "Settings smoke: feedback changed the settings viewport (before=$($settingsScrollBoundsBeforeFeedback.Height) DIP, after=$($settingsScrollBoundsAfterFeedback.Height) DIP)."
    }
    $detectionConfigPath = Join-Path $settingsDirectory "detection-config.json"
    if (!(Test-Path -LiteralPath $detectionConfigPath)) {
        throw "Settings smoke: Apply did not write the detection config file."
    }
    $appliedDetectionConfig = Get-Content -LiteralPath $detectionConfigPath -Raw | ConvertFrom-Json
    $appliedVoltageMin = $appliedDetectionConfig.V_MIN_THRESHOLD
    if ($appliedVoltageMin -ne 354) {
        throw "Settings smoke: Apply wrote V_MIN_THRESHOLD '$appliedVoltageMin', expected 354."
    }

    # Import/export coverage.  The picker host lives on the interactive
    # desktop, so a locked workstation cannot be automated; the state and
    # validation rules remain covered by xUnit and the source-contract tests.
    $appOwnsForeground = [DesktopSettingsSmokeNative]::GetForegroundWindow() -eq $mainWindow.Handle
    $pickerTestsSkipped = [bool]($interactiveDesktopUnavailable -or !$appOwnsForeground)
    $pickerTestsSkipReason = if ($interactiveDesktopUnavailable) {
        "desktop session locked or headless; file picker automation unavailable"
    }
    elseif (!$appOwnsForeground) {
        "another window owns the foreground; file picker automation unavailable"
    }
    else {
        ""
    }
    $importValidPath = Join-Path $inputDir "import-valid.json"
    $importInvalidPath = Join-Path $inputDir "import-invalid.json"
    $exportPath = Join-Path $inputDir "exported-detection-config.json"
    $exportCancelPath = Join-Path $inputDir "export-cancelled.json"
    @{
        V_MIN_THRESHOLD = 356
        V_MAX_THRESHOLD = 431
        current_overload = $true
        current_unbalance = $true
        power_factor = $true
        detail_output = $true
    } | ConvertTo-Json | Set-Content -LiteralPath $importValidPath -Encoding UTF8
    Set-Content -LiteralPath $importInvalidPath -Value '{ "V_MIN_THRESHOLD": ' -Encoding UTF8
    Remove-Item -LiteralPath $exportPath, $exportCancelPath -Force -ErrorAction SilentlyContinue

    $importValidSucceeded = $false
    $importInvalidRejected = $false
    $importCancelled = $false
    $dirtyImportCancelled = $false
    $dirtyImportConfirmed = $false
    $exportSucceeded = $false
    $exportCancelled = $false
    $pathLeakFree = $null

    if (!$pickerTestsSkipped) {
        if (!(Invoke-DetectionImport $importInvalidPath)) {
            throw "Settings smoke: the invalid import file picker did not open."
        }
        [void](Wait-ForAutomationNameLike $mainWindow.Handle "*检测设置文件格式无效*" $WaitSeconds)
        $voltageAfterInvalidImport = Get-DetectionNumberBoxValue $mainWindow.Handle "电压下限"
        if ($voltageAfterInvalidImport -ne 354) {
            throw "Settings smoke: an invalid import changed the voltage minimum to '$voltageAfterInvalidImport'."
        }
        $importInvalidRejected = $true

        if (!(Set-DetectionNumberBoxValue $mainWindow.Handle "电压下限" "355")) {
            throw "Settings smoke: could not stage a dirty detector value before import."
        }
        Set-SettingsSearchFocus $mainWindow.Handle | Out-Null
        Start-Sleep -Milliseconds 900
        if (!(Invoke-DetectionImport $importValidPath)) {
            throw "Settings smoke: the dirty-state import picker did not open."
        }
        [void](Wait-ForAutomationName $mainWindow.Handle "导入检测设置？" $WaitSeconds)
        $cancelImportButton = Get-AutomationElementByName $mainWindow.Handle "取消" $WaitSeconds
        $cancelImportButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 800
        $voltageAfterCancelledImport = Get-DetectionNumberBoxValue $mainWindow.Handle "电压下限"
        if ($voltageAfterCancelledImport -ne 355) {
            throw "Settings smoke: cancelling the dirty import confirmation changed the voltage minimum to '$voltageAfterCancelledImport'."
        }
        $dirtyImportCancelled = $true

        if (!(Invoke-DetectionImport $importValidPath)) {
            throw "Settings smoke: the valid import picker did not open."
        }
        [void](Wait-ForAutomationName $mainWindow.Handle "导入检测设置？" $WaitSeconds)
        $confirmImportButton = Get-AutomationElementByName $mainWindow.Handle "导入并替换" $WaitSeconds
        $confirmImportButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1200
        [void](Wait-ForAutomationNameLike $mainWindow.Handle "*检测设置已导入*" $WaitSeconds)
        $voltageAfterImport = Get-DetectionNumberBoxValue $mainWindow.Handle "电压下限"
        if ($voltageAfterImport -ne 356) {
            throw "Settings smoke: a valid import produced voltage minimum '$voltageAfterImport', expected 356."
        }
        $importValidSucceeded = $true

        if (!$applySettingsElement.Current.IsEnabled) {
            throw "Settings smoke: imported detection settings did not enable Apply."
        }
        $applySettingsElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 1400
        $importedDetectionConfig = Get-Content -LiteralPath $detectionConfigPath -Raw | ConvertFrom-Json
        if ($importedDetectionConfig.V_MIN_THRESHOLD -ne 356) {
            throw "Settings smoke: applying imported detection settings wrote V_MIN_THRESHOLD '$($importedDetectionConfig.V_MIN_THRESHOLD)'."
        }

        if (!(Invoke-DetectionExport $exportPath)) {
            throw "Settings smoke: the export file picker did not open."
        }
        if (!(Test-Path -LiteralPath $exportPath)) {
            throw "Settings smoke: export did not create a file."
        }
        $exportedDetectionConfig = Get-Content -LiteralPath $exportPath -Raw | ConvertFrom-Json
        if ($exportedDetectionConfig.V_MIN_THRESHOLD -ne 356) {
            throw "Settings smoke: export wrote V_MIN_THRESHOLD '$($exportedDetectionConfig.V_MIN_THRESHOLD)', expected the edited value 356."
        }
        $exportSucceeded = $true

        if (!(Cancel-DetectionFileDialog "ExportDetectionConfigButton")) {
            throw "Settings smoke: the export cancel picker did not open."
        }
        if (Test-Path -LiteralPath $exportCancelPath) {
            throw "Settings smoke: cancelling export created a file."
        }
        $exportCancelled = $true

        if (!(Cancel-DetectionFileDialog "ImportDetectionConfigButton")) {
            throw "Settings smoke: the import cancel picker did not open."
        }
        $voltageAfterCancelledPicker = Get-DetectionNumberBoxValue $mainWindow.Handle "电压下限"
        if ($voltageAfterCancelledPicker -ne 356) {
            throw "Settings smoke: cancelling the import picker changed the voltage minimum to '$voltageAfterCancelledPicker'."
        }
        $importCancelled = $true

        Assert-NoVisiblePathOrFileNameLeak $mainWindow.Handle $clientScreenRect "the Detection category after import/export"
        $pathLeakFree = $true
    }
    else {
        # The picker cannot open while the workstation is locked.  The static
        # checks above still verify the command wiring, path-free copy, and
        # .json-only picker configuration, and xUnit covers the service-level
        # valid/invalid/legacy cases.
        Write-Warning "Skipping import/export file-picker checks: $pickerTestsSkipReason"
        Assert-NoVisiblePathOrFileNameLeak $mainWindow.Handle $clientScreenRect "the Detection category"
        $pathLeakFree = $true
    }

    Select-SettingsCategory $mainWindow.Handle "报告与数据"
    Start-Sleep -Milliseconds 500
    $reportsSection = Wait-ForAutomationName $mainWindow.Handle "报告" $WaitSeconds
    $logsSection = Wait-ForAutomationName $mainWindow.Handle "运行记录" $WaitSeconds
    $recentLimitControl = Wait-ForAutomationName $mainWindow.Handle "报告历史上限" $WaitSeconds
    $logLimitControl = Wait-ForAutomationName $mainWindow.Handle "运行记录上限" $WaitSeconds
    $dataCleanupSection = Wait-ForAutomationName $mainWindow.Handle "数据与清理" $WaitSeconds
    $clearRuntimeLogButton = Wait-ForAutomationName $mainWindow.Handle "清空运行记录" $WaitSeconds
    $applyHiddenOutsideDetection = -not (Test-ElementOnScreen $applySettingsElement $clientScreenRect)
    $detectionHintHiddenOutsideDetection = -not (Test-ElementOnScreen $applyHintElement $clientScreenRect)
    if (!$applyHiddenOutsideDetection -or !$detectionHintHiddenOutsideDetection) {
        throw "Settings smoke: Apply and the detector hint must be hidden outside the Detection category (applyHidden=$applyHiddenOutsideDetection, hintHidden=$detectionHintHiddenOutsideDetection)."
    }
    $clearReportHistoryInSettings = $null -ne (Get-SettingsSurfaceElementByName $mainWindow.Handle "清空报告历史")
    $clearSavedSecretsInReports = $null -ne (Get-SettingsSurfaceElementByName $mainWindow.Handle "清除已保存的密钥")
    $resetInReports = $null -ne (Get-SettingsSurfaceElementByName $mainWindow.Handle "重置设置")
    if ($clearReportHistoryInSettings -or $clearSavedSecretsInReports -or $resetInReports) {
        throw "Settings smoke: duplicate report-history/reset/secret cleanup controls remain in the Reports category."
    }
    $settingsScreenshots["Reports"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-reports" $screenshotTimestamp).Path
    $settingsScreenshots["DataCleanup"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-data-cleanup" $screenshotTimestamp).Path

    Select-SettingsCategory $mainWindow.Handle "常规"
    $themeControl = Wait-ForAutomationName $mainWindow.Handle "应用主题" $WaitSeconds
    $backdropControl = Wait-ForAutomationName $mainWindow.Handle "窗口背景" $WaitSeconds
    $poetryToggle = Wait-ForAutomationName $mainWindow.Handle "顶部诗词" $WaitSeconds
    Bring-AutomationElementIntoView $mainWindow.Handle "诗词显示选项（可选）" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 200
    $poetryOptionsExpander = Expand-AutomationElement $mainWindow.Handle "诗词显示选项（可选）" $WaitSeconds
    Start-Sleep -Milliseconds 300
    $poetryServiceControl = Wait-ForAutomationName $mainWindow.Handle "顶部诗词来源" $WaitSeconds
    $poetryLanguageControl = Wait-ForAutomationName $mainWindow.Handle "诗词语言" $WaitSeconds
    $poetryGenreControl = Get-AutomationElementByNameAndControlType $mainWindow.Handle "诗词体裁" "ControlType.ComboBox" $WaitSeconds
    $poetryGenreById = Get-AutomationElementById $mainWindow.Handle "PoetryGenreComboBox" $WaitSeconds
    if ($poetryGenreById.Current.Name -ne "诗词体裁") {
        throw "Settings smoke: poetry genre combo is named '$($poetryGenreById.Current.Name)'."
    }
    $poetryGenreSelectionPattern = [System.Windows.Automation.SelectionPattern]$poetryGenreControl.GetCurrentPattern(
        [System.Windows.Automation.SelectionPattern]::Pattern)
    $poetryGenreSelection = $poetryGenreSelectionPattern.Current.GetSelection()
    $poetryGenreSelectedName = if ($poetryGenreSelection.Count -gt 0) {
        $poetryGenreSelection[0].Current.Name
    }
    else {
        ""
    }
    if ($poetryGenreSelectedName -ne "全部体裁（随机）") {
        throw "Settings smoke: poetry genre default is '$poetryGenreSelectedName', expected the random option."
    }
    $settingsScreenshots["General"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-general" $screenshotTimestamp).Path

    $startupTrayToggle = Wait-ForAutomationName $mainWindow.Handle "启动时隐藏到托盘" $WaitSeconds
    $autoStartToggle = Wait-ForAutomationName $mainWindow.Handle "登录后自动启动" $WaitSeconds
    $openWindowsStartupSettingsButton = Wait-ForAutomationName $mainWindow.Handle "打开 Windows 启动应用设置" $WaitSeconds

    Select-SettingsCategory $mainWindow.Handle "通知"
    $desktopNotificationToggle = Wait-ForAutomationName $mainWindow.Handle "桌面通知" $WaitSeconds
    $desktopNotificationTestButton = Wait-ForAutomationName $mainWindow.Handle "测试桌面通知" $WaitSeconds
    $desktopNotificationTestElement = Get-AutomationElementByName $mainWindow.Handle "测试桌面通知" $WaitSeconds
    $openWindowsNotificationSettingsButton = Wait-ForAutomationName $mainWindow.Handle "打开 Windows 通知设置" $WaitSeconds
    $ntfySection = Wait-ForAutomationName $mainWindow.Handle "外部消息推送" $WaitSeconds
    Bring-AutomationElementIntoView $mainWindow.Handle "推送服务设置（启用后生效）" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 200
    $ntfySettingsExpander = Expand-AutomationElement $mainWindow.Handle "推送服务设置（启用后生效）" $WaitSeconds
    Start-Sleep -Milliseconds 300
    $ntfyServerControl = Wait-ForAutomationName $mainWindow.Handle "ntfy 服务地址" $WaitSeconds
    $ntfyTestButton = Wait-ForAutomationName $mainWindow.Handle "发送 ntfy 测试推送" $WaitSeconds
    $ntfyStatusElement = Get-AutomationElementById $mainWindow.Handle "NtfyTestStatus" $WaitSeconds
    if ($ntfyStatusElement.Current.Name -ne "ntfy 测试推送状态") {
        throw "Settings smoke: ntfy status row is named '$($ntfyStatusElement.Current.Name)'."
    }
    $ntfyStatusName = $ntfyStatusElement.Current.Name
    Bring-AutomationElementIntoView $mainWindow.Handle "Bark 推送设置（启用后生效）" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 200
    $barkSettingsExpander = Expand-AutomationElement $mainWindow.Handle "Bark 推送设置（启用后生效）" $WaitSeconds
    Start-Sleep -Milliseconds 300
    $barkServerControl = Wait-ForAutomationName $mainWindow.Handle "Bark 服务地址" $WaitSeconds
    $barkDeviceKeyControl = Wait-ForAutomationName $mainWindow.Handle "Bark 设备密钥" $WaitSeconds
    $barkTestButton = Wait-ForAutomationName $mainWindow.Handle "发送 Bark 测试推送" $WaitSeconds
    $barkStatusElement = Get-AutomationElementById $mainWindow.Handle "BarkTestStatus" $WaitSeconds
    if ($barkStatusElement.Current.Name -ne "Bark 测试推送状态") {
        throw "Settings smoke: Bark status row is named '$($barkStatusElement.Current.Name)'."
    }
    $barkStatusName = $barkStatusElement.Current.Name
    $settingsScreenshots["Notifications"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-notifications" $screenshotTimestamp).Path

    # Test feedback stays inline; the page-level InfoBar belongs to page-level
    # actions such as Apply and must not duplicate the test result.
    Bring-AutomationElementIntoView $mainWindow.Handle "桌面通知测试" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 300
    try {
        $desktopNotificationToggleElement = Get-AutomationElementByNameAndControlType $mainWindow.Handle "桌面通知" "ControlType.CheckBox" 2
        $togglePattern = $desktopNotificationToggleElement.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        if ($togglePattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) {
            $togglePattern.Toggle()
            Start-Sleep -Milliseconds 300
        }
    }
    catch {
    }
    $desktopNotificationTestElement = Get-AutomationElementByNameAndControlType $mainWindow.Handle "测试桌面通知" "ControlType.Button" $WaitSeconds
    $desktopNotificationTestElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 900
    $desktopNotificationStatusElement = Get-AutomationElementById $mainWindow.Handle "DesktopNotificationTestStatus" $WaitSeconds
    $desktopNotificationStatusVisible = Test-ElementOnScreen $desktopNotificationStatusElement $clientScreenRect
    $desktopNotificationStatusText = $desktopNotificationStatusElement.Current.Name
    if (!$desktopNotificationStatusVisible -or [string]::IsNullOrWhiteSpace($desktopNotificationStatusText)) {
        throw "Settings smoke: desktop notification test did not report inline (visible=$desktopNotificationStatusVisible, text='$desktopNotificationStatusText')."
    }
    $settingsFeedbackVisible = $false
    try {
        $settingsFeedbackElement = Get-AutomationElementById $mainWindow.Handle "SettingsFeedbackBar" 1
        $settingsFeedbackVisible = Test-ElementOnScreen $settingsFeedbackElement $clientScreenRect
    }
    catch {
        # A closed InfoBar is removed from the automation tree.
    }
    if ($settingsFeedbackVisible) {
        throw "Settings smoke: desktop notification test duplicated its result in the page-level InfoBar."
    }
    $settingsScreenshots["Feedback"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-inline-feedback" $screenshotTimestamp).Path
    Select-SettingsCategory $mainWindow.Handle "常规"
    Start-Sleep -Milliseconds 600
    $settingsFeedbackClearedOnNavigation = $false
    try {
        $settingsFeedbackAfterNavigation = Get-AutomationElementById $mainWindow.Handle "SettingsFeedbackBar" 1
        $settingsFeedbackClearedOnNavigation = $settingsFeedbackAfterNavigation.Current.IsOffscreen
    }
    catch {
        $settingsFeedbackClearedOnNavigation = $true
    }
    if (!$settingsFeedbackClearedOnNavigation) {
        throw "Settings smoke: footer feedback stayed open after switching settings categories."
    }

    Select-SettingsCategory $mainWindow.Handle "智能助手"
    $llmSection = Wait-ForAutomationName $mainWindow.Handle "智能助手" $WaitSeconds
    Bring-AutomationElementIntoView $mainWindow.Handle "连接设置（启用后生效）" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 200
    $llmConnectionExpander = Expand-AutomationElement $mainWindow.Handle "连接设置（启用后生效）" $WaitSeconds
    Start-Sleep -Milliseconds 300
    $llmEndpointControl = Wait-ForAutomationName $mainWindow.Handle "LLM 服务地址" $WaitSeconds
    $llmTestButton = Wait-ForAutomationName $mainWindow.Handle "测试 LLM 连接" $WaitSeconds
    $llmStatusElement = Get-AutomationElementById $mainWindow.Handle "LlmConnectionStatus" $WaitSeconds
    if ($llmStatusElement.Current.Name -ne "LLM 连接测试状态") {
        throw "Settings smoke: LLM status row is named '$($llmStatusElement.Current.Name)'."
    }
    $llmStatusName = $llmStatusElement.Current.Name
    $settingsScreenshots["Integrations"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-integrations" $screenshotTimestamp).Path

    Select-SettingsCategory $mainWindow.Handle "应用更新"
    $updatesSection = Wait-ForAutomationName $mainWindow.Handle "应用更新" $WaitSeconds
    $updateStatusElement = Get-AutomationElementById $mainWindow.Handle "UpdateStatusHint" $WaitSeconds
    $updateStatusText = $updateStatusElement.Current.Name
    $updateStatusVisibleText = $updateStatusText

    # The About page owns the single primary version display.  The update
    # category must not print the version a second time.
    $fullVersionHash = $null
    $shortVersionHash = $null
    $updateCategoryShowsVersion = $updateStatusText -match '\d+\.\d+\.\d+'
    if ($updateCategoryShowsVersion -or
        $updateStatusText -notmatch '版本信息在.*关于.*查看') {
        throw "Settings smoke: the update category status hint is wrong: '$updateStatusText'."
    }

    $expectedVersion = $null
    $releaseInfo = Join-Path (Split-Path -Parent $appFull) "release-info.txt"
    if (Test-Path -LiteralPath $releaseInfo) {
        $versionLine = Get-Content -LiteralPath $releaseInfo | Where-Object { $_ -like "Version=*" } | Select-Object -First 1
        if (!$versionLine) {
            throw "Settings smoke: release-info.txt has no Version value."
        }

        $expectedVersion = ($versionLine -replace '^Version=', '').Trim()
    }

    $checkUpdatesButton = Get-AutomationElementByName $mainWindow.Handle "检查更新" $WaitSeconds
    $openUpdatePageButton = Get-AutomationElementByName $mainWindow.Handle "获取更新" $WaitSeconds
    $checkUpdatesButtonName = $checkUpdatesButton.Current.Name
    $openUpdatePageButtonName = $openUpdatePageButton.Current.Name
    $updateCheckStatusElement = Get-AutomationElementById $mainWindow.Handle "UpdateCheckStatus" $WaitSeconds
    $updateDownloadStatusElement = Get-AutomationElementById $mainWindow.Handle "UpdateDownloadStatus" $WaitSeconds
    if ($updateCheckStatusElement.Current.Name -ne "更新检查状态") {
        throw "Settings smoke: update check status row is named '$($updateCheckStatusElement.Current.Name)'."
    }
    if ($updateDownloadStatusElement.Current.Name -ne "更新下载状态") {
        throw "Settings smoke: update download status row is named '$($updateDownloadStatusElement.Current.Name)'."
    }

    # The responsive action-grid helper rebuilds the update card's rows.  The
    # two inline status rows are extra children and must stay below the
    # buttons; collapsing them into the button row would overlap and hide the
    # operation feedback the user needs while a check or download runs.
    Bring-AutomationElementIntoView $mainWindow.Handle "检查更新" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 300
    try {
        $settingsScrollElement = Get-AutomationElementById $mainWindow.Handle "SettingsScroll" $WaitSeconds
        $settingsScrollPattern = [System.Windows.Automation.ScrollPattern]$settingsScrollElement.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
        $settingsScrollPattern.SetScrollPercent(
            [System.Windows.Automation.ScrollPattern]::NoScroll,
            100)
    }
    catch {
        # The polling below still reports a useful failure if the page cannot
        # scroll to expose the update card's status rows.
    }

    # The responsive action-grid helper and the scroll viewer settle a few
    # frames after the scroll request.  Poll for two consecutive stable bounds
    # instead of assuming a fixed 500 ms is enough on every machine.
    $updateBoundsDeadline = (Get-Date).AddSeconds($WaitSeconds)
    $lastUpdateBoundsSignature = $null
    $stableUpdateBoundsPasses = 0
    do {
        Start-Sleep -Milliseconds 200
        $checkUpdatesBounds = Get-ElementBounds $checkUpdatesButton
        $openUpdatePageBounds = Get-ElementBounds $openUpdatePageButton
        $updateCheckStatusBounds = Get-ElementBounds $updateCheckStatusElement
        $updateDownloadStatusBounds = Get-ElementBounds $updateDownloadStatusElement
        $updateBoundsSignature = "{0},{1},{2},{3},{4},{5}" -f `
            $checkUpdatesBounds.Y, `
            $openUpdatePageBounds.Y, `
            $updateCheckStatusBounds.Y, `
            $updateCheckStatusBounds.Height, `
            $updateDownloadStatusBounds.Y, `
            $updateDownloadStatusBounds.Height
        if ($updateCheckStatusBounds.Height -gt 0 `
            -and $updateDownloadStatusBounds.Height -gt 0 `
            -and $updateBoundsSignature -eq $lastUpdateBoundsSignature) {
            $stableUpdateBoundsPasses++
        }
        else {
            $stableUpdateBoundsPasses = 0
        }

        $lastUpdateBoundsSignature = $updateBoundsSignature
    } while ($stableUpdateBoundsPasses -lt 2 -and (Get-Date) -lt $updateBoundsDeadline)

    $commandRowBottom = [Math]::Max(
        $checkUpdatesBounds.Y + $checkUpdatesBounds.Height,
        $openUpdatePageBounds.Y + $openUpdatePageBounds.Height)
    $updateStatusRowsBelowCommands = $updateCheckStatusBounds.Height -gt 0 `
        -and $updateDownloadStatusBounds.Height -gt 0 `
        -and $updateCheckStatusBounds.Y -ge $commandRowBottom - 2 `
        -and $updateDownloadStatusBounds.Y -ge $updateCheckStatusBounds.Y + $updateCheckStatusBounds.Height - 2
    if (!$updateStatusRowsBelowCommands) {
        throw "Settings smoke: update status rows overlap or precede the update buttons (buttons bottom=$([Math]::Round($commandRowBottom, 1)), check Y=$($updateCheckStatusBounds.Y), download Y=$($updateDownloadStatusBounds.Y))."
    }

    $updateCheckStatusName = $updateCheckStatusElement.Current.Name
    $updateDownloadStatusName = $updateDownloadStatusElement.Current.Name
    Bring-AutomationElementIntoView $mainWindow.Handle "高级更新选项" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 200
    $advancedUpdateExpander = Expand-AutomationElement $mainWindow.Handle "高级更新选项" $WaitSeconds
    Start-Sleep -Milliseconds 300
    $updateFeedControl = Wait-ForAutomationName $mainWindow.Handle "更新通道地址" $WaitSeconds
    $settingsScreenshots["Maintenance"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-maintenance" $screenshotTimestamp).Path

    # About is a normal seventh category with its own page.  The version,
    # system/hardware rows and diagnostics must be present without opening a
    # ContentDialog, and the collapsed technical details must stay off-screen.
    Select-SettingsCategory $mainWindow.Handle "关于"
    Start-Sleep -Milliseconds 700
    $aboutPageTitle = Wait-ForAutomationName $mainWindow.Handle "应用信息" $WaitSeconds
    $aboutVersionElement = Get-AutomationElementById $mainWindow.Handle "AboutVersionText" $WaitSeconds
    $aboutVersionText = $aboutVersionElement.Current.Name
    if ($expectedVersion -and $aboutVersionText -ne $expectedVersion) {
        throw "Settings smoke: About version is '$aboutVersionText', expected package version '$expectedVersion'."
    }
    if ($aboutVersionText -match '\+') {
        throw "Settings smoke: the primary About version '$aboutVersionText' must not include build metadata."
    }
    $aboutOsElement = Get-AutomationElementById $mainWindow.Handle "AboutOsText" $WaitSeconds
    $aboutCpuElement = Get-AutomationElementById $mainWindow.Handle "AboutCpuText" $WaitSeconds
    $aboutMemoryElement = Get-AutomationElementById $mainWindow.Handle "AboutMemoryText" $WaitSeconds
    $aboutInstallModeElement = Get-AutomationElementById $mainWindow.Handle "AboutInstallModeText" $WaitSeconds
    $aboutArchitectureElement = Get-AutomationElementById $mainWindow.Handle "AboutArchitectureText" $WaitSeconds
    $aboutSystemTexts = [ordered]@{
        Os = $aboutOsElement.Current.Name
        Cpu = $aboutCpuElement.Current.Name
        Memory = $aboutMemoryElement.Current.Name
        InstallMode = $aboutInstallModeElement.Current.Name
        Architecture = $aboutArchitectureElement.Current.Name
    }
    foreach ($entry in $aboutSystemTexts.GetEnumerator()) {
        if ([string]::IsNullOrWhiteSpace($entry.Value) -or
            $entry.Value -eq "读取中…" -or
            $entry.Value -eq "未知") {
            throw "Settings smoke: About $($entry.Key) value is '$($entry.Value)'."
        }
    }
    $aboutDiagnosticsExpander = Get-AutomationElementById $mainWindow.Handle "AboutDiagnosticsExpander" $WaitSeconds
    if ($aboutDiagnosticsExpander.Current.Name -ne "诊断") {
        throw "Settings smoke: About diagnostics expander is named '$($aboutDiagnosticsExpander.Current.Name)'."
    }
    Bring-AutomationElementIntoView $mainWindow.Handle "诊断" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 200
    $aboutDiagnosticsExpanderName = Expand-AutomationElement $mainWindow.Handle "诊断" $WaitSeconds
    Start-Sleep -Milliseconds 500
    $refreshAboutDiagnosticsButton = Wait-ForAutomationName $mainWindow.Handle "刷新诊断" $WaitSeconds
    $refreshAboutDiagnosticsElement = Get-AutomationElementByName $mainWindow.Handle "刷新诊断" $WaitSeconds
    $refreshAboutDiagnosticsElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 800
    $aboutTechnicalInfoExpander = Get-AutomationElementById $mainWindow.Handle "AboutTechnicalInfoExpander" $WaitSeconds
    $aboutTechnicalState = $aboutTechnicalInfoExpander.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Current.ExpandCollapseState
    if ($aboutTechnicalState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
        throw "Settings smoke: About technical details must start collapsed."
    }
    $aboutTechnicalTextVisible = $false
    try {
        $aboutTechnicalText = Get-AutomationElementById $mainWindow.Handle "AboutTechnicalDetailsText" 1
        $aboutTechnicalTextVisible = Test-ElementOnScreen $aboutTechnicalText $clientScreenRect
    }
    catch {
    }
    if ($aboutTechnicalTextVisible) {
        throw "Settings smoke: About technical details are visible before the user expands them."
    }
    $aboutMaintenanceSection = Get-AutomationElementByName $mainWindow.Handle "维护与安全" $WaitSeconds
    Bring-AutomationElementIntoView $mainWindow.Handle "重置设置" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 400
    $resetSettingsElement = Get-AutomationElementByName $mainWindow.Handle "重置设置" $WaitSeconds
    $clearSavedSecretsElement = Get-AutomationElementByName $mainWindow.Handle "清除已保存的密钥" $WaitSeconds
    $resetSettingsButton = $resetSettingsElement.Current.Name
    $settingsResetVisible = Test-ElementOnScreen $resetSettingsElement $clientScreenRect
    Bring-AutomationElementIntoView $mainWindow.Handle "清除已保存的密钥" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 400
    $secretsVisibleInAbout = Test-ElementOnScreen $clearSavedSecretsElement $clientScreenRect
    $clearSavedSecretsButton = $clearSavedSecretsElement.Current.Name
    if (!$settingsResetVisible -or !$secretsVisibleInAbout) {
        throw "Settings smoke: 维护与安全 in About must expose reset and secret cleanup (reset=$settingsResetVisible, secrets=$secretsVisibleInAbout)."
    }
    $copyDiagnosticsElement = Get-AutomationElementByNameAndControlType $mainWindow.Handle "复制诊断信息" "ControlType.Button" $WaitSeconds
    Bring-AutomationElementIntoView $mainWindow.Handle "复制诊断信息" $WaitSeconds | Out-Null
    Start-Sleep -Milliseconds 300
    $copyDiagnosticsElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 900
    $aboutClipboardText = ""
    try {
        $aboutClipboardText = (Get-Clipboard -Raw).Trim()
    }
    catch {
    }
    $aboutCopyVerified = $false
    $aboutCopyClipboardSkipped = $false
    if ([string]::IsNullOrWhiteSpace($aboutClipboardText)) {
        if ($interactiveDesktopUnavailable) {
            # A locked/headless desktop rejects clipboard reads; the command
            # and text composition are covered by xUnit.
            $aboutCopyClipboardSkipped = $true
            Write-Warning "Skipping clipboard-content verification because the session is locked or headless."
        }
        else {
            throw "Settings smoke: 复制诊断信息 produced an empty clipboard."
        }
    }
    else {
        foreach ($required in @('操作系统:', '处理器:', '内存:', '系统架构:', '安装方式:', '构建:', '桌面健康', '检测功能:', '应用文件:')) {
            if ($aboutClipboardText -notmatch [regex]::Escape($required)) {
                throw "Settings smoke: 复制诊断信息 is missing '$required' from the About page snapshot."
            }
        }
        if ($aboutClipboardText -match '检测功能: 检测功能(\r|\n|$)') {
            throw "Settings smoke: About diagnostics printed the duplicated label '检测功能: 检测功能'."
        }
        if ($aboutClipboardText -notmatch '检测功能: 检测功能可用') {
            throw "Settings smoke: About diagnostics must describe the detector as 检测功能可用."
        }
        if ($aboutClipboardText -match '应用文件: .*不完整') {
            throw "Settings smoke: a development or complete package was reported as 应用文件不完整."
        }
        if ($aboutClipboardText -match '[A-Za-z]:\\') {
            throw "Settings smoke: 复制诊断信息 leaked a local path."
        }
        $aboutCopyVerified = $true
    }
    $settingsScreenshots["About"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-about" $screenshotTimestamp).Path

    # Escape must close Settings from any focused control and return focus to
    # the title-bar gear, so a keyboard user is not stranded on a collapsed page.
    $escapeSearch = Get-AutomationElementByName $mainWindow.Handle "搜索设置" $WaitSeconds
    $escapeSearchFocused = Set-SettingsSearchFocus $mainWindow.Handle
    if (!$escapeSearchFocused) {
        throw "Settings smoke: could not focus the Settings search box through UI Automation."
    }
    Start-Sleep -Milliseconds 400
    $stuckEscBeforeSearchEscape = Test-EscapePopupVisible $mainWindow.Handle
    Send-EscapeToWindow $mainWindow.Handle
    $settingsClosedBySearchEscape = -not (Test-SettingsPageVisible $mainWindow.Handle)
    if (!$settingsClosedBySearchEscape) {
        # Escape is owned by the topmost layer.  If a suggestion list or
        # combo box was open, the first press dismissed it; the second
        # press closes Settings.
        Send-EscapeToWindow $mainWindow.Handle
        $settingsClosedBySearchEscape = -not (Test-SettingsPageVisible $mainWindow.Handle)
    }
    $focusedAfterSearchEscape = [System.Windows.Automation.AutomationElement]::FocusedElement
    $focusRestoredAfterSearchEscape = $interactiveDesktopUnavailable -or (($focusedAfterSearchEscape -ne $null) -and ($focusedAfterSearchEscape.Current.AutomationId -eq "SettingsTitleBarButton"))
    if (!$focusRestoredAfterSearchEscape) {
        # Focus moves to the gear as the exit transition starts.  A single
        # immediate read raced that hand-off on a 960x520 window even though
        # the page had already closed, so poll briefly before failing.
        $focusDeadline = (Get-Date).AddSeconds(2)
        do {
            Start-Sleep -Milliseconds 100
            $focusedAfterSearchEscape = [System.Windows.Automation.AutomationElement]::FocusedElement
            $focusRestoredAfterSearchEscape = $interactiveDesktopUnavailable -or (($focusedAfterSearchEscape -ne $null) -and ($focusedAfterSearchEscape.Current.AutomationId -eq "SettingsTitleBarButton"))
        } while (!$focusRestoredAfterSearchEscape -and (Get-Date) -lt $focusDeadline)
    }
    $stuckEscAfterSearchEscape = Test-EscapePopupVisible $mainWindow.Handle
    if (!$settingsClosedBySearchEscape) {
        throw "Settings smoke: Escape did not close the Settings page from the search box."
    }

    if (!$focusRestoredAfterSearchEscape) {
        throw "Settings smoke: Escape from the search box did not restore focus to the title-bar Settings button."
    }

    if ($stuckEscBeforeSearchEscape -or $stuckEscAfterSearchEscape) {
        throw "Settings smoke: a stray 'Esc' accelerator popup is visible over the page."
    }

    # Ctrl+, is the conventional Settings shortcut and must work from the shell.
    [DesktopSettingsSmokeNative]::SetForegroundWindow($mainWindow.Handle) | Out-Null
    Start-Sleep -Milliseconds 300
    $ctrlCommaTested = [DesktopSettingsSmokeNative]::GetForegroundWindow() -eq $mainWindow.Handle
    $ctrlCommaOpenedSettings = $false
    if ($ctrlCommaTested) {
        [System.Windows.Forms.SendKeys]::SendWait("^,")
        Start-Sleep -Milliseconds 900
        $ctrlCommaOpenedSettings = Test-SettingsPageVisible $mainWindow.Handle
        if (!$ctrlCommaOpenedSettings) {
            throw "Settings smoke: Ctrl+, did not open the Settings page."
        }
    }
    else {
        Open-SettingsFromGear $mainWindow.Handle
    }

    # Alt+Left returns from Settings to the workbench.
    $altLeftTested = [DesktopSettingsSmokeNative]::GetForegroundWindow() -eq $mainWindow.Handle
    $altLeftClosedSettings = $false
    if ($altLeftTested) {
        [System.Windows.Forms.SendKeys]::SendWait("%{LEFT}")
        Start-Sleep -Milliseconds 900
        $altLeftClosedSettings = -not (Test-SettingsPageVisible $mainWindow.Handle)
        if (!$altLeftClosedSettings) {
            throw "Settings smoke: Alt+Left did not return to the workbench."
        }
    }
    else {
        $escapeNavButton = Get-AutomationElementByName $mainWindow.Handle "返回工作台" $WaitSeconds
        $escapeNavButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 700
        $altLeftClosedSettings = $false
    }

    if (!(Test-SettingsPageVisible $mainWindow.Handle)) {
        Open-SettingsFromGear $mainWindow.Handle
    }

    # Escape must also work after focus moved through navigation.
    $escapeNav = Get-AutomationElementById $mainWindow.Handle "SettingsNav_Detection" $WaitSeconds
    $escapeNav.SetFocus()
    Start-Sleep -Milliseconds 400
    Send-EscapeToWindow $mainWindow.Handle
    $settingsClosedByEscape = -not (Test-SettingsPageVisible $mainWindow.Handle)
    $focusedAfterEscape = [System.Windows.Automation.AutomationElement]::FocusedElement
    $focusRestoredAfterEscape = $interactiveDesktopUnavailable -or (($focusedAfterEscape -ne $null) -and ($focusedAfterEscape.Current.AutomationId -eq "SettingsTitleBarButton"))
    if (!$settingsClosedByEscape) {
        throw "Settings smoke: Escape did not close the Settings page from navigation."
    }

    if (!$focusRestoredAfterEscape) {
        throw "Settings smoke: Escape from navigation did not restore focus to the title-bar Settings button."
    }

    # A focused ComboBox and a focused TextBox must also hand Escape to the page.
    Open-SettingsFromGear $mainWindow.Handle
    Select-SettingsCategory $mainWindow.Handle "报告与数据"
    $settingsComboBox = Get-AutomationElementByNameAndControlType $mainWindow.Handle "报告历史上限" "ControlType.ComboBox" $WaitSeconds
    $settingsComboBox.SetFocus()
    Start-Sleep -Milliseconds 300
    Send-EscapeToWindow $mainWindow.Handle
    $settingsClosedByComboEscape = -not (Test-SettingsPageVisible $mainWindow.Handle)
    $focusedAfterComboEscape = [System.Windows.Automation.AutomationElement]::FocusedElement
    $focusRestoredAfterComboEscape = $interactiveDesktopUnavailable -or (($focusedAfterComboEscape -ne $null) -and ($focusedAfterComboEscape.Current.AutomationId -eq "SettingsTitleBarButton"))
    if (!$settingsClosedByComboEscape) {
        throw "Settings smoke: Escape did not close the Settings page from a ComboBox."
    }

    if (!$focusRestoredAfterComboEscape) {
        throw "Settings smoke: Escape from a ComboBox did not restore focus to the title-bar Settings button."
    }

    Open-SettingsFromGear $mainWindow.Handle
    Select-SettingsCategory $mainWindow.Handle "应用更新"
    # The corrected update card now keeps both status rows below the buttons;
    # that makes the trailing advanced-expander rows sit below the compact
    # fold, where WinUI does not expose their automation peers until scrolled.
    try {
        $settingsScrollElement = Get-AutomationElementById $mainWindow.Handle "SettingsScroll" $WaitSeconds
        $settingsScrollPattern = [System.Windows.Automation.ScrollPattern]$settingsScrollElement.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
        $settingsScrollPattern.SetScrollPercent(
            [System.Windows.Automation.ScrollPattern]::NoScroll,
            100)
        Start-Sleep -Milliseconds 500
    }
    catch {
    }

    $settingsTextBox = Get-AutomationElementByNameAndControlType $mainWindow.Handle "更新通道地址" "ControlType.Edit" $WaitSeconds
    $settingsTextBox.SetFocus()
    Start-Sleep -Milliseconds 300
    Send-EscapeToWindow $mainWindow.Handle
    $settingsClosedByTextBoxEscape = -not (Test-SettingsPageVisible $mainWindow.Handle)
    $focusedAfterTextBoxEscape = [System.Windows.Automation.AutomationElement]::FocusedElement
    $focusRestoredAfterTextBoxEscape = $interactiveDesktopUnavailable -or (($focusedAfterTextBoxEscape -ne $null) -and ($focusedAfterTextBoxEscape.Current.AutomationId -eq "SettingsTitleBarButton"))
    if (!$settingsClosedByTextBoxEscape) {
        throw "Settings smoke: Escape did not close the Settings page from a TextBox."
    }

    if (!$focusRestoredAfterTextBoxEscape) {
        throw "Settings smoke: Escape from a TextBox did not restore focus to the title-bar Settings button."
    }

    # About is a page, not a dialog: a single Escape from About must close
    # Settings directly and restore focus to the title-bar gear.
    Open-SettingsFromGear $mainWindow.Handle
    Select-SettingsCategory $mainWindow.Handle "关于"
    Start-Sleep -Milliseconds 500
    Send-EscapeToWindow $mainWindow.Handle
    $settingsClosedAfterAboutEscape = -not (Test-SettingsPageVisible $mainWindow.Handle)
    $focusedAfterAboutEscape = [System.Windows.Automation.AutomationElement]::FocusedElement
    $focusRestoredAfterAboutEscape = $interactiveDesktopUnavailable -or (($focusedAfterAboutEscape -ne $null) -and ($focusedAfterAboutEscape.Current.AutomationId -eq "SettingsTitleBarButton"))
    if (!$settingsClosedAfterAboutEscape) {
        throw "Settings smoke: Escape did not close the Settings page from About."
    }

    if (!$focusRestoredAfterAboutEscape) {
        throw "Settings smoke: Escape from About did not restore focus to the title-bar Settings button."
    }

    $stuckEscAfterAllEscape = Test-EscapePopupVisible $mainWindow.Handle
    if ($stuckEscAfterAllEscape) {
        throw "Settings smoke: a stray 'Esc' accelerator popup remained after closing Settings."
    }

    # Ten consecutive category switches must each land on the expected
    # category.  The section instances are cached and re-parented, so a stale
    # panel would leave the previous content on screen.
    Open-SettingsFromGear $mainWindow.Handle
    $categorySwitchTitles = [ordered]@{
        "检测" = "检测设置"
        "报告与数据" = "报告"
        "常规" = "窗口与启动"
        "通知" = "桌面通知"
        "智能助手" = "智能助手"
        "应用更新" = "应用更新"
        "关于" = "应用信息"
    }
    $categorySwitchSequence = @(
        "检测",
        "报告与数据",
        "常规",
        "通知",
        "智能助手",
        "应用更新",
        "关于",
        "检测",
        "报告与数据",
        "常规",
        "通知"
    )
    $categorySwitchResults = @()
    foreach ($category in $categorySwitchSequence) {
        Select-SettingsCategory $mainWindow.Handle $category
        Start-Sleep -Milliseconds 350
        $expectedTitle = $categorySwitchTitles[$category]
        $titleElement = Get-AutomationElementByName $mainWindow.Handle $expectedTitle $WaitSeconds
        if (!(Test-ElementOnScreen $titleElement $clientScreenRect)) {
            throw "Settings smoke: category '$category' did not show '$expectedTitle' after switching."
        }
        $categorySwitchResults += [pscustomobject]@{
            Category = $category
            SectionTitle = $expectedTitle
        }
    }

    # While a run is active the Apply command must be disabled even if the
    # detector settings are clean.  The generated CSV keeps the run alive long
    # enough to open Settings and observe the running banner.
    Send-EscapeToWindow $mainWindow.Handle
    if (Test-SettingsPageVisible $mainWindow.Handle) {
        $headerBack = Get-AutomationElementById $mainWindow.Handle "SettingsBackButton" $WaitSeconds
        $headerBack.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 900
    }
    $runStartElement = Get-AutomationElementByNameAndControlType $mainWindow.Handle "开始检测" "ControlType.Button" $WaitSeconds
    $runStartElement.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
    $runningSettingsButton = Get-AutomationElementById $mainWindow.Handle "SettingsTitleBarButton" $WaitSeconds
    $runningSettingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    [void](Wait-ForAutomationName $mainWindow.Handle "搜索设置" $WaitSeconds)
    Select-SettingsCategory $mainWindow.Handle "检测"
    $runningBannerElement = Get-AutomationElementById $mainWindow.Handle "SettingsRunningBanner" 5
    $runningBannerVisible = Test-ElementOnScreen $runningBannerElement $clientScreenRect
    $applyDisabledWhileRunning = -not $applySettingsElement.Current.IsEnabled
    $runningHintElement = Get-AutomationElementById $mainWindow.Handle "SettingsApplyHint" $WaitSeconds
    $runningHintText = $runningHintElement.Current.Name
    $runningHintExplainsWait = $runningHintText -match '运行结束后可应用'
    if (!$runningBannerVisible -or !$applyDisabledWhileRunning -or !$runningHintExplainsWait) {
        throw "Settings smoke: while running Apply must be disabled and the hint must say 运行结束后可应用 (banner=$runningBannerVisible, disabled=$applyDisabledWhileRunning, hint='$runningHintText')."
    }
    $settingsScreenshots["Running"] = (Save-WindowScreenshot $mainWindow.Handle $outputFull "settings-running" $screenshotTimestamp).Path

    $settingsJson = Get-Content -Path $settingsPath -Raw | ConvertFrom-Json
    if ($settingsJson.SettingsVersion -ne 10) {
        throw "Settings smoke failed: SettingsVersion was '$($settingsJson.SettingsVersion)', expected '10'."
    }

    $removedShortcutSettings = @(
        "EnableGlobalHotkeys",
        "EnableQuickActionsShortcut",
        "SelectedQuickActionsShortcutIndex"
    )
    foreach ($propertyName in $removedShortcutSettings) {
        if ($settingsJson.PSObject.Properties.Name -contains $propertyName) {
            throw "Settings smoke failed: removed shortcut setting '$propertyName' is still persisted."
        }
    }

    $resultPath = Join-Path $outputFull "settings-smoke-$timestamp.json"
    [pscustomobject]@{
        AppPath = $appFull
        SettingsDirectory = $settingsDirectory
        SettingsPath = $settingsPath
        ProcessId = $process.Id
        MainWindowTitle = $mainWindow.Title
        SettingsTitle = $settingsTitle
        SettingsSearchBox = $settingsSearchBox
        ThemeControl = $themeControl
        BackdropControl = $backdropControl
        PoetryToggle = $poetryToggle
        PoetryOptionsExpander = $poetryOptionsExpander
        PoetryServiceControl = $poetryServiceControl
        PoetryLanguageControl = $poetryLanguageControl
        PoetryGenreControl = $poetryGenreControl
        PoetryGenreSelectedName = $poetryGenreSelectedName
        ThresholdsSection = $thresholdsSection
        RulesSection = $rulesSection
        ImportDetectionButton = $importDetectionButton
        ExportDetectionButton = $exportDetectionButton
        ImportVisibleInDetection = $importVisibleInDetection
        ExportVisibleInDetection = $exportVisibleInDetection
        ImportExportBelowHeader = $importExportBelowHeader
        ImportExportWithinClient = $importExportWithinClient
        ImportButtonBounds = $importBounds
        ExportButtonBounds = $exportBounds
        ImportValidSucceeded = $importValidSucceeded
        ImportInvalidRejected = $importInvalidRejected
        ImportCancelled = $importCancelled
        DirtyImportCancelled = $dirtyImportCancelled
        DirtyImportConfirmed = $importValidSucceeded
        ExportSucceeded = $exportSucceeded
        ExportCancelled = $exportCancelled
        PickerTestsSkipped = $pickerTestsSkipped
        PickerTestsSkipReason = $pickerTestsSkipReason
        DesktopSessionLocked = [bool]$desktopSessionLocked
        HeadlessSession = [bool]$headlessSession
        FocusAssertionsSkipped = [bool]$interactiveDesktopUnavailable
        EscapeViaBackButtonWhenLocked = [bool]$interactiveDesktopUnavailable
        PathLeakFree = $pathLeakFree
        ReportsSection = $reportsSection
        LogsSection = $logsSection
        DataCleanupSection = $dataCleanupSection
        ResetSettingsButton = $resetSettingsButton
        ClearReportHistoryInSettings = $clearReportHistoryInSettings
        ClearRuntimeLogButton = $clearRuntimeLogButton
        ClearSavedSecretsButton = $clearSavedSecretsButton
        ClearSavedSecretsInAbout = $secretsVisibleInAbout
        ResetInReports = $resetInReports
        ApplyHiddenOutsideDetection = $applyHiddenOutsideDetection
        DetectionHintHiddenOutsideDetection = $detectionHintHiddenOutsideDetection
        VoltageMinThreshold = $voltageMinThreshold
        VoltageMaxThreshold = $voltageMaxThreshold
        CurrentMaxThreshold = $currentMaxThreshold
        PowerFactorMinThreshold = $powerFactorMinThreshold
        TemperatureMaxThreshold = $temperatureMaxThreshold
        FreezeCountThreshold = $freezeCountThreshold
        MoreThresholdsExpander = $moreThresholdsExpander
        CurrentUnbalanceMaxThreshold = $currentUnbalanceMaxThreshold
        ActivePowerMinThreshold = $activePowerMinThreshold
        TemperatureMinThreshold = $temperatureMinThreshold
        CurrentActiveMinThreshold = $currentActiveMinThreshold
        FreezeStdThreshold = $freezeStdThreshold
        VoltageImbalanceThreshold = $voltageImbalanceThreshold
        VoltageUnitHint = $voltageUnitHint
        CurrentUnitHint = $currentUnitHint
        RatioUnitHint = $ratioUnitHint
        SampleCountHint = $sampleCountHint
        CurrentOverloadRule = $currentOverloadRule
        CurrentUnbalanceRule = $currentUnbalanceRule
        PowerFactorRule = $powerFactorRule
        DetailOutputRule = $detailOutputRule
        DesktopNotificationToggle = $desktopNotificationToggle
        DesktopNotificationTestButton = $desktopNotificationTestButton
        OpenWindowsNotificationSettingsButton = $openWindowsNotificationSettingsButton
        StartupTrayToggle = $startupTrayToggle
        AutoStartToggle = $autoStartToggle
        OpenWindowsStartupSettingsButton = $openWindowsStartupSettingsButton
        LlmSection = $llmSection
        LlmConnectionExpander = $llmConnectionExpander
        LlmEndpointControl = $llmEndpointControl
        LlmTestButton = $llmTestButton
        LlmStatusName = $llmStatusName
        NtfySection = $ntfySection
        NtfySettingsExpander = $ntfySettingsExpander
        NtfyServerControl = $ntfyServerControl
        NtfyTestButton = $ntfyTestButton
        NtfyStatusName = $ntfyStatusName
        BarkSettingsExpander = $barkSettingsExpander
        BarkServerControl = $barkServerControl
        BarkDeviceKeyControl = $barkDeviceKeyControl
        BarkTestButton = $barkTestButton
        BarkStatusName = $barkStatusName
        UpdatesSection = $updatesSection
        AdvancedUpdateExpander = $advancedUpdateExpander
        UpdateStatusText = $updateStatusText
        UpdateStatusVisibleText = $updateStatusVisibleText
        UpdateCategoryShowsVersion = $updateCategoryShowsVersion
        UpdateFullVersionHash = $fullVersionHash
        UpdateShortVersionHash = $shortVersionHash
        CheckUpdatesButton = $checkUpdatesButtonName
        OpenUpdatePageButton = $openUpdatePageButtonName
        UpdateCheckStatusName = $updateCheckStatusName
        UpdateDownloadStatusName = $updateDownloadStatusName
        UpdateStatusRowsBelowCommands = $updateStatusRowsBelowCommands
        UpdateCheckStatusBounds = $updateCheckStatusBounds
        UpdateDownloadStatusBounds = $updateDownloadStatusBounds
        UpdateFeedControl = $updateFeedControl
        RemovedShortcutSettingsPersisted = @($removedShortcutSettings | Where-Object { $settingsJson.PSObject.Properties.Name -contains $_ })
        SettingsVersion = $settingsJson.SettingsVersion
        SkipStartupIntegrationMutation = [bool]$SkipStartupIntegrationMutation
        ThemeIndex = $ThemeIndex
        AboutDiagnosticsExpander = $aboutDiagnosticsExpanderName
        RefreshAboutDiagnosticsButton = $refreshAboutDiagnosticsButton
        AboutPageTitle = $aboutPageTitle
        AboutVersionText = $aboutVersionText
        AboutSystemTexts = $aboutSystemTexts
        AboutCategorySearchSelected = if ($interactiveDesktopUnavailable) { $null } else { $aboutSearchSelected }
        AboutTechnicalDetailsCollapsed = ($aboutTechnicalState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed)
        RecentLimitControl = $recentLimitControl
        LogLimitControl = $logLimitControl
        ApplySettingsButton = $applySettingsButton
        ApplyInitiallyDisabled = $applyInitiallyDisabled
        ApplyEditedEnabled = $applyEditedEnabled
        ApplyRevertedDisabled = $applyRevertedDisabled
        ApplyAfterSaveDisabled = $applyAfterSaveDisabled
        ApplyFeedbackVisible = $applyFeedbackVisible
        AppliedVoltageMin = $appliedVoltageMin
        ApplyDisabledWhileRunning = $applyDisabledWhileRunning
        RunningBannerVisible = $runningBannerVisible
        RunningHintText = $runningHintText
        RunningHintExplainsWait = $runningHintExplainsWait
        SettingsNavigationCount = 7
        SettingsNavigationNames = $settingsNavigationNames
        SettingsBackButtonBounds = $backBounds
        SettingsBackButtonInHeader = $backInHeader
        ApplyButtonBounds = $applyBounds
        SettingsHeaderActionsOnOneRow = $headerActionsOnOneRow
        SettingsHeaderTitleSeparated = $headerTitleSeparated
        SettingsHeaderFullyVisible = $headerFullyVisible
        SettingsSearchBounds = $settingsSearchBounds
        SettingsSearchInPane = $settingsSearchInPane
        SettingsSearchVisible = $settingsSearchVisible
        SettingsSearchNoResultsVisible = $settingsSearchNoResultsVisible
        SettingsSearchNoResultsCleared = $settingsSearchNoResultsCleared
        SettingsSearchNavigationFocus = $settingsSearchNavigationFocus
        SettingsFeedbackVisibleBeforeNavigation = $settingsFeedbackVisible
        SettingsFeedbackClearedOnNavigation = $settingsFeedbackClearedOnNavigation
        FeedbackDidNotCompressContent = $feedbackDidNotCompressContent
        WorkbenchAccessibleNames = $workbenchAccessibleNames
        ReportHistoryE2E = $reportHistoryE2E
        SettingsSaveVisible = $settingsSaveVisible
        SettingsResetVisible = $settingsResetVisible
        SettingsApplyHintVisible = $settingsApplyHintVisible
        SettingsApplyHintText = $applyHintText
        SettingsApplyHintBounds = $applyHintBounds
        DesktopNotificationStatusVisible = $desktopNotificationStatusVisible
        DesktopNotificationStatusText = $desktopNotificationStatusText
        AboutClipboardText = $aboutClipboardText
        AboutCopyVerified = $aboutCopyVerified
        AboutCopyClipboardSkipped = $aboutCopyClipboardSkipped
        AboutMaintenanceSection = $aboutMaintenanceSection.Current.Name
        SettingsClosedBySearchEscape = $settingsClosedBySearchEscape
        FocusRestoredAfterSearchEscape = $focusRestoredAfterSearchEscape
        StuckEscapePopupBeforeSearchEscape = $stuckEscBeforeSearchEscape
        StuckEscapePopupAfterSearchEscape = $stuckEscAfterSearchEscape
        CtrlCommaTested = $ctrlCommaTested
        CtrlCommaOpenedSettings = $ctrlCommaOpenedSettings
        AltLeftTested = $altLeftTested
        AltLeftClosedSettings = $altLeftClosedSettings
        SettingsClosedByEscape = $settingsClosedByEscape
        FocusRestoredAfterEscape = $focusRestoredAfterEscape
        SettingsClosedByComboEscape = $settingsClosedByComboEscape
        FocusRestoredAfterComboEscape = $focusRestoredAfterComboEscape
        SettingsClosedByTextBoxEscape = $settingsClosedByTextBoxEscape
        FocusRestoredAfterTextBoxEscape = $focusRestoredAfterTextBoxEscape
        SettingsClosedAfterAboutEscape = $settingsClosedAfterAboutEscape
        FocusRestoredAfterAboutEscape = $focusRestoredAfterAboutEscape
        StuckEscapePopupAfterAllEscape = $stuckEscAfterAllEscape
        CategorySwitchResults = @($categorySwitchResults)
        CategorySwitchCount = @($categorySwitchResults).Count
        Screenshots = $settingsScreenshots
        Dpi = $dpi
        RequestedDipWidth = $Width
        RequestedDipHeight = $Height
        TargetWidth = $targetWidth
        TargetHeight = $targetHeight
        ActualOuterWidthDip = [Math]::Round($actualOuterWidthDip, 1)
        ActualOuterHeightDip = [Math]::Round($actualOuterHeightDip, 1)
        ActualClientWidthDip = [Math]::Round($actualClientWidthDip, 1)
        ActualClientHeightDip = [Math]::Round($actualClientHeightDip, 1)
        RequestedSizeClamped = $sizeClamped
        RequestedSizeVerified = -not $sizeClamped
        ClampReasons = @($clampReasons)
        EffectiveTestedDipWidth = [Math]::Round($actualClientWidthDip, 1)
        EffectiveTestedDipHeight = [Math]::Round($actualClientHeightDip, 1)
        ResponsiveMode = if ($actualClientWidthDip -lt 1080) { "compact" } else { "comfortable" }
        Trigger = "Title bar settings button after writing persisted settings"
        Status = if ($sizeClamped) { "Skipped-ClampedRequestedSize" } else { "Passed" }
        Passed = -not $sizeClamped
        CapturedAt = (Get-Date).ToString("o")
    } | ConvertTo-Json -Depth 6 | Set-Content -Path $resultPath -Encoding UTF8

    if ($sizeClamped) {
        $clampDetail = "Requested $($Width)x$($Height) DIP produced a $([Math]::Round($actualClientWidthDip, 1))x$([Math]::Round($actualClientHeightDip, 1)) DIP client area ($($clampReasons -join '; '))."
        if (!$AllowClampedSize) {
            throw "Settings smoke invalid for the requested size: $clampDetail Re-run with -AllowClampedSize only for clamped-size evidence."
        }

        Write-Warning "SKIPPED requested-size verification: $clampDetail Checks passed at the clamped size only."
        Write-Host "Settings smoke clamped-size evidence captured at $([Math]::Round($actualClientWidthDip, 1))x$([Math]::Round($actualClientHeightDip, 1)) DIP client: $resultPath"
        return
    }

    Write-Host "Settings smoke passed at $([Math]::Round($actualClientWidthDip, 1))x$([Math]::Round($actualClientHeightDip, 1)) DIP client: $resultPath"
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

    if (!$SkipStartupIntegrationMutation) {
        Remove-StartupTask
        Restore-StartupTask $taskBackup

        if ($runEntryExisted) {
            New-Item -Path $runKeyPath -Force | Out-Null
            Set-ItemProperty -Path $runKeyPath -Name $runEntryName -Value $runEntryBackup
        }
        else {
            Remove-ItemProperty -Path $runKeyPath -Name $runEntryName -ErrorAction SilentlyContinue
        }
    }

    if ($null -eq $previousSettingsOverride) {
        Remove-Item -Path "Env:$settingsEnvironmentVariable" -ErrorAction SilentlyContinue
    }
    else {
        $env:EDETECTION_DESKTOP_SETTINGS_DIR = $previousSettingsOverride
    }
}

# schtasks.exe may return 1 when an optional startup task was absent during cleanup.
# Any actual test or restoration exception exits before reaching this line.
$global:LASTEXITCODE = 0
