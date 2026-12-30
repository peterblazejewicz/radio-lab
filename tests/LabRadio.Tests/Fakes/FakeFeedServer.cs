// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using LabRadio.Director.Host.Source;
using LabRadio.Shared.Fetch;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace LabRadio.Tests.Fakes;

/// <summary>One scripted answer of the fake feed server.</summary>
/// <param name="Code">The HTTP status code.</param>
/// <param name="Body">The body bytes before compression, or null for none.</param>
/// <param name="Gzip">Whether the body is sent gzip-compressed with <c>Content-Encoding: gzip</c>.</param>
/// <param name="ETag">The <c>ETag</c> header, or null.</param>
/// <param name="LastModified">The <c>Last-Modified</c> header, or null.</param>
/// <param name="RetryAfter">The <c>Retry-After</c> header, or null.</param>
/// <param name="Location">The <c>Location</c> header, or null.</param>
/// <param name="Abort">Whether the connection is closed with no response.</param>
/// <param name="Hold">A task the answer waits for before it is sent, or null.</param>
/// <param name="HoldBody">A task the answer waits for after its headers are sent and before its body, or null.</param>
/// <param name="ContentType">The <c>Content-Type</c> of a body.</param>
internal sealed record FeedAnswer(
    int Code = 200,
    byte[]? Body = null,
    bool Gzip = false,
    string? ETag = null,
    string? LastModified = null,
    string? RetryAfter = null,
    string? Location = null,
    bool Abort = false,
    Task? Hold = null,
    Task? HoldBody = null,
    string ContentType = FakeFeedServer.HtmlContentType)
{
    /// <summary>The fixture feed as text/html.</summary>
    /// <returns>The answer.</returns>
    public static FeedAnswer Feed() => new(Body: FakeFeedServer.Fixture());

    /// <summary>A body given as text.</summary>
    /// <param name="text">The body text (UTF-8).</param>
    /// <returns>The answer.</returns>
    public static FeedAnswer Text(string text) => new(Body: Encoding.UTF8.GetBytes(text));

    /// <summary>A status with no body.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The answer.</returns>
    public static FeedAnswer Status(int status) => new(status);

    /// <summary>A redirect.</summary>
    /// <param name="location">The target.</param>
    /// <returns>The answer.</returns>
    public static FeedAnswer Redirect(string location) => new((int)HttpStatusCode.Found, Location: location);
}

/// <summary>One request that reached the fake feed server.</summary>
/// <param name="Scheme">The scheme of the listener (<c>https</c> or <c>http</c>).</param>
/// <param name="Host">The <c>Host</c> header.</param>
/// <param name="Path">The path and query.</param>
/// <param name="Headers">The request headers, names in lower case.</param>
internal sealed record FeedRequest(string Scheme, string Host, string Path, IReadOnlyDictionary<string, string> Headers)
{
    /// <summary>A header value, or null when absent.</summary>
    /// <param name="name">The header name, lower case.</param>
    /// <returns>The value.</returns>
    public string? Header(string name) => this.Headers.GetValueOrDefault(name);
}

/// <summary>
/// A feed server on loopback Kestrel over HTTPS with a self-signed certificate made in the test, plus one plain HTTP listener.
/// By default it serves the RSS 1.0 fixture as <c>text/html</c> at <c>/rss</c>, the two RSS 2.0 fixtures as <c>application/xml</c>
/// at their own paths, and an allow-all <c>robots.txt</c>;
/// scripted answers per path give statuses, <c>Retry-After</c>, validators, redirects, gzip, holds and aborts. It records every
/// request with its headers and the most requests in flight at once.
/// </summary>
internal sealed class FakeFeedServer : IDisposable
{
    /// <summary>The path of the feed.</summary>
    public const string FeedPath = "/rss";

    /// <summary>The path of the nippon.com-shaped RSS 2.0 feed.</summary>
    public const string NipponPath = "/nippon.xml";

    /// <summary>The path of the podcast-shaped RSS 2.0 feed.</summary>
    public const string PodcastPath = "/podcast.xml";

    /// <summary>The file name of the RSS 1.0 fixture.</summary>
    public const string RdfFixture = "feed.rdf";

    /// <summary>The file name of the nippon.com-shaped RSS 2.0 fixture.</summary>
    public const string NipponFixture = "nippon.xml";

    /// <summary>The file name of the podcast-shaped RSS 2.0 fixture.</summary>
    public const string PodcastFixture = "podcast.xml";

    /// <summary>The <c>Content-Type</c> of an answer unless the answer names another.</summary>
    public const string HtmlContentType = "text/html; charset=utf-8";

    /// <summary>The path of robots.txt.</summary>
    public const string RobotsPath = RobotsPolicy.RobotsPath;

    /// <summary>The default robots.txt: everything allowed.</summary>
    public const string AllowAll = "User-agent: *\nAllow: /\n";

    /// <summary>The <c>Content-Type</c> of the default RSS 2.0 answers.</summary>
    private const string XmlContentType = "application/xml";

    private readonly WebApplication _app;
    private readonly X509Certificate2 _certificate;
    private readonly ConcurrentDictionary<string, ConcurrentQueue<FeedAnswer>> _scripts = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<FeedRequest> _requests = new();
    private readonly SemaphoreSlim _signal = new(0);
    private int _inFlight;
    private int _maxInFlight;

    private FakeFeedServer(WebApplication app, X509Certificate2 certificate, Uri baseUrl, Uri httpBaseUrl)
    {
        this._app = app;
        this._certificate = certificate;
        this.BaseUrl = baseUrl;
        this.HttpBaseUrl = httpBaseUrl;
    }

    /// <summary>Gets the HTTPS base URL (<c>https://127.0.0.1:port/</c>).</summary>
    public Uri BaseUrl { get; }

    /// <summary>Gets the plain HTTP base URL of the second listener.</summary>
    public Uri HttpBaseUrl { get; }

    /// <summary>Gets the feed URL.</summary>
    public Uri FeedUrl => new(this.BaseUrl, FeedPath);

    /// <summary>Gets the SHA-256 thumbprint of the server certificate.</summary>
    public string Thumbprint => this._certificate.GetCertHashString(HashAlgorithmName.SHA256);

    /// <summary>Gets the requests in arrival order.</summary>
    public IReadOnlyList<FeedRequest> Requests => [.. this._requests];

    /// <summary>Gets the most requests that were in flight at the same time.</summary>
    public int MaxInFlight => Volatile.Read(ref this._maxInFlight);

    /// <summary>Starts a server on two free loopback ports.</summary>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The started server.</returns>
    public static async Task<FakeFeedServer> StartAsync(CancellationToken cancellationToken)
    {
        X509Certificate2 certificate = CreateCertificate();
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(HttpsOptions(certificate)));
            kestrel.Listen(IPAddress.Loopback, 0);
        });
        WebApplication app = builder.Build();
        FakeFeedServer? server = null;
        app.Run(context => server!.AnswerAsync(context));
        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        ICollection<string> addresses = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses;
        Uri https = new(addresses.Single(a => a.StartsWith("https://", StringComparison.Ordinal)).TrimEnd('/') + "/");
        Uri http = new(addresses.Single(a => a.StartsWith("http://", StringComparison.Ordinal)).TrimEnd('/') + "/");
        server = new FakeFeedServer(app, certificate, https, http);
        return server;
    }

    /// <summary>The bytes of the RSS 1.0 fixture feed <c>Fixtures/feeds/feed.rdf</c>.</summary>
    /// <returns>The bytes.</returns>
    public static byte[] Fixture() => Fixture(RdfFixture);

    /// <summary>The bytes of a fixture feed in <c>Fixtures/feeds/</c>.</summary>
    /// <param name="fileName">The file name, for example <see cref="NipponFixture"/>.</param>
    /// <returns>The bytes.</returns>
    public static byte[] Fixture(string fileName) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "feeds", fileName));

    /// <summary>
    /// Pins the named feed client to this server's certificate: sets only <c>SslOptions.RemoteCertificateValidationCallback</c> of
    /// the primary handler that production configures.
    /// </summary>
    /// <param name="services">The services that hold the feed client registration.</param>
    public void PinFeedClient(IServiceCollection services)
    {
        string thumbprint = this.Thumbprint;
        services.AddHttpClient(FetchEtiquette.HttpClientName).ConfigurePrimaryHttpMessageHandler((handler, _) =>
            ((SocketsHttpHandler)handler).SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), thumbprint, StringComparison.Ordinal));
    }

    /// <summary>
    /// Sends every connection of the named feed client to this server's HTTPS listener, whatever host and port the URL names, so each
    /// feed of a feed list keeps its own host name (its own provider and state file) and still reaches this server; the request keeps
    /// its <c>Host</c> header. Use it with <see cref="PinFeedClient"/>, which accepts this server's certificate under any name.
    /// </summary>
    /// <param name="services">The services that hold the feed client registration.</param>
    public void RouteFeedClient(IServiceCollection services)
    {
        int port = this.BaseUrl.Port;
        services.AddHttpClient(FetchEtiquette.HttpClientName).ConfigurePrimaryHttpMessageHandler((handler, _) =>
            ((SocketsHttpHandler)handler).ConnectCallback = async (_, cancellationToken) =>
            {
                Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(IPAddress.Loopback, port, cancellationToken).ConfigureAwait(false);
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
    /// <param name="path">The path, for example <see cref="FeedPath"/>, for every host; or a host and a path, for that host only and before the answers of the path. The host has its port when that is not the default one of the scheme.</param>
    /// <param name="answers">The answers.</param>
    public void Script(string path, params FeedAnswer[] answers)
    {
        ConcurrentQueue<FeedAnswer> queue = this._scripts.GetOrAdd(path, _ => new ConcurrentQueue<FeedAnswer>());
        foreach (FeedAnswer answer in answers)
        {
            queue.Enqueue(answer);
        }
    }

    /// <summary>The requests to one path.</summary>
    /// <param name="path">The path, on any host; or a host and a path. The host has its port when that is not the default one of the scheme.</param>
    /// <returns>The requests in arrival order.</returns>
    public IReadOnlyList<FeedRequest> RequestsTo(string path) => [.. this._requests.Where(r => r.Path == path || r.Host + r.Path == path)];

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

    /// <summary>
    /// The HTTPS options of a fake server. Its limit for a TLS handshake runs on real time and is 10 s by default, which a busy machine
    /// can exceed; one day is longer than any test run. An infinite limit is no choice: Kestrel then fails every handshake.
    /// </summary>
    /// <param name="certificate">The server certificate.</param>
    /// <returns>The options.</returns>
    internal static HttpsConnectionAdapterOptions HttpsOptions(X509Certificate2 certificate) =>
        new() { ServerCertificate = certificate, HandshakeTimeout = TimeSpan.FromDays(1) };

    /// <summary>Makes a self-signed loopback server certificate with a usable key.</summary>
    /// <returns>The certificate.</returns>
    internal static X509Certificate2 CreateCertificate()
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=feed.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        SubjectAlternativeNameBuilder names = new();
        names.AddIpAddress(IPAddress.Loopback);
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        using X509Certificate2 ephemeral = request.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));

        // An ephemeral key fails the TLS handshake on Windows (Schannel); a PFX round trip gives a usable key.
        return X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), password: null);
    }

    private static byte[] Gzip(byte[] body)
    {
        using MemoryStream output = new();
        using (GZipStream gzip = new(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(body);
        }

        return output.ToArray();
    }

    private FeedAnswer Next(string host, string path)
    {
        if ((this._scripts.TryGetValue(host + path, out ConcurrentQueue<FeedAnswer>? queue) && queue.TryDequeue(out FeedAnswer? answer))
            || (this._scripts.TryGetValue(path, out queue) && queue.TryDequeue(out answer)))
        {
            return answer;
        }

        return path switch
        {
            FeedPath => FeedAnswer.Feed(),
            NipponPath => new FeedAnswer(Body: Fixture(NipponFixture), ContentType: XmlContentType),
            PodcastPath => new FeedAnswer(Body: Fixture(PodcastFixture), ContentType: XmlContentType),
            RobotsPath => FeedAnswer.Text(AllowAll),
            _ => FeedAnswer.Status((int)HttpStatusCode.NotFound),
        };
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

        try
        {
            string path = context.Request.Path + context.Request.QueryString;
            Dictionary<string, string> headers = context.Request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString(), StringComparer.Ordinal);
            string host = context.Request.Host.Value ?? string.Empty;
            this._requests.Enqueue(new FeedRequest(context.Request.Scheme, host, path, headers));
            this._signal.Release();
            FeedAnswer answer = this.Next(host, context.Request.Path);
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
            if (answer.ETag is not null)
            {
                context.Response.Headers.ETag = answer.ETag;
            }

            if (answer.LastModified is not null)
            {
                context.Response.Headers.LastModified = answer.LastModified;
            }

            if (answer.RetryAfter is not null)
            {
                context.Response.Headers.RetryAfter = answer.RetryAfter;
            }

            if (answer.Location is not null)
            {
                context.Response.Headers.Location = answer.Location;
            }

            if (answer.Body is { } body)
            {
                byte[] bytes = answer.Gzip ? Gzip(body) : body;
                context.Response.ContentType = answer.ContentType;
                if (answer.Gzip)
                {
                    context.Response.Headers.ContentEncoding = "gzip";
                }

                context.Response.ContentLength = bytes.Length;
                if (answer.HoldBody is { } holdBody)
                {
                    await context.Response.StartAsync(context.RequestAborted).ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
                    await holdBody.WaitAsync(context.RequestAborted).ConfigureAwait(false);
                }

                await context.Response.Body.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The client gave up.
        }
        finally
        {
            Interlocked.Decrement(ref this._inFlight);
        }
    }
}
