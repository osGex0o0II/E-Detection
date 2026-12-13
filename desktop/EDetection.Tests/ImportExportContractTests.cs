using System.Text.RegularExpressions;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class ImportExportContractTests
{
    [Fact]
    public void ImportValidatesThenAppliesAndPersistsWithoutChangingConfigPath()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var import = MethodBody(commands, "TryImportDetectionConfig");

        Assert.Contains("_detectionConfig.TryLoadValidated(path, out var config, out var error)", import);
        Assert.Contains("ApplyDetectionConfig(config);", import);
        Assert.Contains("DetectionConfigService.DefaultUserConfigPath", import);
        Assert.Contains("FlushDetectionConfig()", import);
        Assert.Contains("RefreshDetectionConfigDirty();", import);
        Assert.DoesNotMatch(@"(?<![A-Za-z0-9_])ConfigPath\s*=", import);
        Assert.DoesNotContain("_activeDetectionConfigPath = path", import);
        Assert.DoesNotContain("AcceptDetectionConfigAsSaved", import);
        Assert.DoesNotContain("SaveSettings", import);
        Assert.DoesNotContain("HasPendingImportedDetectionConfig", import);
    }

    [Fact]
    public void ExportWritesACopyOfEditedValuesWithoutChangingTheActivePath()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var export = MethodBody(commands, "TryExportDetectionConfig");

        Assert.Contains("_detectionConfig.Save(path, CaptureDetectionConfig());", export);
        Assert.Contains("if (!FlushDetectionConfig())", export);
        Assert.DoesNotContain("_activeDetectionConfigPath =", export);
        Assert.DoesNotContain("ConfigPath =", export);
        Assert.DoesNotContain("AcceptDetectionConfigAsSaved", export);
        Assert.DoesNotContain("SaveSettings", export);
        Assert.DoesNotContain("ex.Message", export);
    }

    [Fact]
    public void PickerCancellationIsSilentAndJsonFilesAreTheOnlyChoice()
    {
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");

        Assert.True(Regex.Matches(actions, "catch \\(OperationCanceledException\\)").Count >= 2);
        Assert.Contains("PickFileAsync(\".json\")", actions);
        Assert.Contains("DefaultFileExtension = \".json\"", actions);
        Assert.Contains("picker.FileTypeChoices.Add(\"检测设置文件\", [\".json\"]);", actions);
        Assert.Contains("if (file is null)", actions);
        Assert.Contains("return;", actions);
    }

    [Fact]
    public void ImportErrorsNeverIncludeAPathOrFileName()
    {
        var service = ReadSource("desktop/EDetection.Desktop.Core/Services/DetectionConfigService.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var import = MethodBody(commands, "TryImportDetectionConfig");

        Assert.Contains("检测设置文件不存在。", service);
        Assert.Contains("检测设置文件格式无效。", service);
        Assert.Contains("检测设置文件无法读取。", service);
        Assert.DoesNotContain("Path.GetFileName(resolvedPath)", service);
        Assert.DoesNotContain("ex.Message", import);
        Assert.DoesNotContain("Path.GetFileName", import);
    }

    [Fact]
    public void SettingsVersionAndLegacyDetectionKeysStayCompatible()
    {
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);

        var service = new DetectionConfigService();
        var directory = Path.Combine(Path.GetTempPath(), "e-detection-import-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "legacy.json");
            File.WriteAllText(path, "{\"SettingsVersion\":10,\"current\":true,\"V_MIN_THRESHOLD\":355}");

            Assert.True(service.TryLoadValidated(path, out var settings, out var error), error);
            Assert.Equal(355, settings.VoltageMinThreshold);
            Assert.True(settings.CurrentOverloadEnabled);
            Assert.True(settings.CurrentUnbalanceEnabled);
            Assert.Equal(1, settings.FreezeConstantScope);

            var appSettings = new EDetection.Desktop.Models.AppSettings
            {
                ConfigPath = "config.json",
            };
            Assert.Equal("config.json", appSettings.ConfigPath);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FreezeConstantScopeRoundTripsThroughTheImportExportFormat()
    {
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);

        var service = new DetectionConfigService();
        var directory = Path.Combine(
            Path.GetTempPath(),
            "e-detection-freeze-scope-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "detection-config.json");
            service.Save(path, new DetectionConfigSettings { FreezeConstantScope = 3 });

            Assert.True(service.TryLoadValidated(path, out var imported, out var error), error);
            Assert.Equal(3, imported.FreezeConstantScope);
            Assert.Equal(
                3,
                System.Text.Json.JsonDocument.Parse(File.ReadAllText(path))
                    .RootElement.GetProperty("FREEZE_CONSTANT_SCOPE")
                    .GetInt32());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string MethodBody(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            $@"(?:private|public|internal)\s+(?:async\s+)?(?:bool|void|Task)[^(]*\b{Regex.Escape(methodName)}\b[\s\S]*?\n    }}\n",
            RegexOptions.Singleline);
        Assert.True(match.Success, $"{methodName} was not found.");
        return match.Value;
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
