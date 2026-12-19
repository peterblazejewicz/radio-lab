// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;

namespace LabRadio.Shared.Fetch;

/// <summary>
/// Sends one GET under the fetch etiquette and follows redirects by hand: a redirect over the limit, to another host or to a
/// non-<c>https</c> URL is a failure; the body of any 2xx is read under the size cap. Each request, its headers and its body, ends at the
/// request timeout on the time provider. A hook runs before every request, each redirect hop included; it may wait, count or refuse.
/// An optional hook runs after every request that was sent, with its URL and the status of its answer, or null when none arrived.
/// </summary>
/// <param name="http">The client; it follows no redirect itself.</param>
/// <param name="time">The clock of the request timeout and of a <c>Retry-After</c> date.</param>
/// <param name="userAgent">The User-Agent of every request.</param>
/// <param name="redirectLimit">The most redirects followed.</param>
/// <param name="maxBodyBytes">The most bytes of a body, counted after any decompression.</param>
/// <param name="requestTimeout">The time limit of each request.</param>
public sealed class EtiquetteSender(HttpClient http, TimeProvider time, string userAgent, int redirectLimit, int maxBodyBytes, TimeSpan requestTimeout)
{
    private const string UserAgentHeader = "User-Agent";
    private const string LastModifiedHeader = "Last-Modified";
    private const string RedirectLimitFailure = "redirect_limit";
    private const string RedirectRefusedFailure = "redirect_refused";
    private const string BodyTooLargeFailure = "body_too_large";
    private const int ReadBufferBytes = 81920;

    /// <summary>Sends one GET and follows its redirects.</summary>
    /// <param name="url">The URL; a redirect must stay on its host.</param>
    /// <param name="headers">Further request headers, sent on every request.</param>
    /// <param name="beforeRequest">Runs before every request; false refuses it and ends the exchange.</param>
    /// <param name="cancellationToken">The caller's token; its cancellation is thrown, not returned as a failure, also when the after-request hook fails.</param>
    /// <param name="afterRequest">Runs after every request that was sent, also one that failed or was cancelled.</param>
    /// <returns>The exchange.</returns>
    public async Task<FetchExchange> SendAsync(
        Uri url,
        IEnumerable<KeyValuePair<string, string>> headers,
        Func<CancellationToken, Task<bool>> beforeRequest,
        CancellationToken cancellationToken,
        Func<Uri, HttpStatusCode?, Task>? afterRequest = null)
    {
        Uri current = url;
        for (int hops = 0; ; hops++)
        {
            if (!await beforeRequest(cancellationToken).ConfigureAwait(false))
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
                    else if (next is null || next.Scheme != Uri.UriSchemeHttps || !string.Equals(next.Host, url.Host, StringComparison.OrdinalIgnoreCase))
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
                    byte[]? body = null;
                    bool success = (int)response.StatusCode is >= 200 and < 300;
                    if (success)
                    {
                        body = await this.ReadBodyAsync(response.Content, bounded.Token).ConfigureAwait(false);
                    }

                    exchange = success && body is null
                        ? FetchExchange.Fail(BodyTooLargeFailure)
                        : new FetchExchange(
                            response.StatusCode,
                            body,
                            response.Headers.ETag?.ToString(),
                            response.Content.Headers.TryGetValues(LastModifiedHeader, out IEnumerable<string>? values) ? values.FirstOrDefault() : null,
                            RetryAfter.Read(response.Headers.RetryAfter, time.GetUtcNow()),
                            ContentType: response.Content.Headers.ContentType?.MediaType);
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or IOException)
            {
                exchange = FetchExchange.Fail(ex.GetType().Name);
            }
            catch when (afterRequest is not null)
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

            if (afterRequest is not null)
            {
                await afterRequest(sent, answered).ConfigureAwait(false);
            }

            if (exchange is not null)
            {
                return exchange;
            }
        }
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>Reads a body, counting decompressed bytes; null when it is over the size cap or its stated length is.</summary>
    private async Task<byte[]?> ReadBodyAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maxBodyBytes)
        {
            return null;
        }

        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using MemoryStream copy = new();
            byte[] buffer = new byte[ReadBufferBytes];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (copy.Length + read > maxBodyBytes)
                {
                    return null;
                }

                copy.Write(buffer, 0, read);
            }

            return copy.ToArray();
        }
    }
}
