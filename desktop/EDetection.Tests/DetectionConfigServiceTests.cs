using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class DetectionConfigServiceTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"unknown_only\": 1}")]
    [InlineData("{\"V_MIN_THRESHOLD\": \"invalid\"}")]
    [InlineData("{\"I_MAX_THRESHOLD\": 100001}")]
    [InlineData("{\"FREEZE_COUNT_THRESHOLD\": 2.5}")]
    [InlineData("{\"FREEZE_CONSTANT_SCOPE\": 4}")]
    [InlineData("{\"FREEZE_CONSTANT_SCOPE\": 1.5}")]
    [InlineData("{\"FREEZE_CONSTANT_SCOPE\": \"two\"}")]
    [InlineData("{\"power_factor\": \"true\"}")]
    [InlineData("{\"V_MIN_THRESHOLD\": 353, \"V_MIN_THRESHOLD\": 354}")]
    [InlineData("{\"V_MIN_THRESHOLD\": 450, \"V_MAX_THRESHOLD\": 430}")]
    public void TryLoadValidated_RejectsMalformedOrUnsafeContent(string json)
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "invalid.json");
            File.WriteAllText(path, json);
            var service = new DetectionConfigService();

            Assert.False(service.TryLoadValidated(path, out _, out var error));
            Assert.NotNull(error);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TryLoadValidated_PreservesPartialLegacyConfiguration()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "legacy.json");
            File.WriteAllText(path, "{\"current\":true,\"V_MIN_THRESHOLD\":355}");
            var service = new DetectionConfigService();

            Assert.True(service.TryLoadValidated(path, out var config, out var error), error);
            Assert.Equal(355, config.VoltageMinThreshold);
            Assert.True(config.CurrentOverloadEnabled);
            Assert.True(config.CurrentUnbalanceEnabled);
            Assert.Equal(430, config.VoltageMaxThreshold);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Save_AtomicallyReplacesAndKeepsPriorVersion()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var other = Path.Combine(directory, "unrelated.json");
            File.WriteAllText(other, "{\"unchanged\":true}");
            var service = new DetectionConfigService();

            service.Save(path, new DetectionConfigSettings { VoltageMinThreshold = 355 });
            service.Save(path, new DetectionConfigSettings { VoltageMinThreshold = 356 });
            service.Save(path, new DetectionConfigSettings { VoltageMinThreshold = 357 });
            Assert.True(File.Exists(path + ".bak"));
            Assert.Equal(356, JsonDocument.Parse(File.ReadAllText(path + ".bak"))
                .RootElement.GetProperty("V_MIN_THRESHOLD").GetDouble());
            Assert.Equal(357, JsonDocument.Parse(File.ReadAllText(path))
                .RootElement.GetProperty("V_MIN_THRESHOLD").GetDouble());
            Assert.Equal("{\"unchanged\":true}", File.ReadAllText(other));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Load_RecoversCorruptMainFileFromValidBackupAndRestoresIt()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "detection-config.json");
            var service = new DetectionConfigService();
            service.Save(path, new DetectionConfigSettings { VoltageMinThreshold = 361 });
            File.Copy(path, path + ".bak", overwrite: true);
            File.WriteAllText(path, "{\"V_MIN_THRESHOLD\": 353,");

            var loaded = service.Load(path);

            Assert.Equal(361, loaded.VoltageMinThreshold);
            using var restored = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(361, restored.RootElement.GetProperty("V_MIN_THRESHOLD").GetDouble());
            Assert.True(File.Exists(path + ".bak"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TryLoadValidated_RecoversCorruptMainFileFromValidBackup()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "detection-config.json");
            var service = new DetectionConfigService();
            service.Save(path, new DetectionConfigSettings { VoltageMinThreshold = 362 });
            File.Copy(path, path + ".bak", overwrite: true);
            File.WriteAllText(path, "{not json");

            Assert.True(service.TryLoadValidated(path, out var loaded, out var error), error);
            Assert.Equal(362, loaded.VoltageMinThreshold);
            Assert.True(DetectionConfigService.ValidateConfigFile(path) is null);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Save_InvalidValueDoesNotReplaceExistingFile()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var service = new DetectionConfigService();
            service.Save(path, new DetectionConfigSettings { VoltageMinThreshold = 355 });
            var original = File.ReadAllText(path);

            Assert.Throws<ArgumentException>(() => service.Save(path,
                new DetectionConfigSettings { VoltageMinThreshold = 700, VoltageMaxThreshold = 430 }));
            Assert.Equal(original, File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void TryLoadValidated_DoesNotCreateNonexistentPath()
    {
        var directory = CreateDirectory();
        try
        {
            var missing = Path.Combine(directory, "missing.json");
            var service = new DetectionConfigService();

            Assert.False(service.TryLoadValidated(missing, out _, out _));
            Assert.False(File.Exists(missing));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FreezeConstantScope_DefaultsToOneAndRoundTripsEveryAllowedValue()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var service = new DetectionConfigService();
            File.WriteAllText(path, "{\"V_MIN_THRESHOLD\": 355}");

            Assert.Equal(1, service.Load(path).FreezeConstantScope);

            for (var scope = 0; scope <= 3; scope++)
            {
                service.Save(path, new DetectionConfigSettings { FreezeConstantScope = scope });
                Assert.Equal(scope, service.Load(path).FreezeConstantScope);
                Assert.Equal(
                    scope,
                    JsonDocument.Parse(File.ReadAllText(path))
                        .RootElement.GetProperty("FREEZE_CONSTANT_SCOPE")
                        .GetInt32());
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FreezeConstantScope_StringValueIsAcceptedAndLenientLoadClamps()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var service = new DetectionConfigService();
            File.WriteAllText(path, "{\"FREEZE_CONSTANT_SCOPE\": \"2\", \"V_MIN_THRESHOLD\": 355}");

            Assert.True(service.TryLoadValidated(path, out var loaded, out var error), error);
            Assert.Equal(2, loaded.FreezeConstantScope);

            File.WriteAllText(path, "{\"FREEZE_CONSTANT_SCOPE\": 9, \"V_MIN_THRESHOLD\": 355}");

            // Lenient Load clamps like the native parser; strict import
            // validation rejects the same value.
            Assert.Equal(3, service.Load(path).FreezeConstantScope);
            Assert.False(service.TryLoadValidated(path, out _, out _));

            File.WriteAllText(path, "{\"FREEZE_CONSTANT_SCOPE\": -1, \"V_MIN_THRESHOLD\": 355}");
            Assert.Equal(0, service.Load(path).FreezeConstantScope);

            File.WriteAllText(path, "{\"FREEZE_CONSTANT_SCOPE\": 2.5, \"V_MIN_THRESHOLD\": 355}");
            Assert.Equal(1, service.Load(path).FreezeConstantScope);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FreezeConstantScope_UnknownKeysAreIgnoredDuringValidation()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(
                path,
                "{\"FREEZE_CONSTANT_SCOPE\": 3, \"a_future_key\": {\"nested\": true}}");
            var service = new DetectionConfigService();

            Assert.True(service.TryLoadValidated(path, out var loaded, out var error), error);
            Assert.Equal(3, loaded.FreezeConstantScope);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Save_ReportsVisibleFieldNamesInsteadOfJsonKeys()
    {
        var directory = CreateDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            var service = new DetectionConfigService();

            var error = Assert.Throws<ArgumentException>(() => service.Save(path,
                new DetectionConfigSettings { FreezeCountThreshold = 2.5 }));
            Assert.Contains("连续不变化点数", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("FREEZE_COUNT_THRESHOLD", error.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "e-detection-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
