using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public static class ReportArchive
{
    public sealed record Entry(string Source, string? Destination, string Reason, long Size, DateTime Modified);
    public sealed record Plan(string Input, string Root, IReadOnlyList<Entry> Files);

    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    private static string DirectoryPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("请选择可访问的普通文件夹。");
        return full;
    }

    private static bool Inside(string directory, string root)
    {
        var relative = Path.GetRelativePath(root, directory);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    private static string Key(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        return ReportDateText.TryExtractLastDate(stem) == null ? "" : ReportDateText.StripDateTokens(stem);
    }

    public static Plan Preview(string input, string root)
    {
        input = DirectoryPath(input);
        root = DirectoryPath(root);
        var same = Paths.Equals(input, root);
        if (!same && Inside(input, root))
            throw new ArgumentException("输入目录位于归档目录内，请选择独立的来源目录，或直接整理归档根目录。");

        IEnumerable<string> Csv(string folder, bool recursive) =>
            Directory.EnumerateFiles(folder, "*.csv", new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = false,
                MatchCasing = MatchCasing.CaseInsensitive
            });

        var history = Csv(root, true).Where(f => !Paths.Equals(Path.GetDirectoryName(f), root))
            .ToLookup(Key, f => Path.GetDirectoryName(f)!, Paths);
        var files = new List<Entry>();
        foreach (var path in Csv(input, !same).Where(f => same || !Inside(f, root)).Order(Paths))
        {
            var file = new FileInfo(path);
            var key = Key(path);
            var folders = history[key].Distinct(Paths).Take(2).ToArray();
            var dest = folders.Length == 1 ? Path.Combine(folders[0], file.Name) : null;
            var reason = key.Length == 0 ? "未识别设备或日期" :
                folders.Length == 0 ? "无历史匹配" :
                folders.Length > 1 ? "匹配多个目录" :
                File.Exists(dest) || Directory.Exists(dest) ? "目标已存在" : "";
            files.Add(new(path, reason.Length == 0 ? dest : null, reason, file.Length, file.LastWriteTimeUtc));
        }

        var conflicts = files.Where(f => f.Destination != null).GroupBy(f => f.Destination!, Paths)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(Paths);
        return new(input, root, files.Select(f => f.Destination != null && conflicts.Contains(f.Destination)
            ? f with { Destination = null, Reason = "来源重名" } : f).ToArray());
    }

    public static IReadOnlyList<Entry> Move(Plan plan)
    {
        var current = Preview(plan.Input, plan.Root).Files.ToHashSet();
        var results = new List<Entry>();
        foreach (var file in plan.Files)
        {
            if (file.Destination == null) { results.Add(file); continue; }
            try
            {
                if (!current.Contains(file))
                {
                    results.Add(file with { Reason = "文件或归档目录已变化" });
                    continue;
                }
                DirectoryPath(Path.GetDirectoryName(file.Destination)!);
                DirectoryPath(Path.GetDirectoryName(file.Source)!);
                if (File.GetAttributes(file.Source).HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException();
                File.Move(file.Source, file.Destination, overwrite: false);
                results.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                results.Add(file with { Reason = "移动失败，请检查占用、权限或重名" });
            }
        }
        return results;
    }
}
