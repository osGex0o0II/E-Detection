using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public static class ReportArchive
{
    public sealed record Entry(string Source, string? Destination, string Reason, long Size, DateTime Modified, string? Digest);
    public sealed record Plan(string Input, string Root, IReadOnlyList<Entry> Files, bool Initialize);

    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    private static string DirectoryPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("请选择完整的文件夹路径。");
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
        return ReportDateText.TryExtractLastDate(stem) == null ? "" : ReportDateText.StripDateTokens(stem, normalizeSeparators: false);
    }

    private static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    public static Plan Preview(string input, string root) => Scan(input, root, true);

    private static Plan Scan(string input, string root, bool captureDigest)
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

        // Only bootstrap a fresh destination. In-place, the loose CSVs themselves
        // are expected. An existing tree without samples is not an empty archive.
        var initialize = !Directory.EnumerateFileSystemEntries(root).Any(p =>
            !same || !p.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || Directory.Exists(p));
        var history = Csv(root, true).Where(f => !Paths.Equals(Path.GetDirectoryName(f), root))
            .ToLookup(Key, f => Path.GetDirectoryName(f)!, Paths);
        var files = new List<Entry>();
        foreach (var path in Csv(input, !same).Where(f => same || !Inside(f, root)).Order(Paths))
        {
            var file = new FileInfo(path);
            var key = Key(path);
            var folders = history[key].Distinct(Paths).Take(2).ToArray();
            var firstReport = initialize && key.EndsWith("运行日报", StringComparison.Ordinal) &&
                key.Length > "运行日报".Length && !key.Contains('.') && key.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
            var dest = firstReport ? Path.Combine(root, key, file.Name) :
                folders.Length == 1 ? Path.Combine(folders[0], file.Name) : null;
            var reason = key.Length == 0 ? "未识别设备或日期" :
                initialize && !firstReport ? "首次归档仅识别带日期的运行日报" :
                !initialize && folders.Length == 0 ? "无历史匹配" :
                folders.Length > 1 ? "匹配多个目录" :
                File.Exists(dest) || Directory.Exists(dest) ? "目标已存在" : "";
            string? digest = null;
            if (captureDigest && reason.Length == 0)
            {
                try { digest = Digest(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    reason = "无法读取，可能正被占用";
                }
            }
            files.Add(new(path, reason.Length == 0 ? dest : null, reason, file.Exists ? file.Length : 0, file.LastWriteTimeUtc, digest));
        }

        var conflicts = files.Where(f => f.Destination != null).GroupBy(f => f.Destination!, Paths)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(Paths);
        return new(input, root, files.Select(f => f.Destination != null && conflicts.Contains(f.Destination)
            ? f with { Destination = null, Reason = "来源重名" } : f).ToArray(), initialize);
    }

    public static IReadOnlyList<Entry> Move(Plan plan)
    {
        var refreshed = Scan(plan.Input, plan.Root, false);
        var current = refreshed.Files.ToHashSet();
        var created = new HashSet<string>(Paths);
        var results = new List<Entry>();
        foreach (var file in plan.Files)
        {
            if (file.Destination == null) { results.Add(file); continue; }
            try
            {
                if (plan.Initialize != refreshed.Initialize || !current.Contains(file with { Digest = null }))
                {
                    results.Add(file with { Reason = "文件或归档目录已变化" });
                    continue;
                }
                var target = Path.GetDirectoryName(file.Destination)!;
                DirectoryPath(Path.GetDirectoryName(file.Source)!);
                var source = new FileInfo(file.Source);
                if (!source.Exists || source.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    source.Length != file.Size || source.LastWriteTimeUtc != file.Modified || Digest(file.Source) != file.Digest)
                {
                    results.Add(file with { Reason = "来源文件已变化" });
                    continue;
                }
                if (plan.Initialize && !created.Contains(target))
                {
                    DirectoryPath(plan.Root);
                    if (Directory.Exists(target) || !Paths.Equals(Path.GetDirectoryName(target), plan.Root))
                        throw new IOException();
                    Directory.CreateDirectory(target);
                    created.Add(target);
                }
                DirectoryPath(target);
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
