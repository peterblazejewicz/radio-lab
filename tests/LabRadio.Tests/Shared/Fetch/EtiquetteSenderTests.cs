// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Shared.Fetch;

/// <summary>The shared sender against the fake feed and clip servers on a fake clock: redirects by hand, the hop predicate, the size cap, the timeout, the hooks, the sink and the header check.</summary>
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
    private const string LoopbackIp = "127.0.0.1";
    private const string Localhost = "localhost";
    private const string Mpeg = "audio/mpeg";
    private const string PlainText = "text/plain";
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
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), [new KeyValuePair<string, string>(ExtraHeader, ExtraValue)]), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        Task<FetchExchange> send = sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        Task<bool> Hook(Uri next, CancellationToken token)
        {
            seen.Add(server.Requests.Count);
            return Task.FromResult(true);
        }

        // Act
        await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, Robots), []), Hook, (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);
        await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), Hook, (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), []), (_, _) => Task.FromResult(calls++ < allowed), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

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
            new FetchRequest(new Uri(server.BaseUrl, First), []),
            (_, _) => Task.FromResult(true),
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
            new FetchRequest(new Uri(server.BaseUrl, First), []),
            (_, _) => Task.FromResult(true),
            (_, _) => throw new InvalidOperationException(HookError),
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(HookError, Assert.IsType<InvalidOperationException>(thrown).Message);
        Assert.Single(server.Requests);
    }

    /// <summary>
    /// A hop to another host of one fake server: with no predicate it is refused as before; a predicate that admits a hop from the
    /// loopback IP to <c>localhost</c> follows that hop and refuses the hop back, each refusal before any request to the other host.
    /// </summary>
    /// <param name="withPredicate">Whether the predicate is given.</param>
    /// <param name="startOnLocalhost">True to start on <c>localhost</c> and hop to the loopback IP, false for the reverse.</param>
    /// <param name="expectedFailure">The failure, or null when the hop is followed.</param>
    /// <param name="expectedRequests">The number of requests sent.</param>
    [Theory]
    [InlineData(false, false, "redirect_refused", 1)]
    [InlineData(true, false, null, 2)]
    [InlineData(true, true, "redirect_refused", 1)]
    public async Task SendAsync_HopToAnotherHost_IsFollowedOnlyWhenThePredicateAdmitsItAsync(bool withPredicate, bool startOnLocalhost, string? expectedFailure, int expectedRequests)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        Uri from = startOnLocalhost ? server.LocalhostOrigin : server.Origin;
        Uri to = startOnLocalhost ? server.Origin : server.LocalhostOrigin;
        server.Script(First, ClipAnswer.Redirect(new Uri(to, Second).ToString()));
        server.Script(Second, ClipAnswer.Text(Body));
        Func<Uri, Uri, bool>? hopAllowed = withPredicate ? (f, t) => f.Host == LoopbackIp && t.Host == Localhost : null;
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: 1024);

        // Act
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(from, First), [], hopAllowed), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedFailure, exchange.Failure);
        Assert.Equal(new[] { from.Authority, to.Authority }.Take(expectedRequests), server.Requests.Select(r => r.Header("host")));
        if (expectedFailure is null)
        {
            Assert.Equal(Body, Encoding.UTF8.GetString(exchange.Body!));
        }
    }

    /// <summary>The before-request hook receives the URI about to be sent, each hop included, before that request is sent.</summary>
    [Fact]
    public async Task SendAsync_BeforeRequestHook_ReceivesEachUriAboutToBeSentAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        server.Script(First, ClipAnswer.Redirect(new Uri(server.LocalhostOrigin, Second).ToString()));
        server.Script(Second, ClipAnswer.Redirect(Third));
        server.Script(Third, ClipAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: 1024);
        List<(Uri Next, int Sent)> seen = [];
        Task<bool> Hook(Uri next, CancellationToken token)
        {
            seen.Add((next, server.Requests.Count));
            return Task.FromResult(true);
        }

        // Act
        await sender.SendAsync(new FetchRequest(new Uri(server.Origin, First), [], (_, t) => t.Host == Localhost), Hook, (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal([new Uri(server.Origin, First), new Uri(server.LocalhostOrigin, Second), new Uri(server.LocalhostOrigin, Third)], seen.Select(s => s.Next));
        Assert.Equal([0, 1, 2], seen.Select(s => s.Sent));
    }

    /// <summary>With a sink the body bytes go to the sink, not into the exchange.</summary>
    [Fact]
    public async Task SendAsync_Sink_ReceivesTheBodyBytesAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        ClipAnswer clip = ClipAnswer.Clip();
        server.Script(First, clip);
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: clip.Body!.Length);
        using MemoryStream sink = new();

        // Act
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.Origin, First), [], Sink: sink), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(exchange.Failure);
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        Assert.Equal(Mpeg, exchange.ContentType);
        Assert.Null(exchange.Body);
        Assert.Equal(clip.Body, sink.ToArray());
    }

    /// <summary>A header check that refuses the content type ends the exchange before the body: nothing reaches the sink.</summary>
    [Fact]
    public async Task SendAsync_HeaderCheckRefusesTheContentType_StopsBeforeTheBodyAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        server.Script(First, ClipAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: 1024);
        using MemoryStream sink = new();

        // Act
        FetchExchange exchange = await sender.SendAsync(
            new FetchRequest(new Uri(server.Origin, First), [], Sink: sink, AcceptHeaders: r => r.Content.Headers.ContentType?.MediaType == Mpeg),
            (_, _) => Task.FromResult(true),
            (_, _) => Task.CompletedTask,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("headers_refused", exchange.Failure);
        Assert.Equal(HttpStatusCode.OK, exchange.Status);
        Assert.Equal(PlainText, exchange.ContentType);
        Assert.Equal(0, sink.Length);
    }

    /// <summary>A header check that accepts the answer lets the body reach the sink whole.</summary>
    [Fact]
    public async Task SendAsync_HeaderCheckAccepts_SinkReceivesTheWholeBodyAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        ClipAnswer clip = ClipAnswer.Clip();
        server.Script(First, clip);
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: clip.Body!.Length);
        using MemoryStream sink = new();

        // Act
        FetchExchange exchange = await sender.SendAsync(
            new FetchRequest(new Uri(server.Origin, First), [], Sink: sink, AcceptHeaders: r => r.Content.Headers.ContentType?.MediaType == Mpeg),
            (_, _) => Task.FromResult(true),
            (_, _) => Task.CompletedTask,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(exchange.Failure);
        Assert.Equal(clip.Body, sink.ToArray());
    }

    /// <summary>A 404 answer is not checked: the header check is not called and the answer flows as for a call without a check.</summary>
    [Fact]
    public async Task SendAsync_NotFoundWithHeaderCheck_DoesNotCallTheCheckAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        server.Script(First, ClipAnswer.Status((int)HttpStatusCode.NotFound));
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: 1024);
        int checks = 0;

        // Act
        FetchExchange exchange = await sender.SendAsync(
            new FetchRequest(
                new Uri(server.Origin, First),
                [],
                AcceptHeaders: _ =>
                {
                    checks++;
                    return false;
                }),
            (_, _) => Task.FromResult(true),
            (_, _) => Task.CompletedTask,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, checks);
        Assert.Null(exchange.Failure);
        Assert.Equal(HttpStatusCode.NotFound, exchange.Status);
    }

    /// <summary>The hop predicate gets the URI that the redirect leaves as its first argument and the redirect target as its second, on every hop.</summary>
    [Fact]
    public async Task SendAsync_TwoHops_PredicateSeesTheHopBeingLeftAsync()
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        server.Script(First, ClipAnswer.Redirect(new Uri(server.LocalhostOrigin, Second).ToString()));
        server.Script(Second, ClipAnswer.Redirect(Third));
        server.Script(Third, ClipAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: 1024);
        List<(Uri From, Uri To)> seen = [];
        bool Predicate(Uri from, Uri to)
        {
            seen.Add((from, to));
            return true;
        }

        // Act
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.Origin, First), [], Predicate), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(exchange.Failure);
        Assert.Equal([new Uri(server.Origin, First), new Uri(server.LocalhostOrigin, Second)], seen.Select(s => s.From));
        Assert.Equal([new Uri(server.LocalhostOrigin, Second), new Uri(server.LocalhostOrigin, Third)], seen.Select(s => s.To));
    }

    /// <summary>
    /// With a sink and a cap of 100 bytes: a stated <c>Content-Length</c> of 101 is refused before the body, nothing in the sink; a
    /// body of 101 bytes without a stated length is cut at the 101st byte, the sink holding the first 100; a body of 100 is read whole.
    /// </summary>
    /// <param name="bodyBytes">The body length.</param>
    /// <param name="chunked">Whether the body is sent without <c>Content-Length</c>.</param>
    /// <param name="expectedFailure">The failure, or null when the body is read.</param>
    /// <param name="expectedSinkBytes">The bytes in the sink.</param>
    [Theory]
    [InlineData(101, false, "body_too_large", 0)]
    [InlineData(101, true, "body_too_large", 100)]
    [InlineData(100, true, null, 100)]
    public async Task SendAsync_SinkBodyOverTheCap_IsRefusedAsync(int bodyBytes, bool chunked, string? expectedFailure, int expectedSinkBytes)
    {
        // Arrange
        FakeTimeProvider time = new(s_start);
        using FakeClipServer server = await FakeClipServer.StartAsync(time, TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        server.Script(First, new ClipAnswer(Body: new byte[bodyBytes], Chunked: chunked));
        EtiquetteSender sender = Sender(services, time, maxBodyBytes: 100);
        using MemoryStream sink = new();

        // Act
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.Origin, First), [], Sink: sink), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(expectedFailure, exchange.Failure);
        Assert.Equal(expectedSinkBytes, sink.Length);
    }

    /// <summary>
    /// A transport that throws gives the failure the exception's name and its kind: any cancellation that no token of the caller asked
    /// for is a timeout, an HTTP or I/O error is a transport failure.
    /// </summary>
    /// <param name="failure">The name of the exception that the handler throws.</param>
    /// <param name="kind">The expected kind.</param>
    [Theory]
    [InlineData(nameof(DerivedCancellation), FetchFailureKind.Timeout)]
    [InlineData(nameof(OperationCanceledException), FetchFailureKind.Timeout)]
    [InlineData(nameof(TaskCanceledException), FetchFailureKind.Timeout)]
    [InlineData(nameof(HttpRequestException), FetchFailureKind.Transport)]
    [InlineData(nameof(IOException), FetchFailureKind.Transport)]
    public async Task SendAsync_ThrowingTransport_NamesTheKindOfTheFailureAsync(string failure, FetchFailureKind kind)
    {
        // Arrange
        Exception fault = failure switch
        {
            nameof(DerivedCancellation) => new DerivedCancellation(),
            nameof(OperationCanceledException) => new OperationCanceledException(),
            nameof(TaskCanceledException) => new TaskCanceledException(),
            nameof(HttpRequestException) => new HttpRequestException(),
            _ => new IOException(),
        };
        using ProgrammeRig.ThrowingHandler handler = new(fault);
        using HttpClient http = new(handler);
        using TrackingTimeProvider time = new(s_start);
        EtiquetteSender sender = new(http, time, Agent, 5, 1024, s_timeout);

        // Act
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri("https://host.example/a"), []), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(failure, exchange.Failure);
        Assert.Equal(kind, exchange.FailureKind);
    }

    /// <summary>A failure that a rule of the sender or of the caller's header check gives is of the rule kind; an answer has no kind.</summary>
    /// <param name="redirectLimit">The redirect limit.</param>
    /// <param name="maxBodyBytes">The size cap.</param>
    /// <param name="acceptHeaders">What the header check answers.</param>
    /// <param name="failure">The failure, or null when the body arrives.</param>
    /// <param name="kind">The expected kind, or null.</param>
    [Theory]
    [InlineData(0, 1024, true, "redirect_limit", FetchFailureKind.Rule)]
    [InlineData(5, 1, true, "body_too_large", FetchFailureKind.Rule)]
    [InlineData(5, 1024, false, "headers_refused", FetchFailureKind.Rule)]
    [InlineData(5, 1024, true, null, null)]
    public async Task SendAsync_RuleRefusal_IsOfTheRuleKindAsync(int redirectLimit, int maxBodyBytes, bool acceptHeaders, string? failure, FetchFailureKind? kind)
    {
        // Arrange
        using FakeFeedServer server = await FakeFeedServer.StartAsync(TestContext.Current.CancellationToken);
        using ServiceProvider services = Services(server);
        using TrackingTimeProvider time = new(s_start);
        server.Script(First, FeedAnswer.Redirect(Second));
        server.Script(Second, FeedAnswer.Text(Body));
        EtiquetteSender sender = Sender(services, time, redirectLimit, maxBodyBytes);

        // Act
        FetchExchange exchange = await sender.SendAsync(new FetchRequest(new Uri(server.BaseUrl, First), [], AcceptHeaders: _ => acceptHeaders), (_, _) => Task.FromResult(true), (_, _) => Task.CompletedTask, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(failure, exchange.Failure);
        Assert.Equal(kind, exchange.FailureKind);
    }

    /// <summary>A failed exchange that a caller creates is of the rule kind.</summary>
    [Fact]
    public void Fail_AnyCode_IsOfTheRuleKind()
    {
        // Arrange
        const string Code = "host_held";

        // Act
        FetchExchange exchange = FetchExchange.Fail(Code);

        // Assert
        Assert.Equal(FetchFailureKind.Rule, exchange.FailureKind);
        Assert.Equal(Code, exchange.Failure);
    }

    private static ServiceProvider Services(FakeClipServer server)
    {
        ServiceCollection services = new();
        DirectorApp.AddFeedClient(services);
        server.PinClipClient(services, FetchEtiquette.HttpClientName);
        return services.BuildServiceProvider();
    }

    private static EtiquetteSender Sender(ServiceProvider services, TimeProvider time, int maxBodyBytes) =>
        new(services.GetRequiredService<IHttpClientFactory>().CreateClient(FetchEtiquette.HttpClientName), time, Agent, 5, maxBodyBytes, s_timeout);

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
