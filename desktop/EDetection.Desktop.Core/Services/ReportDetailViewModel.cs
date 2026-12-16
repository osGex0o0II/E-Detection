using System.Collections.ObjectModel;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class ReportDetailViewModel(ReportDetailPreviewService preview)
{
    private readonly DetailRangeComposer _ranges = new();
    public ObservableCollection<string> IssueTypes { get; } = ["全部类型"];
    public IReadOnlyList<DetailRangeGroup> Groups { get; private set; } = [];

    public int Refresh(IEnumerable<ReportDetailPreview> source, string root, ReportDetailFilterState filter)
    {
        var rows = source.ToList();
        var previous = filter.IssueTypeFilterIndex > 0 && filter.IssueTypeFilterIndex < IssueTypes.Count
            ? IssueTypes[filter.IssueTypeFilterIndex] : "";
        var options = preview.BuildIssueTypeFilters(rows);
        var index = Math.Max(0, options.IndexOf(previous));
        if (!IssueTypes.SequenceEqual(options))
        {
            IssueTypes.Clear();
            foreach (var item in options)
            {
                IssueTypes.Add(item);
            }
        }

        var ranges = _ranges.Compose(rows, root);
        var filtered = _ranges.Filter(ranges, filter with { IssueTypeFilterIndex = index }, options);
        Groups = _ranges.Sort(filtered, filter.SortKey, filter.SortDescending);
        return index;
    }
}
