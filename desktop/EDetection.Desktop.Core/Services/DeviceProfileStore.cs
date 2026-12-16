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

    public static void Save(string input, string key, DeviceProfile profile) =>
        Write(PathFor(input), [key], _ => profile);

    public static void ApplyBatch(string input, IReadOnlyList<string> keys, ProfileChange change) =>
        Write(PathFor(input), keys, profile => change.Apply(profile), change.IsFeeder);

    internal static void Write(string path, IReadOnlyList<string> keys, Func<DeviceProfile, DeviceProfile> update,
        bool? feeders = null)
    {
        if (keys.Count == 0 || keys.Any(k => string.IsNullOrWhiteSpace(k) ||
            (feeders.HasValue && k.Contains('|') != feeders.Value)))
        {
            throw new ArgumentException("请选择同一类型的设备。");
        }
        var devices = DeviceProfiles.Load(path);
        foreach (var key in keys.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var profile = update(devices.GetValueOrDefault(key) ?? new DeviceProfile());
            if (profile == new DeviceProfile()) devices.Remove(key);
            else devices[key] = profile;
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
