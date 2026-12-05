using EDetection.Desktop.Services;

// First automated coverage of the desktop service layer.  Until these services
// were lifted out of the WinUI shell into EDetection.Desktop.Core, this test
// project could not reference them at all, so every defect in that layer was
// unreachable by any gate.
internal static partial class RegressionSuite
{
    // The only pre-existing redaction check greps DiagnosticsRedactor.cs for
    // identifier names and never runs Redact, so deleting the UNC replacement
    // line kept it green while exported logs leaked share names.  This asserts
    // the transform instead: secrets in, no secrets out.
    private static Task DiagnosticsRedactionRemovesSecretsAsync()
    {
        const string secret = "S3cr3tP4ss";
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var input =
            $"webhook=https://svc:{secret}@ntfy.internal/topic "
            + "share=\\\\fileserver\\telemetry\\2026 "
            + $"output={home}\\reports\\a.xlsx";

        var redacted = DiagnosticsRedactor.Redact(input);

        TestSupport.True(
            !redacted.Contains(secret, StringComparison.Ordinal),
            $"URL credentials must be redacted. Got: {redacted}");
        TestSupport.True(
            redacted.Contains("<redacted>", StringComparison.Ordinal),
            $"Redacted credentials must leave a placeholder. Got: {redacted}");
        TestSupport.True(
            !redacted.Contains("fileserver", StringComparison.OrdinalIgnoreCase),
            $"UNC share names must be redacted. Got: {redacted}");
        TestSupport.True(
            redacted.Contains("{networkPath}", StringComparison.Ordinal),
            $"Redacted UNC paths must leave a placeholder. Got: {redacted}");
        TestSupport.True(
            !redacted.Contains(home, StringComparison.OrdinalIgnoreCase),
            $"The operator's profile path must be redacted. Got: {redacted}");

        return Task.CompletedTask;
    }

    private sealed class FakeCredentialStore : IAppCredentialStore
    {
        public string GetNtfyToken() => "ntfy-token";

        public string GetLlmApiKey() => "llm-key";

        public string GetBarkDeviceKey() => "";
    }
}
