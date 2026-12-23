using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class ArchiveAndClipboardTests
{
    [Fact]
    public void VerifiedTransferPreservesSourceWhenDigestChanges()
    {
        using var root = new TemporaryDirectory();
        var source = Path.Combine(root.Path, "source.csv");
        var target = Path.Combine(root.Path, "target.csv");
        File.WriteAllText(source, "test");
        var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(source)));
        var entry = new ReportArchive.Entry(source, target, "", 4, File.GetLastWriteTimeUtc(source), digest);
        Assert.Throws<IOException>(() => ReportArchive.CopyVerified(entry with { Digest = "changed" }));
        Assert.False(File.Exists(target));
        Assert.True(File.Exists(source));
        ReportArchive.CopyVerified(entry);
        Assert.False(File.Exists(source));
        Assert.Equal("test", File.ReadAllText(target));
    }

    [Fact]
    public void MigrationMapsUniqueLeafAndRejectsStalePlan()
    {
        using var root = new TemporaryDirectory();
        var input = Directory.CreateDirectory(Path.Combine(root.Path, "source")).FullName;
        var target = Path.Combine(root.Path, "target");
        ReportArchive.CreateRoot(target);
        var room = Directory.CreateDirectory(Path.Combine(target, "room"));
        File.WriteAllText(Path.Combine(room.FullName, "A运行日报_20261218.csv"), "time,Uab\n0,380");
        var sourceFile = DeviceProfileStore.PathFor(input);
        var targetFile = DeviceProfileStore.PathFor(target);
        try
        {
            DeviceProfileStore.Write(sourceFile, ["A运行日报"], _ => new(Photovoltaic: true));
            var plan = ProfileMigration.Preview(input, target);
            Assert.Equal("room/A运行日报", Assert.Single(plan.Changes).Target);
            DeviceProfileStore.Write(sourceFile, ["A运行日报"], _ => new(ExportAllowed: true));
            Assert.Throws<IOException>(() => ProfileMigration.Apply(plan));
            Assert.False(File.Exists(targetFile));
            Assert.Equal(1, ProfileMigration.Apply(ProfileMigration.Preview(input, target)));
            Assert.True(File.Exists(sourceFile));
            Assert.Equal(0, ProfileMigration.Apply(ProfileMigration.Preview(input, target)));
        }
        finally
        {
            if (File.Exists(sourceFile)) File.Delete(sourceFile);
            if (File.Exists(targetFile)) File.Delete(targetFile);
        }
    }

    [Theory]
    [InlineData("new", "同名内容不同")]
    [InlineData("old", "内容相同")]
    public void ExistingReportIsNeverOverwritten(string data, string expected)
    {
        using var root = new TemporaryDirectory();
        var input = Directory.CreateDirectory(Path.Combine(root.Path, "input"));
        var target = Directory.CreateDirectory(Path.Combine(root.Path, "archive"));
        var room = target.CreateSubdirectory("room");
        const string name = "A运行日报_20261218.csv";
        File.WriteAllText(Path.Combine(room.FullName, name), "old");
        File.WriteAllText(Path.Combine(input.FullName, name), data);
        var plan = ReportArchive.Preview(input.FullName, target.FullName);
        Assert.Contains(expected, Assert.Single(ReportArchive.Move(plan)).Reason);
        Assert.Equal("old", File.ReadAllText(Path.Combine(room.FullName, name)));
        Assert.Equal(data, File.ReadAllText(Path.Combine(input.FullName, name)));
    }

    [Fact]
    public void FirstArchiveExplainsDuplicateReportsWithoutMovingThem()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = root.CreateSubdirectory("in");
            var archive = root.CreateSubdirectory("out");
            foreach (var folder in new[] { "a", "b" })
                File.WriteAllText(Path.Combine(input.CreateSubdirectory(folder).FullName, "A运行日报_20261218.csv"), folder);
            var plan = ReportArchive.Preview(input.FullName, archive.FullName);
            Assert.True(plan.Initialize);
            Assert.All(plan.Files, file => Assert.Null(file.Destination));
            Assert.Contains("来源重名 2 份", ReportArchive.NoMoveMessage(plan));
            Assert.Empty(archive.GetFileSystemInfos());
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ArchivePreservesDistinctDeviceSeparators()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = root.CreateSubdirectory("in");
            var archive = root.CreateSubdirectory("out");
            File.WriteAllText(Path.Combine(archive.CreateSubdirectory("room").FullName, "A-B_20261217.csv"), "history");
            File.WriteAllText(Path.Combine(input.FullName, "A_B_20261218.csv"), "other");
            Assert.Null(Assert.Single(ReportArchive.Preview(input.FullName, archive.FullName).Files).Destination);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstArchiveCreatesOnlyConfirmedFolders(bool same)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var archive = root.CreateSubdirectory("archive");
            var input = same ? archive : root.CreateSubdirectory("input");
            string[] reports = ["A运行日报_20261217.csv", "A运行日报_20261218.csv", "高压运行日报_20261218.csv"];
            foreach (var file in reports) File.WriteAllText(Path.Combine(input.FullName, file), "test");
            File.WriteAllText(Path.Combine(input.FullName, "notes_20261218.csv"), "unrelated");
            var plan = ReportArchive.Preview(input.FullName, archive.FullName);
            Assert.True(plan.Initialize);
            Assert.Empty(archive.GetDirectories());
            Assert.Equal(3, plan.Files.Count(f => f.Destination != null));
            var moved = ReportArchive.Move(plan);
            Assert.Equal(3, moved.Count(f => f.Reason == ""));
            Assert.Equal(2, archive.GetDirectories().Length);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(archive.FullName, "A运行日报")).Length);
            Assert.True(File.Exists(Path.Combine(input.FullName, "notes_20261218.csv")));
            Assert.DoesNotContain(ReportArchive.Preview(input.FullName, archive.FullName).Files, e => e.Destination != null);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void ArchiveTreeChangedAfterPreviewDoesNotCreateDirectories()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = root.CreateSubdirectory("input");
            var archive = root.CreateSubdirectory("archive");
            var source = Path.Combine(input.FullName, "设备运行日报_20261218.csv");
            File.WriteAllText(source, "keep");
            var plan = ReportArchive.Preview(input.FullName, archive.FullName);
            archive.CreateSubdirectory("已有分类");
            Assert.NotEmpty(Assert.Single(ReportArchive.Move(plan)).Reason);
            Assert.Equal("keep", File.ReadAllText(source));
            Assert.Single(archive.GetDirectories());
            Assert.Throws<ArgumentException>(() => ReportArchive.Preview(input.FullName, root.FullName));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ArchiveUsesHistoricalNameNotFolderOrTransformerNumber(bool same)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var archive = root.CreateSubdirectory("归档");
            var input = same ? archive : root.CreateSubdirectory("待整理");
            var room = archive.CreateSubdirectory("4栋配电房/低压");
            var other = archive.CreateSubdirectory("1栋配电房");
            const string file = "宿舍楼3TM1变压器运行日报_2026_12_18.csv";
            File.WriteAllText(Path.Combine(room.FullName, "宿舍楼3TM1变压器运行日报_20261217.csv"), "old");
            File.WriteAllText(Path.Combine(other.FullName, "综合楼3TM1变压器运行日报_20261217.csv"), "other");
            var source = Path.Combine(input.FullName, file);
            File.WriteAllText(source, "new");
            File.WriteAllText(Path.Combine(input.FullName, "memo.txt"), "ignore");
            var plan = ReportArchive.Preview(input.FullName, archive.FullName);
            Assert.True(File.Exists(source));
            var entry = Assert.Single(ReportArchive.Move(plan));
            Assert.Empty(entry.Reason);
            Assert.Equal("new", File.ReadAllText(Path.Combine(room.FullName, file)));
            Assert.False(File.Exists(source));
            Assert.Empty(ReportArchive.Preview(input.FullName, archive.FullName).Files);
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("ambiguous")]
    [InlineData("unknown")]
    [InlineData("existing")]
    [InlineData("changed")]
    [InlineData("same-size")]
    [InlineData("late")]
    [InlineData("duplicate")]
    public void AmbiguousOrChangedFilesStayInPlace(string mode)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = root.CreateSubdirectory("input");
            var archive = root.CreateSubdirectory("archive");
            var room = archive.CreateSubdirectory("a");
            const string filename = "高压_20261218.csv";
            const string old = "高压_20261217.csv";
            var source = Path.Combine(input.FullName, filename);
            var dest = Path.Combine(room.FullName, filename);
            File.WriteAllText(source, "new");
            if (mode != "unknown") File.WriteAllText(Path.Combine(room.FullName, old), "old");
            if (mode == "ambiguous") File.WriteAllText(Path.Combine(archive.CreateSubdirectory("b").FullName, old), "b");
            if (mode == "duplicate") File.WriteAllText(Path.Combine(input.CreateSubdirectory("b").FullName, filename), "b");
            if (mode == "existing") File.WriteAllText(dest, "protected");
            var plan = ReportArchive.Preview(input.FullName, archive.FullName);
            if (mode == "late") File.WriteAllText(dest, "protected");
            if (mode == "changed") File.AppendAllText(source, "more");
            if (mode == "same-size")
            {
                File.WriteAllText(source, "xyz");
                File.SetLastWriteTimeUtc(source, plan.Files[0].Modified);
            }
            var result = ReportArchive.Move(plan);
            Assert.NotEmpty(result);
            Assert.All(result, item => Assert.NotEmpty(item.Reason));
            Assert.True(File.Exists(source));
            if (File.Exists(dest)) Assert.Equal("protected", File.ReadAllText(dest));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData(0, 0, "未找到")]
    [InlineData(3, 3, "无法判定")]
    [InlineData(3, 1, "已检测 2/3 份，跳过 1 份")]
    [InlineData(3, 0, "未触发异常规则")]
    public void ClipboardLimitsConclusionToCoverage(int total, int skipped, string expected)
    {
        var text = new ReportSummaryComposer().BuildClipboardText(new ReportSummaryContext
        {
            TotalFiles = total,
            SkippedFiles = skipped,
            InputDirectory = "private",
            ReportPath = "private.xlsx"
        });
        Assert.Contains(expected, text);
        Assert.DoesNotContain("private", text);
        Assert.DoesNotContain("设备正常", text);
    }

    [Theory]
    [InlineData("允许反送", "保留方向记录")]
    [InlineData("禁止反送", "核对并网记录")]
    [InlineData("反送约定未知", "核对反送约定")]
    public void ReversePowerFollowsDocumentedPolicy(string policy, string expected)
    {
        var text = new ReportSummaryComposer().BuildClipboardText(new()
        {
            TotalFiles = 1,
            AnomalyFiles = 1,
            AnomalyRecords = 1,
            DetailPreview = [new() { IssueType = "反向有功功率" }],
            EvidenceNotes = [$"设备 负有功 2 个采样点，已登记光伏，{policy}。"]
        });
        Assert.Contains(expected, text);
        Assert.DoesNotContain("接线错误", text);
    }

    [Theory]
    [InlineData("高压过流", "回路负荷")]
    [InlineData("高压欠压", "下限")]
    [InlineData("传感器故障", "传感器读数")]
    [InlineData("电流不平衡", "各相负荷")]
    [InlineData("反向有功功率", "计量方向")]
    [InlineData("未分类", "异常明细")]
    public void ClipboardUsesEvidenceWithoutGuessing(string issue, string expected)
    {
        var text = new ReportSummaryComposer().BuildClipboardText(new()
        {
            TotalFiles = 43,
            AnomalyFiles = 9,
            AnomalyRecords = 225,
            DetailPreview = [new() { IssueType = issue, RecommendedAction = "设备离线" }],
            EvidenceNotes = ["路径不应出现在剪贴板中", "某设备未确认全天覆盖"]
        });
        Assert.Contains(expected, text);
        Assert.Contains("采样不完整", text);
        Assert.DoesNotContain("路径", text);
        Assert.DoesNotContain("设备离线", text);
        Assert.True(text.Split('\n').Length <= 6);
    }
}
