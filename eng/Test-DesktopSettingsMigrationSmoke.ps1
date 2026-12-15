[CmdletBinding()]
param(
    [ValidateSet('All', 'Migration', 'Poetry')]
    [string]$CaseName = 'All'
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$artifactRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'artifacts\desktop\settings-migration-smoke'))
$expectedRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'artifacts\desktop'))
$expectedPrefix = $expectedRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
if (-not $artifactRoot.StartsWith($expectedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Refusing to use a settings smoke directory outside '$expectedRoot': $artifactRoot"
}

if (Test-Path -LiteralPath $artifactRoot) {
    Remove-Item -LiteralPath $artifactRoot -Recurse -Force
}

$harnessRoot = Join-Path $artifactRoot 'harness'
$settingsRoot = Join-Path $artifactRoot 'settings'
New-Item -ItemType Directory -Path $harnessRoot, $settingsRoot -Force | Out-Null

function ConvertTo-XmlAttribute([string]$Value) {
    return [System.Security.SecurityElement]::Escape($Value)
}

$nativeProject = ConvertTo-XmlAttribute (Join-Path $repoRoot 'desktop\EDetection.NativeCore\EDetection.NativeCore.csproj')
$linkedSources = @(
    'desktop\EDetection.Desktop.Core\GlobalUsings.cs',
    'desktop\EDetection.Desktop.Core\Models\AppSettings.cs',
    'desktop\EDetection.Desktop.Core\Models\PushChannelSettings.cs',
    'desktop\EDetection.Desktop.Core\Models\RecentReport.cs',
    'desktop\EDetection.Desktop.Core\Models\PoetryStatusSnapshot.cs',
    'desktop\EDetection.Desktop.Core\Models\SettingsServiceVersion.cs',
    'desktop\EDetection.Desktop.Core\Services\SettingsService.cs',
    'desktop\EDetection.Desktop.Core\Services\SettingsLegacyMigration.cs',
    'desktop\EDetection.Desktop.Core\Services\PushChannelSettingsMigration.cs',
    'desktop\EDetection.Desktop.Core\Services\BackdropSupportPolicy.cs',
    'desktop\EDetection.Desktop.Core\Services\PoetryGenreCatalog.cs',
    'desktop\EDetection.Desktop.Core\Services\PoetryStatusService.cs',
    'desktop\EDetection.Desktop.Core\Services\RunDurationFormatter.cs',
    'desktop\EDetection.Desktop.Core\Services\EndpointSecurity.cs'
)
$compileItems = ($linkedSources | ForEach-Object {
    $sourcePath = ConvertTo-XmlAttribute (Join-Path $repoRoot $_)
    "    <Compile Include=`"$sourcePath`" Link=`"$([System.IO.Path]::GetFileName($_))`" />"
}) -join [Environment]::NewLine

$projectText = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$nativeProject" />
$compileItems
  </ItemGroup>
</Project>
"@
Set-Content -LiteralPath (Join-Path $harnessRoot 'SettingsSmoke.csproj') -Value $projectText -Encoding utf8NoBOM

$programText = @'
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

var caseName = args[0];
var settingsRoot = args[1];
if (caseName is "All" or "Migration")
{
    RunMigration(settingsRoot);
    Console.WriteLine("PASS settings-migration-keeps-poetry-disabled");
}

if (caseName is "All" or "Poetry")
{
    await RunPoetryAsync();
    Console.WriteLine("PASS poetry-handler-and-endpoint-policy");
}

static void RunMigration(string settingsRoot)
{
    Environment.SetEnvironmentVariable("EDETECTION_DESKTOP_SETTINGS_DIR", settingsRoot);
    Directory.CreateDirectory(settingsRoot);
    var settingsPath = Path.Combine(settingsRoot, "settings.json");
    // v7 settings from before the network proxy feature was removed.  The proxy
    // members no longer exist on AppSettings; loading must ignore them instead
    // of throwing, and the next save must drop them.
    File.WriteAllText(
        settingsPath,
        """
        {
          "SettingsVersion": 7,
          "EnablePoetryStatus": false,
          "PoetryServiceUrl": "",
          "SelectedPoetryLanguageIndex": 0,
          "EnableNetworkProxy": true,
          "ProxyAddress": "http://127.0.0.1:7890",
          "ProxyRequiresAuthentication": false,
          "ProxyUserName": "",
          "UseProxyForNotifications": true,
          "UseProxyForUpdates": true,
          "EnableUpdateChecks": false,
          "UpdateFeedUrl": "https://github.com/osGex0o0II/E-Detection-OSS/releases/latest",
          "EnableLlmAssistant": true,
          "LlmEndpoint": "https://api.example.test/v1/chat/completions",
          "LlmModel": "example-model"
        }
        """);

    var loaded = new SettingsService().Load();
    Assert(!loaded.EnablePoetryStatus, "Migrating v7 settings must not opt the user into poetry networking.");
    Assert(!loaded.AutomaticUpdateChecksEnabled, "Legacy EnableUpdateChecks=false must keep automatic checks off.");
    Assert(loaded.SettingsVersion == SettingsService.CurrentSettingsVersion, "Migration must keep SettingsVersion at 10.");
    using var persisted = JsonDocument.Parse(File.ReadAllText(settingsPath));
    Assert(
        !persisted.RootElement.GetProperty("EnablePoetryStatus").GetBoolean(),
        "The migrated settings file must persist poetry as disabled.");
    foreach (var removed in new[]
             {
                 "EnableUpdateChecks",
                 "SelectedUpdateChannelIndex",
                 "UpdateFeedUrl",
                 "EnableNetworkProxy",
                 "ProxyAddress",
                 "ProxyRequiresAuthentication",
                 "ProxyUserName",
                 "UseProxyForNotifications",
                 "UseProxyForUpdates",
                 "EnableLlmAssistant",
                 "LlmEndpoint",
                 "LlmModel",
             })
    {
        Assert(
            !persisted.RootElement.TryGetProperty(removed, out _),
            $"The migrated settings file must drop the removed setting '{removed}'.");
    }

    RunRemovedAssistantSettingsSmoke(settingsPath);
    RunPushChannelMigration(settingsPath);
    Console.WriteLine("PASS push-channels-migration");
}

static void RunRemovedAssistantSettingsSmoke(string settingsPath)
{
    File.WriteAllText(
        settingsPath,
        """
        {
          "SettingsVersion": 10,
          "InputDirectory": "keep-this-directory",
          "EnableLlmAssistant": true,
          "LlmEndpoint": "https://api.example.test/v1/chat/completions",
          "LlmModel": "example-model"
        }
        """);
    var service = new SettingsService();
    var loaded = service.Load();
    Assert(loaded.InputDirectory == "keep-this-directory", "Old assistant settings must not block loading retained values.");
    Assert(loaded.SettingsVersion == SettingsService.CurrentSettingsVersion, "Removed assistant settings must keep SettingsVersion at 10.");
    service.Save(loaded);
    using var persisted = JsonDocument.Parse(File.ReadAllText(settingsPath));
    foreach (var removed in new[] { "EnableLlmAssistant", "LlmEndpoint", "LlmModel" })
    {
        Assert(
            !persisted.RootElement.TryGetProperty(removed, out _),
            $"The next save must drop the removed setting '{removed}'.");
    }
    Console.WriteLine("PASS removed-assistant-settings-ignored");
}

static void RunPushChannelMigration(string settingsPath)
{
    // Legacy ntfy/Bark channels migrate once and keep the original ids so the
    // old vault resources remain reachable.
    File.WriteAllText(
        settingsPath,
        """
        {
          "SettingsVersion": 10,
          "EnableNtfyNotifications": true,
          "NtfyServerUrl": "https://ntfy.example.test",
          "NtfyTopic": "legacy-topic",
          "SelectedNtfyPriorityIndex": 4,
          "EnableBarkNotifications": false,
          "BarkServerUrl": "https://bark.example.test",
          "BarkGroup": "Legacy Ops"
        }
        """);
    var legacy = new SettingsService().Load();
    Assert(
        legacy.PushChannels is { Count: 2 },
        "Legacy ntfy/Bark settings must migrate into two channels.");
    Assert(
        legacy.PushChannels!.Any(channel => channel.Id == "legacy-ntfy" && channel.Topic == "legacy-topic"),
        "The legacy ntfy channel must keep its topic.");
    Assert(
        legacy.PushChannels!.Any(channel => channel.Id == "legacy-bark" && channel.Group == "Legacy Ops"),
        "The legacy Bark channel must keep its group.");
    Assert(legacy.PushPolicy == PushChannelPolicy.All, "Missing PushPolicy must migrate to all.");
    Assert(legacy.SettingsVersion == SettingsService.CurrentSettingsVersion, "Migration must keep SettingsVersion at 10.");

    using (var persisted = JsonDocument.Parse(File.ReadAllText(settingsPath)))
    {
        Assert(
            persisted.RootElement.GetProperty("PushChannels").GetArrayLength() == 2,
            "The migrated channels must be persisted.");
        Assert(
            persisted.RootElement.GetProperty("PushPolicy").GetString() == "all",
            "The migrated policy must be persisted.");
    }

    // An explicit empty list is respected even when legacy fields are enabled.
    File.WriteAllText(
        settingsPath,
        """
        {
          "SettingsVersion": 10,
          "EnableNtfyNotifications": true,
          "NtfyTopic": "must-not-return",
          "PushPolicy": "stopOnSuccess",
          "PushChannels": []
        }
        """);
    var explicitEmpty = new SettingsService().Load();
    Assert(
        explicitEmpty.PushChannels is { Count: 0 },
        "An explicit empty PushChannels list must not be re-migrated.");
    Assert(
        explicitEmpty.PushPolicy == PushChannelPolicy.StopOnSuccess,
        "A valid PushPolicy must be preserved.");

    // Unknown providers are preserved and disabled; invalid entries and bad
    // policies do not reset the whole settings file.
    File.WriteAllText(
        settingsPath,
        """
        {
          "SettingsVersion": 10,
          "PushPolicy": "not-a-policy",
          "PushChannels": [
            {
              "Id": "webhook-1",
              "Provider": "webhook",
              "Name": "Webhook",
              "Enabled": true,
              "ServerUrl": "https://example.test",
              "Topic": "",
              "PriorityIndex": 2,
              "Group": "",
              "CredentialSlot": 0
            },
            {
              "Id": "",
              "Provider": "ntfy",
              "Name": "Bad",
              "Enabled": true,
              "ServerUrl": "https://ntfy.sh",
              "Topic": "bad",
              "PriorityIndex": 2,
              "Group": "",
              "CredentialSlot": 0
            }
          ]
        }
        """);
    var tolerant = new SettingsService().Load();
    Assert(
        tolerant.PushChannels is { Count: 1 },
        "Empty/invalid channel entries must be skipped without resetting the list.");
    Assert(
        tolerant.PushChannels![0].Provider == "webhook" && !tolerant.PushChannels[0].Enabled,
        "Unknown providers must be preserved but disabled.");
    Assert(
        tolerant.PushPolicy == PushChannelPolicy.All,
        "An invalid PushPolicy must fall back to all.");
    Assert(
        tolerant.SettingsVersion == SettingsService.CurrentSettingsVersion,
        "Tolerant migration must keep SettingsVersion at 10.");

    // A wrong-shaped new member must not reset old settings that are still
    // valid in the same file.
    File.WriteAllText(
        settingsPath,
        """
        {
          "SettingsVersion": 10,
          "InputDirectory": "keep-this-directory",
          "PushPolicy": 42,
          "PushChannels": "not-an-array"
        }
        """);
    var badShape = new SettingsService().Load();
    Assert(
        badShape.InputDirectory == "keep-this-directory",
        "A malformed PushChannels/PushPolicy shape must not reset unrelated settings.");
    Assert(
        badShape.PushChannels is { Count: 0 },
        "A wrong-shaped PushChannels member must load as an empty list.");
    Assert(
        badShape.PushPolicy == PushChannelPolicy.All,
        "A wrong-shaped PushPolicy member must fall back to all.");

    // Malformed JSON must not crash the loader or rewrite a user's file.
    const string malformed = """{"SettingsVersion":10,"PushChannels":[""";
    File.WriteAllText(settingsPath, malformed);
    var fallback = new SettingsService().Load();
    Assert(fallback.SettingsVersion == SettingsService.CurrentSettingsVersion, "Malformed JSON must fall back to defaults.");
    Assert(fallback.PushChannels is null or { Count: 0 }, "Malformed JSON must not invent channels.");
    Assert(File.ReadAllText(settingsPath) == malformed, "Malformed JSON must be left untouched for recovery.");
}

static async Task RunPoetryAsync()
{
    var method = typeof(PoetryStatusService).GetMethod(
        "GetRandomAsync",
        BindingFlags.Public | BindingFlags.Instance,
        binder: null,
        [typeof(string), typeof(int), typeof(HttpMessageHandler), typeof(CancellationToken)],
        modifiers: null)
        ?? throw new InvalidOperationException(
            "PoetryStatusService.GetRandomAsync must accept an HttpMessageHandler.");
    var service = new PoetryStatusService();

    using var httpsHandler = new RecordingHandler();
    var live = await InvokePoetryAsync(method, service, "https://poetry.example/", httpsHandler);
    Assert(!live.IsFallback, "A valid HTTPS response must use the injected handler result.");
    Assert(httpsHandler.RequestCount == 1, "The injected handler must receive the poetry request.");

    using var localHandler = new RecordingHandler();
    var local = await InvokePoetryAsync(method, service, "http://127.0.0.1:8080/", localHandler);
    Assert(!local.IsFallback, "Local HTTP endpoints must remain available for development.");
    Assert(localHandler.RequestCount == 1, "The local request must use the injected handler.");

    using var insecureHandler = new RecordingHandler();
    var insecure = await InvokePoetryAsync(method, service, "http://example.com/", insecureHandler);
    Assert(insecure.IsFallback, "A non-local HTTP endpoint must be rejected without a request.");
    Assert(insecureHandler.RequestCount == 0, "Rejected HTTP endpoints must not reach the network handler.");
}

static async Task<PoetryStatusSnapshot> InvokePoetryAsync(
    MethodInfo method,
    PoetryStatusService service,
    string endpoint,
    HttpMessageHandler handler)
{
    var task = method.Invoke(service, [endpoint, 0, handler, CancellationToken.None])
        as Task<PoetryStatusSnapshot>;
    return await (task ?? throw new InvalidOperationException("Poetry request must return the expected task type."));
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

sealed class RecordingHandler : HttpMessageHandler
{
    public int RequestCount { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        RequestCount++;
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                {"data":{"title":"Test","content":["Line"],"author":{"name":"Author"},"dynasty":{"name":"Era"}}}
                """,
                Encoding.UTF8,
                "application/json"),
        };
        return Task.FromResult(response);
    }
}
'@
Set-Content -LiteralPath (Join-Path $harnessRoot 'Program.cs') -Value $programText -Encoding utf8NoBOM

& dotnet run --project (Join-Path $harnessRoot 'SettingsSmoke.csproj') -c Debug -- $CaseName $settingsRoot
if ($LASTEXITCODE -ne 0) {
    throw "Settings migration smoke failed with exit code $LASTEXITCODE."
}

Write-Host "Desktop settings and optional-network smoke passed: $CaseName"
