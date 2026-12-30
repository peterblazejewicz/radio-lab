// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json.Nodes;
using LabRadio.Director.Host.Newsroom;
using LabRadio.ServiceDefaults.Authentication;

namespace LabRadio.Tests.Support;

/// <summary>
/// The answer to one request for the newsroom stream, open or refused. The stream has no planned end, so a test takes its events one by
/// one; on dispose the client leaves.
/// </summary>
internal sealed class NewsroomStream : IDisposable
{
    private readonly List<string> _states = [];

    private IAsyncEnumerator<SseItem<string>>? _events;

    private NewsroomStream(HttpResponseMessage response) => this.Response = response;

    /// <summary>Gets the reply; its body belongs to the stream.</summary>
    public HttpResponseMessage Response { get; }

    /// <summary>Opens a stream with the sign-in cookie.</summary>
    /// <param name="host">The host.</param>
    /// <param name="cookie">The <c>name=value</c> pair of the sign-in cookie.</param>
    /// <param name="body">The JSON body of the request.</param>
    /// <returns>The open stream.</returns>
    public static Task<NewsroomStream> OpenAsync(DirectorTestHost host, string cookie, string body) => SendAsync(host.Client, Request(body, cookie: cookie));

    /// <summary>Opens a stream with the read-only token.</summary>
    /// <param name="host">The host.</param>
    /// <param name="body">The JSON body of the request.</param>
    /// <returns>The open stream.</returns>
    public static Task<NewsroomStream> OpenAsync(DirectorTestHost host, string body = "{}") => SendAsync(host.Client, Request(body, bearerToken: DirectorTestHost.ReadOnlyToken));

    /// <summary>
    /// Opens a stream with the read-only token as soon as a place is free: the place of a stream that has ended is free a moment later.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <returns>The open stream.</returns>
    public static async Task<NewsroomStream> OpenWhenFreeAsync(DirectorTestHost host)
    {
        NewsroomStream stream = await OpenAsync(host).ConfigureAwait(false);
        while (stream.Response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            stream.Dispose();
            stream = await OpenAsync(host).ConfigureAwait(false);
        }

        return stream;
    }

    /// <summary>A request for a stream, which a test can change before it sends it.</summary>
    /// <param name="body">The JSON body.</param>
    /// <param name="cookie">The <c>name=value</c> pair of the sign-in cookie, or null for none.</param>
    /// <param name="bearerToken">The bearer credential, or null for none.</param>
    /// <returns>The request.</returns>
    public static HttpRequestMessage Request(string body, string? cookie = null, string? bearerToken = null)
    {
        HttpRequestMessage request = new(HttpMethod.Post, NewsroomRoutes.StreamRoute) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (cookie is not null)
        {
            request.Headers.Add("Cookie", cookie);
        }

        if (bearerToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue(ControlTokenAuthenticationHandler.BearerScheme, bearerToken);
        }

        return request;
    }

    /// <summary>Sends a request and returns when the head of the reply is there.</summary>
    /// <param name="client">A client of the host.</param>
    /// <param name="request">The request, which this call disposes.</param>
    /// <returns>The answer.</returns>
    public static async Task<NewsroomStream> SendAsync(HttpClient client, HttpRequestMessage request)
    {
        using (request)
        {
            return new NewsroomStream(await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, TestContext.Current.CancellationToken).ConfigureAwait(false));
        }
    }

    /// <summary>Waits for the next event, whatever its type, and gives its data; the end of the stream fails the test.</summary>
    /// <returns>The JSON of the event.</returns>
    public async Task<JsonNode> NextAsync()
    {
        JsonNode? next = await this.ReadAsync().ConfigureAwait(false);
        Assert.True(next is not null, $"The stream with the status {this.Response.StatusCode} ended.");
        return next;
    }

    /// <summary>Waits for the end of the stream; a connection that is cut has none and throws an <see cref="IOException"/>.</summary>
    /// <returns>The JSON of the events that still came.</returns>
    public async Task<IReadOnlyList<JsonNode>> RestAsync()
    {
        List<JsonNode> rest = [];
        while (await this.ReadAsync().ConfigureAwait(false) is { } next)
        {
            rest.Add(next);
        }

        return rest;
    }

    /// <summary>
    /// Waits until the client has got so many different states since the stream began, and gives all that it has got, each as
    /// <see cref="NewsroomChanges.Json"/>. States that came again because nothing had changed are left out. Every event is checked: it holds
    /// the states and nothing else.
    /// </summary>
    /// <param name="count">The number of states.</param>
    /// <returns>The states, in the order in which they came.</returns>
    public async Task<IReadOnlyList<string>> StatesAsync(int count)
    {
        while (this._states.Count < count)
        {
            JsonNode next = await this.NextAsync().ConfigureAwait(false);
            if ((string?)next["type"] != "RUN_STARTED")
            {
                string states = StatesOf(next).ToJsonString();
                if (this._states.Count == 0 || this._states[^1] != states)
                {
                    this._states.Add(states);
                }
            }
        }

        return [.. this._states];
    }

    /// <summary>The states in an event, which must hold them and nothing else.</summary>
    /// <param name="states">The event.</param>
    /// <returns>The JSON array of the personas.</returns>
    public static JsonNode StatesOf(JsonNode states)
    {
        Assert.Equal("STATE_SNAPSHOT", (string?)states["type"]);
        Assert.Equal(["type", "snapshot"], states.AsObject().Select(field => field.Key));
        Assert.Equal(["personas"], states["snapshot"]!.AsObject().Select(field => field.Key));
        JsonNode personas = states["snapshot"]!["personas"]!;
        NewsroomChanges.AssertNoFetchedText(personas);
        return personas;
    }

    /// <summary>The status and the body of a refused request. The body of an open stream has no end, so a text stands for it.</summary>
    /// <returns>The status and the body.</returns>
    public async Task<(HttpStatusCode Status, string Body)> RefusalAsync() => (
        this.Response.StatusCode,
        this.Response.IsSuccessStatusCode ? "an open stream" : await this.Response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));

    /// <inheritdoc/>
    public void Dispose() => this.Response.Dispose();

    /// <summary>The data of the next event, or null at the end of the stream.</summary>
    private async Task<JsonNode?> ReadAsync()
    {
        this._events ??= SseParser.Create(await this.Response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken).ConfigureAwait(false))
            .EnumerateAsync(TestContext.Current.CancellationToken)
            .GetAsyncEnumerator(TestContext.Current.CancellationToken);
        return await this._events.MoveNextAsync().ConfigureAwait(false) ? JsonNode.Parse(this._events.Current.Data) : null;
    }
}
