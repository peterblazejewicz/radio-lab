// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Shared.Fetch;

/// <summary>The shared sender against the fake feed server on a fake clock: redirects by hand, the size cap, the timeout and the hook.</summary>
public sealed class EtiquetteSenderTests
{
    private const string Agent = "LabRadio/1.2.3";
    private const string Robots = "/robots.txt";
    private const string First = "/a";
    private const string Second = "/b";
    private const string Third = "/c";
    private const string Body = "invented body";
    private const string ExtraHeader = "x-extra";
    private const string ExtraValue = "extra-value";
    private const string HookError = "hook failed";
    private static readonly DateTimeOffset s_start = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(20);

    /// <summary>A chain of two redirects on the host is followed by hand within a limit of 2, each hop a request; a limit of 1 ends it at the second hop.</summary>
    /// <param name="redirectLimit">The redirect limit.</param>
    /// <param name="expectedRequests">The number of requests sent.</param>
    /// <param name="expectedFailure">The failure, or null when the body arrives.</param>
    [Theory]
    [InlineData(2, 3, null)]
    [InlineData(1, 2, "redirect_limit")]
    public async Task SendAsync_RedirectChain_IsFollowedWithinTheLimitAsync(int redirectLimit, int expectedRequests, string? expectedFailure)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, FeedAnswer.Redirect(new Uri(server.BaseUrl, Second).ToString()));
        server.Script(Second, FeedAnswer.Redirect(Third));
        server.Script(Third, FeedAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, redirectLimit, maxBodyBytes: 1024);

        // Act
        FetchExchange exchange = await sender.SendAsync(new Uri(server.BaseUrl, First), [], _ => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedFailure, exchange.Failure);
        Assert.Equal(new[] { First, Second, Third }.Take(expectedRequests), server.Requests.Select(r => r.Path));
        Assert.All(server.Requests, r => Assert.Equal(Agent, r.Header("user-agent")));
        if (expectedFailure is null)
        {
            Assert.Equal(HttpStatusCode.OK, exchange.Status);
            Assert.Equal(Body, Encoding.UTF8.GetString(exchange.Body!));
        }
    }

    /// <summary>The caller's extra request headers are sent on every request of a redirect chain, not only the first.</summary>
    [Fact]
    public async Task SendAsync_ExtraHeaders_AreSentOnEveryRedirectHopAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, FeedAnswer.Redirect(Second));
        server.Script(Second, FeedAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);

        // Act
        await sender.SendAsync(new Uri(server.BaseUrl, First), [new KeyValuePair<string, string>(ExtraHeader, ExtraValue)], _ => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([First, Second], server.Requests.Select(r => r.Path));
        Assert.All(server.Requests, r => Assert.Equal(ExtraValue, r.Header(ExtraHeader)));
    }

    /// <summary>A redirect to another host or to <c>http</c> is refused before any request to it.</summary>
    /// <param name="otherHost">True for another host, false for <c>http</c> on the same host.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendAsync_RedirectOffTheHost_IsRefusedBeforeAnyRequestToItAsync(bool otherHost)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        Uri target = otherHost
            ? new UriBuilder(new Uri(server.BaseUrl, Second)) { Host = "localhost" }.Uri
            : new Uri(server.HttpBaseUrl, Second);
        server.Script(First, FeedAnswer.Redirect(target.ToString()));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);

        // Act
        FetchExchange exchange = await sender.SendAsync(new Uri(server.BaseUrl, First), [], _ => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("redirect_refused", exchange.Failure);
        Assert.Equal([First], server.Requests.Select(r => r.Path));
    }

    /// <summary>A body of the cap is read; one byte more is refused.</summary>
    /// <param name="bodyBytes">The body length.</param>
    /// <param name="expectedFailure">The failure, or null when the body is read.</param>
    [Theory]
    [InlineData(100, null)]
    [InlineData(101, "body_too_large")]
    public async Task SendAsync_BodyOverTheCap_IsRefusedAsync(int bodyBytes, string? expectedFailure)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, FeedAnswer.Text(new string('x', bodyBytes)));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 100);

        // Act
        FetchExchange exchange = await sender.SendAsync(new Uri(server.BaseUrl, First), [], _ => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedFailure, exchange.Failure);
        Assert.Equal(expectedFailure is null ? bodyBytes : 0, exchange.Body?.Length ?? 0);
    }

    /// <summary>Any 2xx is read under the size cap: an empty 204 and a 203 give their body; a 203 one byte over the cap is refused.</summary>
    /// <param name="status">The reply status.</param>
    /// <param name="bodyBytes">The body length.</param>
    /// <param name="expectedFailure">The failure, or null when the body is read.</param>
    [Theory]
    [InlineData(204, 0, null)]
    [InlineData(203, 100, null)]
    [InlineData(203, 101, "body_too_large")]
    public async Task SendAsync_AnySuccessReply_ReadsItsBodyUnderTheCapAsync(int status, int bodyBytes, string? expectedFailure)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, new FeedAnswer(status, Body: bodyBytes == 0 ? null : Encoding.UTF8.GetBytes(new string('x', bodyBytes))));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 100);

        // Act
        FetchExchange exchange = await sender.SendAsync(new Uri(server.BaseUrl, First), [], _ => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedFailure, exchange.Failure);
        if (expectedFailure is null)
        {
            Assert.Equal(status, (int)exchange.Status);
            Assert.Equal(bodyBytes, Assert.IsType<byte[]>(exchange.Body).Length);
        }
        else
        {
            Assert.Null(exchange.Body);
        }
    }

    /// <summary>A response whose headers never arrive ends as a failure once the request timeout passes on the fake clock.</summary>
    [Fact]
    public async Task SendAsync_HangingResponse_EndsAtTheTimeoutOnTheFakeClockAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Script(First, FeedAnswer.Text(Body) with { Hold = release.Task });
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);
        Task<FetchExchange> send = sender.SendAsync(new Uri(server.BaseUrl, First), [], _ => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Act
        await time.AdvanceTimerAsync(s_timeout);
        FetchExchange exchange = await send.WaitAsync(TestContext.Current.CancellationToken);
        release.SetResult();

        // Assert
        Assert.EndsWith("CanceledException", exchange.Failure, StringComparison.Ordinal);
        Assert.Null(exchange.Body);
        Assert.False(exchange.Refused);
    }

    /// <summary>The hook runs before every request, robots.txt and each redirect hop included, and sees none of them sent yet.</summary>
    [Fact]
    public async Task SendAsync_Hook_RunsBeforeEveryRequestAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(Robots, FeedAnswer.Text(FakeFeedServer.AllowAll));
        server.Script(First, FeedAnswer.Redirect(Second));
        server.Script(Second, FeedAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);
        List<int> seen = [];
        Task<bool> Hook(CancellationToken token)
        {
            seen.Add(server.Requests.Count);
            return Task.FromResult(true);
        }

        // Act
        await sender.SendAsync(new Uri(server.BaseUrl, Robots), [], Hook, (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);
        await sender.SendAsync(new Uri(server.BaseUrl, First), [], Hook, (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([0, 1, 2], seen);
        Assert.Equal([Robots, First, Second], server.Requests.Select(r => r.Path));
    }

    /// <summary>A hook that refuses sends nothing: on the first request no request at all, on a redirect hop not the hop.</summary>
    /// <param name="allowed">The number of requests the hook allows.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SendAsync_RefusingHook_SendsNothingMoreAsync(int allowed)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, FeedAnswer.Redirect(Second));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);
        int calls = 0;

        // Act
        FetchExchange exchange = await sender.SendAsync(new Uri(server.BaseUrl, First), [], _ => Task.FromResult(calls++ < allowed), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.True(exchange.Refused);
        Assert.Equal(allowed, server.Requests.Count);
    }

    /// <summary>The caller cancels while a request is in flight and the after-request hook throws: the caller's cancellation is thrown.</summary>
    [Fact]
    public async Task SendAsync_ThrowingAfterHookOnCallerCancellation_ThrowsTheCancellationAsync()
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Script(First, FeedAnswer.Text(Body) with { Hold = release.Task });
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);
        int afterCalls = 0;
        Task<FetchExchange> send = sender.SendAsync(
            new Uri(server.BaseUrl, First),
            [],
            _ => Task.FromResult(true),
            (_, _) =>
            {
                afterCalls++;
                throw new InvalidOperationException(HookError);
            },
            caller.Token);
        await server.WaitForRequestsAsync(1);

        // Act
        await caller.CancelAsync();
        Exception? thrown = await Record.ExceptionAsync(() => send);
        release.SetResult();

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
        Assert.Equal(1, afterCalls);
    }

    /// <summary>With no cancellation, an exception of the after-request hook surfaces, after an answer and after a sender failure.</summary>
    /// <param name="redirectOffTheHost">True for a refused redirect, false for a 200 answer.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendAsync_ThrowingAfterHook_SurfacesTheHookErrorAsync(bool redirectOffTheHost)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, redirectOffTheHost ? FeedAnswer.Redirect(new Uri(server.HttpBaseUrl, Second).ToString()) : FeedAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, redirectLimit: 5, maxBodyBytes: 1024);

        // Act
        Exception? thrown = await Record.ExceptionAsync(() => sender.SendAsync(
            new Uri(server.BaseUrl, First),
            [],
            _ => Task.FromResult(true),
            (_, _) => throw new InvalidOperationException(HookError),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(HookError, Assert.IsType<InvalidOperationException>(thrown).Message);
        Assert.Single(server.Requests);
    }

    private static ServiceProvider Services(FakeFeedServer server)
    {
        ServiceCollection services = new();
        DirectorApp.AddFeedClient(services);
        server.PinFeedClient(services);
        return services.BuildServiceProvider();
    }

    private static EtiquetteSender Sender(ServiceProvider services, TimeProvider time, int redirectLimit, int maxBodyBytes) =>
        new(services.GetRequiredService<IHttpClientFactory>().CreateClient(FetchEtiquette.HttpClientName), time, Agent, redirectLimit, maxBodyBytes, s_timeout);
}
