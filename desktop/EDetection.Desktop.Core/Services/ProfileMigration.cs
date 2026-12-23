using EDetection.Domain;
using EDetection.NativeCore.Services;
using System.Text.Json;

namespace EDetection.Desktop.Services;

public static class ProfileMigration
{
    public sealed record Change(string Source, string Target, DeviceProfile Profile, string Reason);
    public sealed record Plan(string Input, string Destination, Change[] Changes, string Snapshot);

    public static Plan Preview(string input, string destination)
    {
        var source = DeviceProfileStore.PathFor(ReportArchive.DirectoryPath(input));
        var target = DeviceProfileStore.PathFor(ReportArchive.DirectoryPath(destination));
        if (source == target) throw new ArgumentException("来源和归档目录相同，无需迁移档案。");
        var original = DeviceProfiles.Load(source);
        var existing = DeviceProfiles.Load(target);
        var discovered = DeviceProfileStore.Discover(destination);
        var comparison = StringComparer.OrdinalIgnoreCase;
        var matches = discovered.ToLookup(Leaf, comparison);
        var inputs = original.Keys.ToLookup(Leaf, comparison);
        var changes = new List<Change>();
        foreach (var (key, profile) in original)
        {
            var mapped = key;
            var reason = "";
            if (key != DeviceProfiles.Defaults && !discovered.Contains(key, comparison))
            {
                var options = matches[Leaf(key)].ToArray();
                if (options.Length == 1 && inputs[Leaf(key)].Count() == 1) mapped = options[0];
                else if (options.Length > 0) reason = "设备同名，需人工核对";
                else if (discovered.Length > 0 || Directory.EnumerateFileSystemEntries(destination).Any())
                    reason = "无匹配日报";
            }
            if (existing.TryGetValue(mapped, out var saved))
                reason = profile == saved ? "已有相同档案" : "已有不同档案";
            changes.Add(new(key, mapped, profile, reason));
        }
        return new(input, destination, changes.ToArray(), JsonSerializer.Serialize(existing));
    }

    private static string Leaf(string key) => key[(key.LastIndexOf('/') + 1)..];

    public static int Apply(Plan plan)
    {
        var current = Preview(plan.Input, plan.Destination);
        if (plan.Snapshot != current.Snapshot || !plan.Changes.SequenceEqual(current.Changes))
            throw new IOException("目录或档案已变化，请重新预览。");
        var path = DeviceProfileStore.PathFor(plan.Destination);
        var entries = DeviceProfiles.Load(path);
        if (JsonSerializer.Serialize(entries) != current.Snapshot) throw new IOException("目标档案已变化。");
        var count = 0;
        foreach (var change in current.Changes.Where(x => x.Reason.Length == 0))
        {
            entries.Add(change.Target, change.Profile);
            count++;
        }
        if (count > 0) DeviceProfileStore.Persist(path, entries);
        return count;
    }
}
