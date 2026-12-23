using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public static class ReportArchive
{
    public sealed record Entry(string Source, string? Destination, string Reason, long Size, DateTime Modified, string? Digest);
    public sealed record Plan(string Input, string Root, IReadOnlyList<Entry> Files, bool Initialize);

    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    internal static string DirectoryPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("请选择完整的文件夹路径。");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        for (var dir = new DirectoryInfo(full); dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("请选择可访问的普通文件夹。");
        return full;
    }

    public static void CreateRoot(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("请选择完整路径。");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        DirectoryPath(Path.GetDirectoryName(full) ?? "");
        Directory.CreateDirectory(full);
        DirectoryPath(full);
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
                key.Length > "运行日报".Length && key[0] != '.' && key.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
            var dest = firstReport ? Path.Combine(root, key, file.Name) :
                folders.Length == 1 ? Path.Combine(folders[0], file.Name) : null;
            var reason = key.Length == 0 ? "未识别设备或日期" :
                initialize && !firstReport ? "首次归档仅识别带日期的运行日报" :
                !initialize && folders.Length == 0 ? "无历史匹配" :
                folders.Length > 1 ? "匹配多个目录" :
                File.Exists(dest) || Directory.Exists(dest) ? "目标已存在" : "";
            if (captureDigest && reason == "目标已存在" && File.Exists(dest))
            {
                try
                {
                    if (!File.GetAttributes(dest).HasFlag(FileAttributes.ReparsePoint))
                        reason = file.Length == new FileInfo(dest).Length && Digest(path) == Digest(dest)
                            ? "内容相同，保留来源" : "同名内容不同，不覆盖";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    reason = "同名文件无法核对，保留来源";
                }
            }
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

    public static string NoMoveMessage(Plan plan)
    {
        if (plan.Initialize && plan.Files.Count > 0 &&
            plan.Files.All(f => f.Reason is "未识别设备或日期" or "首次归档仅识别带日期的运行日报"))
            return "未找到带日期的运行日报，未创建文件夹。请核对文件名，例如「设备运行日报_20261218.csv」。";

        var reasons = plan.Files.GroupBy(f => f.Reason).Select(g => $"{g.Key} {g.Count()} 份");
        return "没有可安全移动的文件。" + string.Join("，", reasons) +
            (plan.Files.Any(f => f.Reason == "无历史匹配") ? "。请在对应子目录放入同设备的历史日报后重试。" : "");
    }

    internal static void CopyVerified(Entry file)
    {
        var target = file.Destination ?? throw new ArgumentException("缺少归档路径。");
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var source = new FileStream(file.Source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var created = false;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                source.CopyTo(output);
                output.Flush(true);
            }
            if (Digest(temp) != file.Digest) throw new IOException("复制校验失败。");
            File.Move(temp, target, overwrite: false);
            created = false;
            using var verified = File.OpenRead(target);
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(verified)) != file.Digest ||
                Digest(file.Source) != file.Digest) throw new IOException("文件已变化。");
            File.Delete(file.Source);
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }

    public static IReadOnlyList<Entry> Move(Plan plan)
    {
        var refreshed = Scan(plan.Input, plan.Root, false);
        var current = refreshed.Files.ToHashSet();
        var volume = Path.GetPathRoot(plan.Root);
        if (volume != null && !Paths.Equals(volume, Path.GetPathRoot(plan.Input)) &&
            !volume.StartsWith(@"\\", StringComparison.Ordinal) &&
            new DriveInfo(volume).AvailableFreeSpace < plan.Files.Where(f => f.Destination != null).Sum(f => f.Size))
            throw new IOException("归档磁盘空间不足。");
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
                if (Paths.Equals(Path.GetPathRoot(file.Source), Path.GetPathRoot(file.Destination)))
                    File.Move(file.Source, file.Destination, overwrite: false);
                else
                    CopyVerified(file);
                if (File.Exists(file.Source))
                {
                    results.Add(file with { Reason = "目标已复制，来源仍保留" });
                    continue;
                }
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
