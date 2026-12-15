using System.Net;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PoetryRefreshPolicyTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly PoetryStatusSnapshot Initial = new("A", "source A", false);

    [Fact]
    public void Accept_AppliesImmediatelyWhenThePanelIsHidden()
    {
        var policy = new PoetryRefreshPolicy(Initial);

        var applied = policy.Accept(new PoetryStatusSnapshot("B", "source B", false), Start, panelVisible: false);

        Assert.Equal("B", applied?.Text);
        Assert.Equal("B", policy.LastAppliedText);
        Assert.Equal("B", policy.Applied?.Text);
        Assert.Null(policy.Pending);
    }

    [Fact]
    public void Accept_DefersWhileThePanelIsVisible()
    {
        var policy = new PoetryRefreshPolicy(Initial);

        var applied = policy.Accept(new PoetryStatusSnapshot("B", "source B", false), Start, panelVisible: true);

        Assert.Null(applied);
        Assert.Equal("A", policy.LastAppliedText);
        Assert.Equal("B", policy.Pending?.Text);
        Assert.Equal("B", policy.ApplyPending()?.Text);
        Assert.Equal("A", Initial.Text);
    }

    [Fact]
    public void Accept_DeduplicatesByTextEvenWhenTheSourceChanges()
    {
        var policy = new PoetryRefreshPolicy(Initial);

        var applied = policy.Accept(
            new PoetryStatusSnapshot("A", "another source", false),
            Start,
            panelVisible: false);

        Assert.Null(applied);
        Assert.Null(policy.Pending);
        Assert.Equal("A", policy.LastAppliedText);
    }

    [Fact]
    public void Accept_ReplacesAnOlderPendingPoemWithTheLatestLine()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.Accept(new PoetryStatusSnapshot("B", "source B", false), Start, panelVisible: true);
        policy.Accept(new PoetryStatusSnapshot("C", "source C", false), Start, panelVisible: true);

        Assert.Equal("C", policy.Pending?.Text);
        Assert.Equal("C", policy.ApplyPending()?.Text);
    }

    [Fact]
    public void TryBeginCacheRefill_IsIndependentOfTheFifteenMinuteRefreshThrottle()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.RecordSuccess(Start);

        Assert.False(policy.TryBeginAttempt(Start.AddMinutes(1)));
        Assert.True(policy.TryBeginCacheRefill(Start.AddMinutes(1)));

        policy.RecordCacheRefill(Start.AddMinutes(1));
        Assert.False(policy.TryBeginCacheRefill(Start.AddMinutes(1).AddSeconds(30)));
        Assert.True(policy.TryBeginCacheRefill(Start.AddMinutes(2)));
    }

    [Fact]
    public void TryBeginCacheRefill_RespectsRetryBackoff()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start);

        Assert.False(policy.TryBeginCacheRefill(Start.AddMinutes(4)));
        Assert.True(policy.TryBeginCacheRefill(Start.AddMinutes(5)));
    }

    [Fact]
    public void Configure_NewCacheKeyResetsCacheRefillCadence()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.Configure("https://poetry.example|0");
        policy.RecordCacheRefill(Start);

        Assert.False(policy.TryBeginCacheRefill(Start.AddSeconds(30)));
        Assert.True(policy.Configure("https://poetry.example|1"));
        Assert.True(policy.TryBeginCacheRefill(Start.AddSeconds(30)));
    }

    [Fact]
    public void TryBeginAttempt_AllowsTheFirstFetchThenThrottlesForFifteenMinutes()
    {
        var policy = new PoetryRefreshPolicy(Initial);

        Assert.True(policy.TryBeginAttempt(Start));
        policy.Accept(new PoetryStatusSnapshot("B", "source B", false), Start, panelVisible: false);

        Assert.False(policy.TryBeginAttempt(Start.AddMinutes(14)));
        Assert.True(policy.TryBeginAttempt(Start.AddMinutes(15)));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public void RecordFailure_BacksOffFiveMinutesForRetryableResponses(HttpStatusCode statusCode)
    {
        var policy = new PoetryRefreshPolicy(Initial);

        policy.RecordFailure(statusCode, Start);

        Assert.Equal(Start.AddMinutes(5), policy.BackoffUntil);
        Assert.False(policy.TryBeginAttempt(Start.AddMinutes(4)));
        Assert.True(policy.TryBeginAttempt(Start.AddMinutes(5)));
    }

    [Fact]
    public void RecordFailure_EscalatesRetryableBackoffToFifteenThenSixtyMinutes()
    {
        var policy = new PoetryRefreshPolicy(Initial);

        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start);
        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start.AddMinutes(5));
        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start.AddMinutes(20));
        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start.AddMinutes(80));

        Assert.Equal(Start.AddMinutes(140), policy.BackoffUntil);
    }

    [Fact]
    public void RecordFailure_TransportFailureUsesShortBackoffAndResetsEscalation()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start);

        policy.RecordFailure(null, Start.AddMinutes(5));

        Assert.Equal(Start.AddMinutes(10), policy.BackoffUntil);
        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.False(policy.TryBeginAttempt(Start.AddMinutes(9)));
        Assert.True(policy.TryBeginAttempt(Start.AddMinutes(10)));
    }

    [Fact]
    public void Configure_NewCacheKeyClearsPendingAndAllowsImmediateAttempt()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.Configure("https://poetry.example|0");
        policy.Accept(new PoetryStatusSnapshot("B", "source B", false), Start, panelVisible: true);
        policy.RecordFailure(HttpStatusCode.TooManyRequests, Start);

        Assert.True(policy.Configure("https://poetry.example|1"));
        Assert.Null(policy.Pending);
        Assert.Equal(0, policy.ConsecutiveFailures);
        Assert.Null(policy.BackoffUntil);
        Assert.True(policy.TryBeginAttempt(Start));
    }

    [Fact]
    public void Configure_SameCacheKeyKeepsPendingAndThrottle()
    {
        var policy = new PoetryRefreshPolicy(Initial);
        policy.Configure("https://poetry.example|0");
        policy.Accept(new PoetryStatusSnapshot("B", "source B", false), Start, panelVisible: true);

        Assert.False(policy.Configure("https://poetry.example|0"));
        Assert.Equal("B", policy.Pending?.Text);
        Assert.False(policy.TryBeginAttempt(Start.AddMinutes(1)));
    }

    [Fact]
    public void BuildCacheKey_UsesTwoPartsWithoutTypeAndThreeWithType()
    {
        Assert.Equal(
            "https://poetry.example|1",
            PoetryRefreshPolicy.BuildCacheKey(" https://poetry.example/ ", 1));
        Assert.Equal(
            "https://poetry.example|1|status",
            PoetryRefreshPolicy.BuildCacheKey("https://poetry.example/", 1, "Status"));
        Assert.Equal(
            "https://poetry.example|1",
            PoetryRefreshPolicy.BuildCacheKey("https://poetry.example/", 1, "   "));
    }

    [Fact]
    public void BuildCacheKey_NormalizesSchemeAndHostButPreservesPathCase()
    {
        Assert.Equal(
            "https://poetry.example/Path/To/Poem|0",
            PoetryRefreshPolicy.BuildCacheKey("HTTPS://Poetry.Example/Path/To/Poem/", 0));
        Assert.NotEqual(
            PoetryRefreshPolicy.BuildCacheKey("https://poetry.example/Path", 0),
            PoetryRefreshPolicy.BuildCacheKey("https://poetry.example/path", 0));
    }

    [Fact]
    public void BuildCacheKey_HandlesNullAndWhitespaceUrls()
    {
        Assert.Equal("|0", PoetryRefreshPolicy.BuildCacheKey(null, 0));
        Assert.Equal("|1", PoetryRefreshPolicy.BuildCacheKey("   ", 1));
    }
}
