using EDetection.Domain;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public static class DeviceProfileStore
{
    public static string DisplayName(string key)
    {
        if (key == DeviceProfiles.Defaults) return "高压默认阈值";
        var split = key.IndexOf('|');
        var path = split < 0 ? key : key[..split];
        var leaf = path[(path.LastIndexOf('/') + 1)..];
        if (leaf.Length > "运行日报".Length && leaf.EndsWith("运行日报", StringComparison.Ordinal))
        {
            var name = leaf[..^"运行日报".Length].TrimEnd('_', ' ', '-');
            if (name.Length > 0) path = path[..^leaf.Length] + name;
        }
        return split < 0 ? path : $"{path}  ›  {key[(split + 1)..]}";
    }

    public static string[] Labels(string[] keys)
    {
        var labels = keys.Select(DisplayName).ToArray();
        var collisions = labels.GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return labels.Select((label, i) => collisions.Contains(label) ? keys[i].Replace("运行日报", "（日报）").Replace("|", "  ›  ") : label).ToArray();
    }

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
            if (!FeederReportReader.IsFeeder(path))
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
            if (profile.Limits is { IsValid: false } || profile.RatedVoltageKv is <= 0)
                throw new ArgumentException("请核对高压阈值。下限应小于上限，各项须大于零，不平衡率不能超过 200%。");
            if (profile == new DeviceProfile()) devices.Remove(key);
            else devices[key] = profile;
        }
        Persist(path, devices);
    }

    internal static void Persist(string path, Dictionary<string, DeviceProfile> devices)
    {
        if (DeviceProfiles.Conflict(devices) is { } conflict)
            throw new ArgumentException($"回路 {conflict} 与默认范围冲突，请核对电压上下限。");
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
