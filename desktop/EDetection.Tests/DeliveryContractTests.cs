namespace EDetection.Tests;

public sealed class DeliveryContractTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
    private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

    [Fact]
    public void RedactionCoversExportAndClipboard()
    {
        var redactor = Read("desktop/EDetection.Desktop.Core/Services/DiagnosticsRedactor.cs");
        foreach (var token in new[] { "UrlCredentialPattern", "%USERPROFILE%", "%LOCALAPPDATA%", "%APPDATA%", "%TEMP%", "{app}", "{localPath}" })
            Assert.Contains(token, redactor);
        var clipboard = Read("desktop/EDetection.Desktop/ViewModels/DiagnosticsViewModel.cs");
        Assert.Contains("DiagnosticsRedactor.Redact", clipboard);
        Assert.Contains("诊断信息: 已脱敏本机路径和凭据", clipboard);
        var log = Read("desktop/EDetection.Desktop.Core/Services/RuntimeLogService.cs");
        Assert.Contains("DiagnosticsRedactor.Redact(item.Message)", log);
        Assert.Contains(@"说明\t诊断信息\t已脱敏本机路径和凭据", log);
    }

    [Fact]
    public void RequiredBuildIncludesMetadataOnlyChanges()
    {
        var triggers = Read(".github/workflows/desktop.yml").Split("concurrency:")[0];
        Assert.Contains("pull_request:", triggers);
        Assert.Contains("push:", triggers);
        Assert.DoesNotContain("paths:", triggers);
        Assert.DoesNotContain("paths-ignore:", triggers);
    }

    [Fact]
    public void DeliveryUsesOnlyVerifiedInstaller()
    {
        var workflow = Read(".github/workflows/desktop.yml");
        foreach (var guard in new[] { "--verify", "安装包未签名", "SHA-256 文件校验", "校验值只验证文件完整性，不能验证发布者身份",
            "dotnet format", "--verify-no-changes", "--settings", "EDetection.Build.dll publish", "EDetection.Build.dll setup",
            "EDetection.Build.dll health", "$setupSha -ne $env:INSTALLER_SHA", "gh release create $tag $setupPath.FullName --repo",
            "docs/CHANGELOG.md", "changelogSectionPattern", "$highlights", "[完整更新日志]",
            "Get-AuthenticodeSignature", "INSTALLER_SHA", "EDetection.Build.dll installer-test", "EDetection.Build.dll fixture",
            "manifest $env:GITHUB_REF_NAME $env:INSTALLER_SHA", "Get-FileHash .\\E-Detection-Setup.exe -Algorithm SHA256" })
            Assert.Contains(guard, workflow);
        Assert.DoesNotContain(".ps1", workflow.Replace(":(icase)*.ps1", ""), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Portable", workflow, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("E-Detection-Setup.exe", Read(".github/workflows/upgrade.yml"));
    }
}
