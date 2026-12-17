# Desktop scripts

`desktop/scripts/` contains the scripts that ship inside the portable ZIP and the
installer payload. Repository-only build, release, and analysis scripts live in
[`eng/`](../../eng/); they are intentionally excluded from published packages.

## Shipped with the desktop package

These 18 files are copied into the portable package by `eng/Publish-Desktop.ps1`
and must stay directly under `desktop/scripts/`:

| Script | Purpose |
| --- | --- |
| `DesktopPathSafety.ps1` | Shared path-containment helpers used by install, uninstall, and installer checks. |
| `DesktopUiAutomation.ps1` | Shared UI Automation helpers used by the interactive smoke tests. |
| `Install-Desktop.ps1` | Portable per-user install. |
| `Uninstall-Desktop.ps1` | Portable uninstall and cleanup. |
| `Test-DesktopPackageHealth.ps1` | Package integrity checks used during publish, install, and release verification. |
| `Test-DesktopVisualSmoke.ps1` | Interactive visual smoke. |
| `EDetection.UiTests tray` | Tray-menu smoke. |
| `Test-DesktopSingleInstanceSmoke.ps1` | Single-instance and startup-visibility smoke. |
| `Test-DesktopSessionEndingSmoke.ps1` | Session-ending smoke. |
| `Test-DesktopRunStateSmoke.ps1` | Run-state smoke. |
| `Test-DesktopRunCompletionSmoke.ps1` | Run-completion smoke. |
| EDetection.UiTests report | Workbench, high-risk list, Excel and recent report history. |
| EDetection.UiTests settings-200 | Interactive settings layout at 200% text scaling. |
| `Test-DesktopSettingsSmoke.ps1` | Settings-page smoke. |
| `Test-DesktopStartupIntegrationSmoke.ps1` | Startup-integration smoke. |
| `Test-DesktopInstallSmoke.ps1` | Portable install/uninstall smoke. |
| `Test-DesktopDiagnosticsRedactionSmoke.ps1` | Diagnostics redaction smoke. |
| `Test-DesktopSignatureStatus.ps1` | Authenticode status inspection. |
| `Test-DesktopScriptSafetySmoke.ps1` | Destructive-path and startup-ownership regression smoke. |

`Test-DesktopScriptSafetySmoke.ps1` also probes `eng/Build-DesktopInstaller.ps1`
when the repository checkout is present; published packages fall back to the
shared path-safety checks.

## Repository-only

These 12 repository-only scripts live in [`eng/`](../../eng/) because they build,
release, or audit the repository and are not part of the installed application:

| Script | Purpose |
| --- | --- |
| `Build-DesktopInstaller.ps1` | Builds the Inno Setup installer. |
| `Publish-Desktop.ps1` | Publishes the native desktop package and ZIP. |
| `Sign-DesktopArtifacts.ps1` | Authenticode signing helper. |
| `Test-DesktopArchitecture.ps1` | Architecture, dependency, and source-size gate. |
| `Test-DesktopInstallerSmoke.ps1` | Installer install/upgrade/uninstall smoke. |
| `EDetection.Tests/InstallerContractTests.cs` | Inno Setup script static checks. |
| `Test-DesktopCloseStateSmoke.ps1` | Close/tray confirmation, cancel and hide/show state probe. |
| `EDetection.SmokeTests.dll --verify` | Native smoke and regression suite in a single .NET process. |
| `Test-DesktopPackageHealthFixture.ps1` | Negative fixtures for package-health checks. |
| `Test-DesktopPendingEditsSmoke.ps1` | Close/tray persistence probe for TextBox/PasswordBox edits. |
| `Test-DesktopReleasePosture.ps1` | Release workflow and documentation posture gate. |
| `EDetection.SmokeTests --settings` | Settings migration and optional-network regressions. |

Run repository-only scripts from the repository root, for example:

```powershell
pwsh -File .\eng\Test-DesktopArchitecture.ps1 -NoBuild
pwsh -File .\eng\Publish-Desktop.ps1 -RuntimeIdentifier win-x64
```
