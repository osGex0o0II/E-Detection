using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace EDetection.Desktop.Models;

public sealed class RecentReport : INotifyPropertyChanged
{
    private bool _isLatest;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Path { get; set; } = "";

    public string CreatedAt { get; set; } = "";

    public string CompletedAt { get; set; } = "";

    public string InputDirectory { get; set; } = "";

    public string OutputDirectory { get; set; } = "";

    public int TotalFiles { get; set; }

    public int ProcessedFiles { get; set; }

    public int AnomalyRecords { get; set; }

    public int AnomalyFiles { get; set; }

    public int SkippedFiles { get; set; }

    public double DurationSeconds { get; set; }

    public int DeviceCount { get; set; }

    public List<ReportDeviceSummary> HighRiskDevices { get; set; } = [];

    public List<ReportIssueType> TopIssueTypes { get; set; } = [];

    public ReportSensorOverview SensorOverview { get; set; } = new();

    public int DetailPreviewCount { get; set; }

    public List<ReportDetailPreview> DetailPreview { get; set; } = [];

    // Non-persisted marker distinguishing same-run report_written/summary
    // updates from a new run that happens to reuse the same report path.
    [JsonIgnore]
    public string RunId { get; set; } = "";

    [JsonIgnore]
    public bool IsLatest
    {
        get => _isLatest;
        set
        {
            if (_isLatest == value)
            {
                return;
            }

            _isLatest = value;
            // StatusText embeds the "最新 · " prefix; without a notification
            // the label kept saying 最新 after another report became newest.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
        }
    }

    [JsonIgnore]
    public string FileName => string.IsNullOrWhiteSpace(Path)
        ? "未命名报告"
        : System.IO.Path.GetFileName(Path);

    [JsonIgnore]
    public string CreatedAtText => string.IsNullOrWhiteSpace(CompletedAt)
        ? CreatedAt
        : CompletedAt;

    [JsonIgnore]
    public string SourceText => string.IsNullOrWhiteSpace(InputDirectory)
        ? "输入目录未记录"
        : GetFolderLeaf(InputDirectory);

    [JsonIgnore]
    public string OutputText => string.IsNullOrWhiteSpace(OutputDirectory)
        ? "输出目录未记录"
        : GetFolderLeaf(OutputDirectory);

    [JsonIgnore]
    public string Summary => TotalFiles > 0
        ? $"{AnomalyRecords} 异常 · {AnomalyFiles} 异常文件 · {ProcessedFiles}/{TotalFiles} 文件"
        : $"{AnomalyRecords} 异常 · {AnomalyFiles} 异常文件";

    [JsonIgnore]
    public string RunMetaText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(CreatedAtText))
            {
                parts.Add(CreatedAtText.Trim());
            }

            if (SkippedFiles > 0)
            {
                parts.Add($"跳过 {SkippedFiles}");
            }

            if (FormatHistoryDuration(DurationSeconds) is { } duration)
            {
                parts.Add($"用时 {duration}");
            }

            return string.Join(" · ", parts);
        }
    }

    [JsonIgnore]
    public string DetectionTimeText
    {
        get
        {
            if (TryFormatTimestamp(CompletedAt, out var completed))
            {
                return completed;
            }

            if (TryFormatTimestamp(CreatedAt, out var created))
            {
                return created;
            }

            return "检测时间未知";
        }
    }

    private static bool TryFormatTimestamp(string? value, out string formatted)
    {
        formatted = "";
        var raw = (value ?? "").Trim();
        if (raw.Length == 0)
        {
            return false;
        }

        if (DateTime.TryParseExact(
                raw,
                ["yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            formatted = parsed.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return true;
        }

        return false;
    }

    private static string? FormatHistoryDuration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0)
        {
            return null;
        }

        if (seconds > TimeSpan.MaxValue.TotalSeconds)
        {
            return null;
        }

        return EDetection.Desktop.Services.RunDurationFormatter.Format(
            TimeSpan.FromSeconds(seconds));
    }

    [JsonIgnore]
    public bool HasAnomalies => AnomalyRecords > 0 || AnomalyFiles > 0;

    [JsonIgnore]
    public bool IsAvailable => File.Exists(Path);

    [JsonIgnore]
    public string StatusText
    {
        get
        {
            var status = File.Exists(Path) ? "可打开" : "报告缺失";
            return IsLatest ? $"最新 · {status}" : status;
        }
    }

    private static string GetFolderLeaf(string path)
    {
        var trimmed = path.Trim().TrimEnd(
            System.IO.Path.DirectorySeparatorChar,
            System.IO.Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return path;
        }

        var name = System.IO.Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? trimmed : name;
    }

    public bool Matches(string query, int filterIndex)
    {
        if (filterIndex == 1 && !HasAnomalies)
        {
            return false;
        }

        if (filterIndex == 2 && !IsAvailable)
        {
            return false;
        }

        if (filterIndex == 3 && IsAvailable)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var haystack = string.Join(
            "\n",
            Path,
            FileName,
            CreatedAt,
            CompletedAt,
            InputDirectory,
            OutputDirectory,
            Summary,
            RunMetaText,
            StatusText);
        return haystack.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }
}
