using EDetection.Domain;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public static class DeviceProfileStore
{
    public static string PathFor(string input)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input)).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root)));
        return Path.Combine(SettingsService.SettingsDirectory, "profiles", id, "devices.json");
    }

    public static string[] Discover(string input)
    {
        var root = Path.GetFullPath(input);
        var devices = new List<string>();
        var feeders = new List<string>();
        foreach (var path in DeviceProfiles.EnumerateCsvFiles(root, CancellationToken.None))
        {
            var key = DeviceProfiles.Key(Path.GetRelativePath(root, path));
            if (!Path.GetFileName(path).Contains("高压", StringComparison.Ordinal))
            {
                devices.Add(key);
                continue;
            }
            try
            {
                feeders.AddRange(FeederReportReader.Discover(path).Select(id => DeviceProfiles.FeederKey(key, id)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                StartupDiagnostics.WriteException("Feeder header unavailable", ex);
            }
        }
        return devices.Concat(feeders).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static void Save(string input, string key, DeviceProfile profile)
    {
        var path = PathFor(input);
        var devices = DeviceProfiles.Load(path);
        if (profile == new DeviceProfile())
        {
            devices.Remove(key);
        }
        else
        {
            devices[key] = profile;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(devices));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
