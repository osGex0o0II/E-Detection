using EDetection.Domain;
using System.Text.Json;
using System.Text.RegularExpressions;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public static class DeviceProfiles
{
    public const string Defaults = ":feeder-defaults";

    public static FeederLimits? Resolve(IReadOnlyDictionary<string, DeviceProfile> profiles, string key)
    {
        var local = profiles.GetValueOrDefault(key)?.Limits;
        if (profiles.GetValueOrDefault(Defaults)?.Limits is not { } defaults) return local;
        return new(local?.MinimumKv ?? defaults.MinimumKv, local?.MaximumKv ?? defaults.MaximumKv,
            local?.MaximumA ?? defaults.MaximumA, local?.VoltageDeviationPercent ?? defaults.VoltageDeviationPercent,
            local?.CurrentDeviationPercent ?? defaults.CurrentDeviationPercent, local?.InputInVolts == true);
    }

    public static string? Conflict(IReadOnlyDictionary<string, DeviceProfile> profiles) =>
        profiles.Keys.FirstOrDefault(k => k.Contains('|') && Resolve(profiles, k) is { IsValid: false });

    public static string FeederKey(string fileKey, string circuit) => $"{fileKey}|{circuit}";

    public static string Key(string relativePath)
    {
        var stem = Path.ChangeExtension(relativePath, null).Replace('\\', '/');
        var leaf = stem[(stem.LastIndexOf('/') + 1)..];
        var suffix = Regex.Match(leaf, @"(?<!\d)(?:\d{4}(?:[-_.]\d{1,2}){2}|\d{8}|\d{4}年\d{1,2}月\d{1,2}日)$",
            RegexOptions.CultureInvariant);
        if (!suffix.Success || !ReportDateText.TryParse(suffix.Value, out _))
        {
            return stem;
        }
        var name = leaf[..suffix.Index].TrimEnd('_', '-', ' ', '.');
        return name.Length == 0 ? stem : stem[..^leaf.Length] + name;
    }

    public static Dictionary<string, DeviceProfile> Load(string? path)
    {
        var result = new Dictionary<string, DeviceProfile>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return result;
        }
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("设备档案格式错误。");
        }
        foreach (var item in document.RootElement.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(item.Name) || item.Value.ValueKind != JsonValueKind.Object ||
                item.Value.Deserialize<DeviceProfile>() is not { } profile ||
                profile.RatedVoltageKv is <= 0 || profile.Limits is { IsValid: false } || !result.TryAdd(item.Name, profile))
            {
                throw new JsonException("设备档案键为空、重复或高压参数无效。");
            }
        }
        if (Conflict(result) is { } key) throw new JsonException($"回路 {key} 与默认电压范围冲突。");
        return result;
    }

    public static List<string> EnumerateCsvFiles(
        string inputRoot,
        CancellationToken cancellationToken)
    {
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(
                     inputRoot,
                     "*.csv",
                     new EnumerationOptions
                     {
                         RecurseSubdirectories = true,
                         IgnoreInaccessible = true,
                         MatchCasing = MatchCasing.CaseInsensitive,
                         AttributesToSkip = FileAttributes.ReparsePoint,
                     }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            files.Add(path);
        }

        cancellationToken.ThrowIfCancellationRequested();
        files.Sort(StringComparer.OrdinalIgnoreCase);
        cancellationToken.ThrowIfCancellationRequested();
        return files;
    }
}
