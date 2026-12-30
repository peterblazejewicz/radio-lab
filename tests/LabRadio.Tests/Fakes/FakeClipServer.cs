// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using LabRadio.Pairs.Import;
using LabRadio.Pairs.Import.Fetch;
using LabRadio.Shared.Fetch;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace LabRadio.Tests.Fakes;

/// <summary>One scripted answer of the fake clip server.</summary>
/// <param name="Code">The HTTP status code.</param>
/// <param name="Body">The body bytes, or null for none.</param>
/// <param name="ContentType">The <c>Content-Type</c> of a body.</param>
/// <param name="ContentLength">The <c>Content-Length</c> sent; null sends the body length, or no length when <paramref name="Chunked"/>.</param>
/// <param name="Chunked">Whether the body is sent without <c>Content-Length</c>.</param>
/// <param name="RetryAfter">The <c>Retry-After</c> header, or null.</param>
/// <param name="Location">The <c>Location</c> header, or null.</param>
/// <param name="Abort">Whether the connection is closed with no response.</param>
/// <param name="Hold">A task the answer waits for before it is sent, or null.</param>
/// <param name="HoldBody">A task the answer waits for after its headers are sent and before its body, or null.</param>
/// <param name="BodyBeforeHold">The bytes of the body sent before the answer waits for <paramref name="HoldBody"/>.</param>
/// <param name="ETag">The <c>ETag</c> header, or null.</param>
/// <param name="LastModified">The <c>Last-Modified</c> header, or null.</param>
internal sealed record ClipAnswer(
    int Code = 200,
    byte[]? Body = null,
    string ContentType = ClipAnswer.Mpeg,
    long? ContentLength = null,
    bool Chunked = false,
    string? RetryAfter = null,
    string? Location = null,
    bool Abort = false,
    Task? Hold = null,
    Task? HoldBody = null,
    int BodyBeforeHold = 0,
    string? ETag = null,
    string? LastModified = null)
{
    /// <summary>The content type of a clip.</summary>
    public const string Mpeg = "audio/mpeg";

    /// <summary>A clip body: a generated test clip.</summary>
    /// <returns>The answer.</returns>
    public static ClipAnswer Clip() => new(Body: TestClips.Build(1, 32000, 1600));

    /// <summary>A byte body, for an enclosure.</summary>
    /// <param name="body">The body bytes.</param>
    /// <param name="contentType">The <c>Content-Type</c>.</param>
    /// <returns>The answer.</returns>
    public static ClipAnswer Bytes(byte[] body, string contentType = Mpeg) => new(Body: body, ContentType: contentType);

    /// <summary>A plain-text body, for robots.txt.</summary>
    /// <param name="text">The body text (UTF-8).</param>
    /// <returns>The answer.</returns>
    public static ClipAnswer Text(string text) => new(Body: Encoding.UTF8.GetBytes(text), ContentType: "text/plain");

    /// <summary>A status with no body.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The answer.</returns>
    public static ClipAnswer Status(int status) => new(status);

    /// <summary>A redirect.</summary>
    /// <param name="location">The target.</param>
    /// <returns>The answer.</returns>
    public static ClipAnswer Redirect(string location) => new((int)HttpStatusCode.Found, Location: location);
}

/// <summary>One request that reached the fake clip server.</summary>
/// <param name="Scheme">The scheme of the listener.</param>
/// <param name="Host">The <c>Host</c> header.</param>
/// <param name="Path">The path and query.</param>
/// <param name="Headers">The request headers, names in lower case.</param>
/// <param name="Start">The fake-clock time at which it arrived.</param>
internal sealed record ClipRequest(string Scheme, string Host, string Path, IReadOnlyDictionary<string, string> Headers, DateTimeOffset Start)
{
    /// <summary>Gets the fake-clock time at which its answer ended; null while open or when the client gave up.</summary>
    public DateTimeOffset? End { get; set; }

    /// <summary>A header value, or null when absent.</summary>
    /// <param name="name">The header name, lower case.</param>
    /// <returns>The value.</returns>
    public string? Header(string name) => this.Headers.GetValueOrDefault(name);
}

/// <summary>
/// A clip server on loopback Kestrel over HTTPS with a self-signed certificate made in the test, plus one plain HTTP listener. By
/// default it serves a robots.txt with <c>Crawl-delay: 8</c> and a generated clip as <c>audio/mpeg</c> at
/// <c>/audio/download/&lt;audio_id&gt;</c>; scripted answers per path give statuses, content types, lengths, <c>Retry-After</c>,
/// redirects, holds and aborts. It records every request with its fake-clock start and end and the most requests in flight.
/// </summary>
internal sealed class FakeClipServer : IDisposable
{
    /// <summary>The path of robots.txt.</summary>
    public const string RobotsPath = RobotsPolicy.RobotsPath;

    /// <summary>The path of a clip without its audio id.</summary>
    public const string ClipPathPrefix = ClipFetchPolicy.ClipPath;

    /// <summary>The default robots.txt: everything allowed, a crawl delay of 8 s.</summary>
    public const string DefaultRobots = "User-agent: *\nCrawl-delay: 8\nAllow: /\n";

    /// <summary>A robots.txt that allows everything and sets no crawl delay.</summary>
    public const string RobotsWithoutDelay = "User-agent: *\nAllow: /\n";

    /// <summary>The generated MP3 frames of the default answer of an enclosure path.</summary>
    public const int DefaultEnclosureFrames = 40;

    private readonly WebApplication _app;
    private readonly X509Certificate2 _certificate;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<ClipAnswer>> _scripts = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<ClipRequest> _requests = new();
    private readonly SemaphoreSlim _signal = new(0);
    private int _inFlight;
    private int _maxInFlight;

    private FakeClipServer(WebApplication app, X509Certificate2 certificate, TimeProvider time, Uri origin, Uri httpOrigin)
    {
        this._app = app;
        this._certificate = certificate;
        this._time = time;
        this.Origin = origin;
        this.HttpOrigin = httpOrigin;
    }

    /// <summary>Gets the HTTPS origin, <c>https://127.0.0.1:port</c>, with no path: the clip host of the import.</summary>
    public Uri Origin { get; }

    /// <summary>Gets the plain HTTP origin of the second listener.</summary>
    public Uri HttpOrigin { get; }

    /// <summary>Gets the HTTPS origin by the name <c>localhost</c>: the same listener as a second host, which the certificate also names.</summary>
    public Uri LocalhostOrigin => new UriBuilder(this.Origin) { Host = "localhost" }.Uri;

    /// <summary>Gets or sets the robots.txt that the server answers when no answer is scripted for it.</summary>
    public string Robots { get; set; } = DefaultRobots;

    /// <summary>
    /// Gets or sets the path prefix of the enclosures: an unscripted path under it gives a generated MP3 as <c>audio/mpeg</c>. Null for
    /// none.
    /// </summary>
    public string? EnclosurePathPrefix { get; set; }

    /// <summary>Gets the requests in arrival order.</summary>
    public IReadOnlyList<ClipRequest> Requests => [.. this._requests];

    /// <summary>Gets the most requests that were in flight at the same time.</summary>
    public int MaxInFlight => Volatile.Read(ref this._maxInFlight);

    /// <summary>Starts a server on two free loopback ports.</summary>
    /// <param name="time">The fake clock of the recorded request times.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The started server.</returns>
    public static async Task<FakeClipServer> StartAsync(TimeProvider time, CancellationToken cancellationToken)
    {
        X509Certificate2 certificate = FakeFeedServer.CreateCertificate();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(FakeFeedServer.HttpsOptions(certificate)));
            kestrel.Listen(IPAddress.Loopback, 0);
        });
        WebApplication app = builder.Build();
        FakeClipServer? server = null;
        app.Run(context => server!.AnswerAsync(context));
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses;
        Uri https = new(addresses.Single(a => a.StartsWith("https://", StringComparison.Ordinal)).TrimEnd('/'));
        Uri http = new(addresses.Single(a => a.StartsWith("http://", StringComparison.Ordinal)).TrimEnd('/'));
        server = new FakeClipServer(app, certificate, time, https, http);
        return server;
    }

    /// <summary>The path of the clip of an audio id.</summary>
    /// <param name="audioId">The audio id.</param>
    /// <returns>The path.</returns>
    public static string ClipPath(long audioId) => ClipPathPrefix + audioId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The URL of an enclosure on the <c>localhost</c> origin, under <see cref="EnclosurePathPrefix"/>.</summary>
    /// <param name="name">The last path segment.</param>
    /// <returns>The absolute URL.</returns>
    public Uri EnclosureUrl(string name) => new(this.LocalhostOrigin, this.EnclosurePathPrefix + name);

    /// <summary>Pins a named client, by default the import's, to this server's certificate, on the primary handler that production configures.</summary>
    /// <param name="services">The services that hold the client registration.</param>
    /// <param name="clientName">The name of the client.</param>
    public void PinClipClient(IServiceCollection services, string clientName = ImportApp.HttpClientName)
    {
        string thumbprint = this._certificate.GetCertHashString(HashAlgorithmName.SHA256);
        services.AddHttpClient(clientName).ConfigurePrimaryHttpMessageHandler((handler, _) =>
            ((SocketsHttpHandler)handler).SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), thumbprint, StringComparison.Ordinal));
    }

    /// <summary>
    /// Pins a named client to this server's certificate under any name and sends the connections of it to this server, whatever host
    /// the URL names: port 80 to the plain HTTP listener, any other port to the HTTPS listener. So a URL on the default HTTPS port of
    /// a routed host reaches this server with no DNS lookup, and the request keeps its <c>Host</c> header.
    /// </summary>
    /// <param name="services">The services that hold the client registration.</param>
    /// <param name="clientName">The name of the client.</param>
    /// <param name="hosts">The hosts whose connections go to this server; null for every host. Any other host is connected as usual.</param>
    public void RouteClipClient(IServiceCollection services, string clientName, IReadOnlySet<string>? hosts = null)
    {
        const int HttpPort = 80;
        this.PinClipClient(services, clientName);
        int https = this.Origin.Port;
        int http = this.HttpOrigin.Port;
        services.AddHttpClient(clientName).ConfigurePrimaryHttpMessageHandler((handler, _) =>
            ((SocketsHttpHandler)handler).ConnectCallback = async (context, cancellationToken) =>
            {
                Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    if (hosts?.Contains(context.DnsEndPoint.Host) != false)
                    {
                        await socket.ConnectAsync(IPAddress.Loopback, context.DnsEndPoint.Port == HttpPort ? http : https, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
                    }

                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            });
    }

    /// <summary>Queues answers for a path, one per request; an empty queue gives the default answer.</summary>
    /// <param name="path">The path, for every host; or a host and a path, for that host only and before the answers of the path. The host has its port when that is not the default one of the scheme.</param>
    /// <param name="answers">The answers.</param>
    public void Script(string path, params ClipAnswer[] answers)
    {
        ConcurrentQueue<ClipAnswer> queue = this._scripts.GetOrAdd(path, _ => new ConcurrentQueue<ClipAnswer>());
        foreach (ClipAnswer answer in answers)
        {
            queue.Enqueue(answer);
        }
    }

    /// <summary>The requests to one path.</summary>
    /// <param name="path">The path, on any host; or a host and a path. The host has its port when that is not the default one of the scheme.</param>
    /// <returns>The requests in arrival order.</returns>
    public IReadOnlyList<ClipRequest> RequestsTo(string path) => [.. this._requests.Where(r => r.Path == path || r.Host + r.Path == path)];

    /// <summary>Waits until the given number of requests has arrived.</summary>
    /// <param name="count">The number of requests.</param>
    /// <returns>A task that completes when they have arrived.</returns>
    public async Task WaitForRequestsAsync(int count)
    {
        while (this._requests.Count < count)
        {
            await this._signal.WaitAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        this._app.StopAsync().GetAwaiter().GetResult();
        this._app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        this._certificate.Dispose();
        this._signal.Dispose();
    }

    private ClipAnswer Next(string host, string path)
    {
        if ((this._scripts.TryGetValue(host + path, out ConcurrentQueue<ClipAnswer>? queue) && queue.TryDequeue(out ClipAnswer? answer))
            || (this._scripts.TryGetValue(path, out queue) && queue.TryDequeue(out answer)))
        {
            return answer;
        }

        if (path == RobotsPath)
        {
            return ClipAnswer.Text(this.Robots);
        }

        if (this.EnclosurePathPrefix is { } prefix && path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return ClipAnswer.Bytes(GeneratedMp3.Build(DefaultEnclosureFrames));
        }

        return path.StartsWith(ClipPathPrefix, StringComparison.Ordinal) ? ClipAnswer.Clip() : ClipAnswer.Status((int)HttpStatusCode.NotFound);
    }

    private async Task AnswerAsync(HttpContext context)
    {
        int inFlight = Interlocked.Increment(ref this._inFlight);
        int max;
        do
        {
            max = Volatile.Read(ref this._maxInFlight);
        }
        while (inFlight > max && Interlocked.CompareExchange(ref this._maxInFlight, inFlight, max) != max);

        ClipRequest? request = null;
        try
        {
            string path = context.Request.Path + context.Request.QueryString;
            Dictionary<string, string> headers = context.Request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString(), StringComparer.Ordinal);
            string host = context.Request.Host.Value ?? string.Empty;
            request = new ClipRequest(context.Request.Scheme, host, path, headers, this._time.GetUtcNow());
            this._requests.Enqueue(request);
            this._signal.Release();
            ClipAnswer answer = this.Next(host, context.Request.Path);
            if (answer.Hold is { } hold)
            {
                await hold.WaitAsync(context.RequestAborted).ConfigureAwait(false);
            }

            if (answer.Abort)
            {
                context.Features.GetRequiredFeature<IHttpRequestLifetimeFeature>().Abort();
                return;
            }

            context.Response.StatusCode = answer.Code;
            if (answer.RetryAfter is not null)
            {
                context.Response.Headers.RetryAfter = answer.RetryAfter;
            }

            if (answer.Location is not null)
            {
                context.Response.Headers.Location = answer.Location;
            }

            if (answer.ETag is not null)
            {
                context.Response.Headers.ETag = answer.ETag;
            }

            if (answer.LastModified is not null)
            {
                context.Response.Headers.LastModified = answer.LastModified;
            }

            if (answer.Body is { } body)
            {
                context.Response.ContentType = answer.ContentType;
                if (!answer.Chunked)
                {
                    context.Response.ContentLength = answer.ContentLength ?? body.Length;
                }

                int sent = 0;
                if (answer.HoldBody is { } holdBody)
                {
                    sent = answer.BodyBeforeHold;
                    await context.Response.StartAsync(context.RequestAborted).ConfigureAwait(false);
                    await context.Response.Body.WriteAsync(body.AsMemory(0, sent), context.RequestAborted).ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
                    await holdBody.WaitAsync(context.RequestAborted).ConfigureAwait(false);
                }

                await context.Response.Body.WriteAsync(body.AsMemory(sent), context.RequestAborted).ConfigureAwait(false);
            }

            await context.Response.CompleteAsync().ConfigureAwait(false);
            request.End = this._time.GetUtcNow();
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidOperationException)
        {
            // The client gave up, or a scripted length did not match the body.
        }
        finally
        {
            Interlocked.Decrement(ref this._inFlight);
        }
    }
}
