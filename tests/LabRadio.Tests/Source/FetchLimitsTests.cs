// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Source;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Source;

/// <summary>The redirect limit and the body size cap of the source.</summary>
public sealed class FetchLimitsTests
{
    private const string Feed = "/rss";
    private const string Robots = "/robots.txt";
    private const string RedirectHop = "/r1";
    private const string RedirectLimitKey = "LabRadio:Feed:RedirectLimit";
    private const string MaxBodyBytesKey = "LabRadio:Feed:MaxBodyBytes";
    private const string RequestTimeoutKey = "LabRadio:Feed:RequestTimeout";
    private const int MaxBodyBytes = 524288;

    /// <summary>A redirect chain over <c>Feed:RedirectLimit</c> is refused; a chain at the limit is followed.</summary>
    [Theory]
    [InlineData(6, "Failed", 6)]
    [InlineData(5, "Fetched", 6)]
    [InlineData(0, "Fetched", 1)]
    public async Task FetchNewsFeedAsync_RedirectChain_IsRefusedOverTheLimitAsync(int redirects, string expected, int feedRequests)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[RedirectLimitKey] = "5");
        string from = Feed;
        for (int hop = 1; hop <= redirects; hop++)
        {
            string to = "/r" + hop.ToString(System.Globalization.CultureInfo.InvariantCulture);
            rig.Server.Script(from, FeedAnswer.Redirect(to));
            from = to;
        }

        rig.Server.Script(from, FeedAnswer.Feed());

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, fetch.Kind.ToString());
        Assert.Equal(feedRequests, rig.Server.Requests.Count(r => r.Path != Robots));
    }

    /// <summary>
    /// A feed request that ends at a limit stores the sender's code as the host's last outcome: <c>redirect_limit</c> for a redirect
    /// over the limit, <c>body_too_large</c> for a body over the cap.
    /// </summary>
    /// <param name="overCap">True for a body over the cap; false for a redirect over a limit of 0.</param>
    /// <param name="expected">The stored outcome.</param>
    [Theory]
    [InlineData(false, "redirect_limit")]
    [InlineData(true, "body_too_large")]
    public async Task FetchNewsFeedAsync_OverALimit_StoresTheSenderCodeAsync(bool overCap, string expected)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values =>
        {
            values[RedirectLimitKey] = "0";
            values[MaxBodyBytesKey] = "524288";
        });
        rig.Server.Script(Feed, overCap ? new FeedAnswer(Body: FeedBodies.OfSize(MaxBodyBytes + 1), Gzip: true) : FeedAnswer.Redirect(RedirectHop));

        // Act
        await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, (await rig.StateAsync()).LastOutcome);
    }

    /// <summary>A limit of 0 refuses the first redirect.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RedirectWithLimitZero_IsRefusedAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[RedirectLimitKey] = "0");
        rig.Server.Script(Feed, FeedAnswer.Redirect(RedirectHop));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Failed, fetch.Kind);
        Assert.Empty(rig.Server.RequestsTo(RedirectHop));
    }

    /// <summary>A feed body over <c>Feed:MaxBodyBytes</c> decompressed bytes is rejected; a body at the cap is read.</summary>
    [Theory]
    [InlineData(MaxBodyBytes + 1, "Failed")]
    [InlineData(MaxBodyBytes, "Fetched")]
    public async Task FetchNewsFeedAsync_BodySize_IsRejectedOverTheCapAsync(int bytes, string expected)
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[MaxBodyBytesKey] = "524288");
        rig.Server.Script(Feed, new FeedAnswer(Body: FeedBodies.OfSize(bytes), Gzip: true));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expected, fetch.Kind.ToString());
    }

    /// <summary>A robots.txt body over the cap counts as unreachable: no feed request.</summary>
    [Fact]
    public async Task FetchNewsFeedAsync_RobotsOverTheCap_SendsNoFeedRequestAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[MaxBodyBytesKey] = "524288");
        rig.Server.Script(Robots, FeedAnswer.Text(FakeFeedServer.AllowAll + "#" + new string('x', MaxBodyBytes)));

        // Act
        FeedFetch fetch = await rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(FeedFetchKind.Disallowed, fetch.Kind);
        Assert.Empty(rig.Server.RequestsTo(Feed));
    }

    /// <summary>
    /// A body that stops after the headers is a failure once <c>Feed:RequestTimeout</c> passes on the clock: the interval doubles from
    /// the failure. The first 20 s timer is the robots.txt request, the second the feed request.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_BodyStalls_FailsAfterTheRequestTimeoutAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[RequestTimeoutKey] = "00:00:20");
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Feed, FeedAnswer.Feed() with { HoldBody = release.Task });
        Task<FeedFetch> fetch = rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(20));
        FeedFetch result = await fetch.WaitAsync(TestContext.Current.CancellationToken);
        release.SetResult();

        // Assert
        Assert.Equal(FeedFetchKind.Failed, result.Kind);
        Assert.Equal(FeedRig.Start.AddSeconds(20).AddMinutes(360), result.NextFetchAt);
        Assert.Equal("transport_error", (await rig.StateAsync()).LastOutcome);
    }

    /// <summary>
    /// A request whose response headers never arrive is a failure once <c>Feed:RequestTimeout</c> passes on the clock: the interval
    /// doubles from the failure. The first 20 s timer is the robots.txt request, the second the feed request.
    /// </summary>
    [Fact]
    public async Task FetchNewsFeedAsync_HeadersNeverArrive_FailsAfterTheRequestTimeoutAsync()
    {
        // Arrange
        using FeedRig rig = await FeedRig.StartAsync(values => values[RequestTimeoutKey] = "00:00:20");
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Server.Script(Feed, FeedAnswer.Feed() with { Hold = release.Task });
        Task<FeedFetch> fetch = rig.Etiquette().FetchNewsFeedAsync(rig.Feed, DateTimeOffset.MaxValue, TestContext.Current.CancellationToken);

        // Act
        await rig.Time.WaitForTimerAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        await rig.Time.AdvanceTimerAsync(TimeSpan.FromSeconds(20));
        FeedFetch result = await fetch.WaitAsync(TestContext.Current.CancellationToken);
        release.SetResult();

        // Assert
        Assert.Equal(FeedFetchKind.Failed, result.Kind);
        Assert.Equal(FeedRig.Start.AddSeconds(20).AddMinutes(360), result.NextFetchAt);
        Assert.Equal("transport_error", (await rig.StateAsync()).LastOutcome);
    }
}
