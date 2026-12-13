using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class DetailSortPresentationTests
{
    [Fact]
    public void HeaderText_LeavesInactiveColumnsPlain()
    {
        Assert.Equal("等级", DetailSortPresentation.HeaderText("等级", "device", "severity", descending: true));
    }

    [Theory]
    [InlineData(false, "等级 ↑")]
    [InlineData(true, "等级 ↓")]
    public void HeaderText_AppendsTheDirectionArrow(bool descending, string expected)
    {
        Assert.Equal(expected, DetailSortPresentation.HeaderText("等级", "severity", "severity", descending));
    }

    [Theory]
    [InlineData(false, "时间 ↓")]
    [InlineData(true, "时间 ↑")]
    public void HeaderText_InvertsTheArrowForTimeBecauseNewestComesFirst(bool descending, string expected)
    {
        // Time's natural order is newest-first, so an unset flag already means
        // descending and the arrow must follow the visible order.
        Assert.Equal(expected, DetailSortPresentation.HeaderText("时间", "time", "time", descending));
    }

    [Theory]
    [InlineData("severity", false, "按等级升序")]
    [InlineData("severity", true, "按等级降序")]
    [InlineData("time", false, "按时间降序")]
    [InlineData("time", true, "按时间升序")]
    public void SortStatusText_MatchesTheVisibleOrder(string key, bool descending, string expected)
    {
        var label = key == "time" ? "时间" : "等级";
        Assert.Equal(expected, DetailSortPresentation.SortStatusText(label, key, key, descending));
    }

    [Fact]
    public void SeverityRank_OrdersHighBeforeLowAndUnknownLast()
    {
        Assert.True(DetailSortPresentation.SeverityRank("高") < DetailSortPresentation.SeverityRank("中"));
        Assert.True(DetailSortPresentation.SeverityRank("中") < DetailSortPresentation.SeverityRank("低"));
        Assert.True(DetailSortPresentation.SeverityRank("低") < DetailSortPresentation.SeverityRank(null));
    }
}
