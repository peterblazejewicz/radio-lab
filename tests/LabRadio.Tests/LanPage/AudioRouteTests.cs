// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>
/// Tests for the audio route with the sign-in cookie: it serves the WAV of a speech or Tatoeba entry of the current programme only,
/// and refuses every other key, also one whose file is in the audio folder.
/// </summary>
public sealed class AudioRouteTests
{
    private const string AudioRoute = "/page/audio/";

    /// <summary>The key of the Japanese clip of the first pair of the current programme.</summary>
    private const string JapaneseKey = "5555555555555555555555555555555555555555555555555555555555555555";

    /// <summary>The key of the sign-off of the current programme.</summary>
    private const string SignOffKey = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    /// <summary>The key of the earlier programme's ident, which is in no entry of the current programme.</summary>
    private const string EarlierKey = "dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd";

    /// <summary>
    /// The key of the episode, of an entry of an earlier programme, or a key in no programme gets 404 and no audio, though a WAV of
    /// that key is in the audio folder.
    /// </summary>
    /// <param name="key">The key.</param>
    [Theory]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(EarlierKey)]
    [InlineData("cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc")]
    public async Task AudioRoute_KeyNotOfTheCurrentPlaylist_Gives404Async(string key)
    {
        // Arrange
        using DirectorTestHost host = await StartWithEarlierProgrammeAsync();
        LanPageRig.Wav(host.StateRoot, key);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute + key, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A key that is not 64 lower-case hexadecimal characters gets 404 and no audio: upper case of a current key whose WAV exists, one
    /// character short or long, and a path into another folder of the state root.
    /// </summary>
    /// <param name="key">The key as it stands in the request path.</param>
    [Theory]
    [InlineData("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB")]
    [InlineData("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    [InlineData("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    [InlineData("..%2Frunning-orders%2F2026-12-15.json")]
    public async Task AudioRoute_KeyNotOfTheKeyForm_Gives404Async(string key)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        LanPageRig.Wav(host.StateRoot, SignOffKey);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute + key, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A key that is not of the key form gets 404 and no audio also when the current running order holds it and its WAV is in the
    /// audio folder: upper case, and one character short.
    /// </summary>
    /// <param name="key">The key of the sign-off in the running order and in the request path.</param>
    [Theory]
    [InlineData("BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB")]
    [InlineData("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")]
    public async Task AudioRoute_BadKeyInTheCurrentRunningOrder_Gives404Async(string key)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        RunningOrder order = LanPageRig.Programme();
        order = order with { Entries = [.. order.Entries.Select(e => e.Kind == EntryKind.SignOff ? e with { AudioKey = key } : e)] };
        await LanPageRig.WriteAsync(host, order);
        LanPageRig.Wav(host.StateRoot, key);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute + key, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// With no current programme, before the first programme (an empty state root) or before the day's preparation, a key gets 404
    /// and no audio, though its WAV is in the audio folder.
    /// </summary>
    /// <param name="state">The day state.</param>
    [Theory]
    [InlineData("before_first_programme")]
    [InlineData("next_programme")]
    public async Task AudioRoute_NoCurrentProgramme_Gives404Async(string state)
    {
        // Arrange
        using DirectorTestHost host = state == "before_first_programme"
            ? await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)))
            : await LanPageRig.StartAsync();
        LanPageRig.Wav(host.StateRoot, SignOffKey);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute + SignOffKey, cookie);

        // Assert
        Assert.Equal(state, LanPageRig.State(await LanPageRig.PageAsync(host)));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// No GET route of the host gives the bytes of the episode file of the current programme, asked with both credentials: each route
    /// with the key, the file name and the path of the file from the audio folder in place of its parameters, and the path of the file
    /// itself under the root and under the page. A route with a parameter answers 404.
    /// </summary>
    [Fact]
    public async Task EveryRoute_EpisodeFileOfTheCurrentProgramme_IsNotServedAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        byte[] episode = GeneratedMp3.Build(4);
        string key = GeneratedMp3.Sha256(episode);
        StateRootPaths paths = new(host.StateRoot);
        Directory.CreateDirectory(paths.Episodes);
        await File.WriteAllBytesAsync(paths.EpisodeFile(key), episode, TestContext.Current.CancellationToken);
        RunningOrder order = LanPageRig.Programme();
        await LanPageRig.WriteAsync(host, order with { Entries = [.. order.Entries.Select(e => e.Kind == EntryKind.Episode ? e with { AudioKey = key } : e)] });
        string cookie = await LanPageRig.CookieAsync(host);
        string file = key + ".mp3";
        RoutePattern[] patterns =
        [
            .. host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(HttpMethods.Get) != false)
                .Select(e => e.RoutePattern),
        ];
        string[] withParameter =
        [
            .. from pattern in patterns
               where pattern.Parameters.Count > 0
               from value in new[] { key, file, "..%2Fepisodes%2F" + file }
               select pattern.Parameters.Aggregate("/" + pattern.RawText!.TrimStart('/'), (route, p) => route.Replace("{" + p.Name + "}", value, StringComparison.Ordinal)),
        ];
        string[] missing = [.. withParameter, "/episodes/" + file, "/page/episodes/" + file, "/page/" + file];
        string[] others = [.. patterns.Where(p => p.Parameters.Count == 0).Select(p => "/" + p.RawText!.TrimStart('/'))];

        // Act
        Dictionary<string, (HttpStatusCode Status, byte[] Body)> replies = new(StringComparer.Ordinal);
        foreach (string route in missing.Concat(others))
        {
            using HttpResponseMessage response = await LanPageRig.SendAsync(host, route, cookie, HostTestConfig.ControlToken);
            replies[route] = (response.StatusCode, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
        }

        // Assert
        Assert.Contains(AudioRoute + key, withParameter);
        Assert.Contains("/page", others);
        Assert.All(missing, route => Assert.Equal(HttpStatusCode.NotFound, replies[route].Status));
        Assert.All(replies.Values, r => Assert.Equal(-1, r.Body.AsSpan().IndexOf(episode)));
    }

    /// <summary>A key of the current programme gets its WAV as <c>audio/wav</c>, with range support and no content sniffing.</summary>
    [Fact]
    public async Task AudioRoute_KeyOfTheCurrentProgramme_ServesItsWavAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        byte[] wav = LanPageRig.Wav(host.StateRoot, JapaneseKey);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute + JapaneseKey, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("audio/wav", response.Content.Headers.ContentType!.ToString());
        Assert.Equal(["bytes"], response.Headers.AcceptRanges);
        Assert.Equal(["nosniff"], response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Equal(wav, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A range request for the header of a current WAV gets 206 with those bytes only.</summary>
    [Fact]
    public async Task AudioRoute_RangeRequest_ServesThePartAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        byte[] wav = LanPageRig.Wav(host.StateRoot, JapaneseKey);
        string cookie = await LanPageRig.CookieAsync(host);
        using HttpRequestMessage request = new(HttpMethod.Get, AudioRoute + JapaneseKey);
        request.Headers.Add("Cookie", cookie);
        request.Headers.Range = new RangeHeaderValue(0, 43);

        // Act
        using HttpResponseMessage response = await host.Client.SendAsync(request, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("bytes 0-43/" + (44 + (2 * 480)), response.Content.Headers.ContentRange!.ToString());
        Assert.Equal(wav[..44], await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A current key whose WAV is missing gets 404, and another current key still gets its WAV.</summary>
    [Fact]
    public async Task AudioRoute_MissingWav_Gives404AndOtherKeysStillServeAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        byte[] wav = LanPageRig.Wav(host.StateRoot, SignOffKey);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage missing = await LanPageRig.SendAsync(host, AudioRoute + JapaneseKey, cookie);
        using HttpResponseMessage present = await LanPageRig.SendAsync(host, AudioRoute + SignOffKey, cookie);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, present.StatusCode);
        Assert.Equal(wav, await present.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>A host with the current programme and the running order of the day before, whose ident has a key of its own.</summary>
    private static async Task<DirectorTestHost> StartWithEarlierProgrammeAsync()
    {
        DirectorTestHost host = await LanPageRig.StartAsync().ConfigureAwait(false);
        RunningOrder earlier = LanPageRig.Programme("2026-12-14", PlayoutRig.StartAt - TimeSpan.FromDays(1));
        earlier = earlier with { Entries = [earlier.Entries[0] with { AudioKey = EarlierKey }, .. earlier.Entries.Skip(1)] };
        await LanPageRig.WriteAsync(host, earlier).ConfigureAwait(false);
        await LanPageRig.WriteAsync(host, LanPageRig.Programme()).ConfigureAwait(false);
        return host;
    }
}
