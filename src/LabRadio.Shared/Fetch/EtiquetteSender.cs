// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace LabRadio.Shared.Fetch;

/// <summary>One GET of <see cref="EtiquetteSender"/>: its URL and headers, and how its redirects and its body are handled.</summary>
/// <param name="Url">The URL.</param>
/// <param name="Headers">Further request headers, sent on every request.</param>
/// <param name="HopAllowed">Decides whether a redirect from the first URI to the second is followed; null keeps every hop on the host of the URI it leaves.</param>
/// <param name="Sink">Receives the body bytes in place of the exchange; null keeps the body in the exchange. A sink write failure is reported as the transport failure, and the caller discards the sink on any failure.</param>
/// <param name="AcceptHeaders">Runs on the headers of a 2xx answer before its body; false ends the exchange with no body read.</param>
public sealed record FetchRequest(
    Uri Url,
    IEnumerable<KeyValuePair<string, string>> Headers,
    Func<Uri, Uri, bool>? HopAllowed = null,
    Stream? Sink = null,
    Func<HttpResponseMessage, bool>? AcceptHeaders = null);

/// <summary>
/// Sends one GET under the fetch etiquette and follows redirects by hand: a redirect over the limit, to a non-<c>https</c> URL or to a
/// host that the hop rule refuses (by default any other host) is a failure; the body of any 2xx is read under the size cap, into the
/// exchange or into a sink, after an optional check of its headers. Each request, its headers and its body, ends at the request timeout
/// on the time provider. A hook runs before every request with the URI about to be sent, each redirect hop included; it may wait, count
/// or refuse. A second hook runs after every request that was sent, with its URL and the status of its answer, or null when none arrived.
/// </summary>
/// <param name="http">The client; it follows no redirect itself.</param>
/// <param name="time">The clock of the request timeout and of a <c>Retry-After</c> date.</param>
/// <param name="userAgent">The User-Agent of every request.</param>
/// <param name="redirectLimit">The most redirects followed.</param>
/// <param name="maxBodyBytes">The most bytes of a body, counted after any decompression.</param>
/// <param name="requestTimeout">The time limit of each request.</param>
public sealed class EtiquetteSender(HttpClient http, TimeProvider time, string userAgent, int redirectLimit, int maxBodyBytes, TimeSpan requestTimeout)
{
    /// <summary>The failure of a redirect over the redirect limit.</summary>
    public const string RedirectLimitFailure = "redirect_limit";

    /// <summary>The failure of a redirect that is not followed: no location, not <c>https</c>, or a hop the rule refuses.</summary>
    public const string RedirectRefusedFailure = "redirect_refused";

    /// <summary>The failure of a body over the size cap.</summary>
    public const string BodyTooLargeFailure = "body_too_large";

    /// <summary>The failure of a 2xx answer whose headers the caller refused.</summary>
    public const string HeadersRefusedFailure = "headers_refused";

    private const string UserAgentHeader = "User-Agent";
    private const string LastModifiedHeader = "Last-Modified";
    private const int ReadBufferBytes = 81920;

    /// <summary>Sends one GET and follows its redirects.</summary>
    /// <param name="fetch">The URL, the headers, the hop rule, the sink and the header check.</param>
    /// <param name="beforeRequest">Runs before every request with the URI about to be sent; false refuses it and ends the exchange.</param>
    /// <param name="afterRequest">Runs after every request that was sent, also one that failed or was cancelled.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation is thrown, not returned as a failure, also when the after-request hook fails.</param>
    /// <returns>The exchange.</returns>
    public async Task<FetchExchange> SendAsync(
        FetchRequest fetch,
        Func<Uri, CancellationToken, Task<bool>> beforeRequest,
        Func<Uri, HttpStatusCode?, Task> afterRequest,
        CancellationToken cancellationToken)
    {
        (Uri current, IEnumerable<KeyValuePair<string, string>> headers, Func<Uri, Uri, bool>? hopAllowed, Stream? sink, Func<HttpResponseMessage, bool>? acceptHeaders) = fetch;
        for (int hops = 0; ; hops++)
        {
            if (!await beforeRequest(current, cancellationToken).ConfigureAwait(false))
            {
                return FetchExchange.Refusal;
            }

            Uri sent = current;
            using HttpRequestMessage request = new(HttpMethod.Get, sent);
            request.Headers.TryAddWithoutValidation(UserAgentHeader, userAgent);
            foreach ((string name, string value) in headers)
            {
                request.Headers.TryAddWithoutValidation(name, value);
            }

            using CancellationTokenSource timeout = new(requestTimeout, time);
            using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            HttpStatusCode? answered = null;
            FetchExchange? exchange = null;
            try
            {
                using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, bounded.Token).ConfigureAwait(false);
                answered = response.StatusCode;
                if (IsRedirect(response.StatusCode))
                {
                    Uri? location = response.Headers.Location;
                    Uri? next = location is null ? null : location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (hops + 1 > redirectLimit)
                    {
                        exchange = FetchExchange.Fail(RedirectLimitFailure);
                    }
                    else if (next is null || next.Scheme != Uri.UriSchemeHttps || !(hopAllowed ?? SameHost)(current, next))
                    {
                        exchange = FetchExchange.Fail(RedirectRefusedFailure);
                    }
                    else
                    {
                        current = next;
                    }
                }
                else
                {
                    FetchExchange answer = new(
                        response.StatusCode,
                        null,
                        response.Headers.ETag?.ToString(),
                        response.Content.Headers.TryGetValues(LastModifiedHeader, out IEnumerable<string>? values) ? values.FirstOrDefault() : null,
                        RetryAfter.Read(response.Headers.RetryAfter, time.GetUtcNow()),
                        ContentType: response.Content.Headers.ContentType?.MediaType);
                    if ((int)response.StatusCode is not (>= 200 and < 300))
                    {
                        exchange = answer;
                    }
                    else if (acceptHeaders is not null && !acceptHeaders(response))
                    {
                        exchange = answer with { Failure = HeadersRefusedFailure, FailureKind = FetchFailureKind.Rule };
                    }
                    else
                    {
                        using MemoryStream? copy = sink is null ? new MemoryStream() : null;
                        exchange = !await this.CopyBodyAsync(response.Content, sink ?? copy!, bounded.Token).ConfigureAwait(false)
                            ? FetchExchange.Fail(BodyTooLargeFailure)
                            : copy is null ? answer : answer with { Body = copy.ToArray() };
                    }
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException)
            {
                exchange = FetchExchange.Fail(ex.GetType().Name, ex is OperationCanceledException ? FetchFailureKind.Timeout : FetchFailureKind.Transport);
            }
            catch
            {
                try
                {
                    await afterRequest(sent, answered).ConfigureAwait(false);
                }
                catch when (cancellationToken.IsCancellationRequested)
                {
                    // The caller's cancellation stays the thrown exception; an error of the hook does not replace it.
                }

                throw;
            }

            await afterRequest(sent, answered).ConfigureAwait(false);

            if (exchange is not null)
            {
                return exchange;
            }
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    private static bool SameHost(Uri from, Uri to) => string.Equals(to.Host, from.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Copies a body to the target, counting decompressed bytes; false when its stated length is over the size cap, with nothing read,
    /// or at the first byte over the cap, with the bytes up to the cap written.
    /// </summary>
    private async Task<bool> CopyBodyAsync(HttpContent content, Stream target, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maxBodyBytes)
        {
            return false;
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            byte[] buffer = new byte[ReadBufferBytes];
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, (int)Math.Min(read, maxBodyBytes - total)), cancellationToken).ConfigureAwait(false);
                total += read;
                if (total > maxBodyBytes)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
