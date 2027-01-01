// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.AspNetCore.Routing.Patterns;

namespace LabRadio.Tests.LanPage;

/// <summary>
/// Tests for the audio route with the sign-in cookie: it serves the WAV of a speech or Tatoeba entry of the block on air only,
/// its run-time fill included, and refuses every other key, also one whose file is in the audio folder.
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

    /// <summary>The key of a Japanese clip, that of an episode, both of the fill of the block on air, and that of a clip of the fill of the next block.</summary>
    private const string FillKey = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
    private const string FillEpisodeKey = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";
    private const string OtherFillKey = "0000000000000000000000000000000000000000000000000000000000000001";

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
    /// With no block on air a key gets 404 and no audio, though its WAV is in the audio folder and it is in the running order of a block: of
    /// the first one before its start, of one that has ended while the next one is late, and of one that was given up.
    /// </summary>
    /// <param name="now">The hour of now, in UTC.</param>
    /// <param name="hasBegun">Whether the first block has begun.</param>
    /// <param name="isGivenUp">Whether the first block was given up.</param>
    /// <param name="state">The state of the page.</param>
    [Theory]
    [InlineData(6, false, false, "before_first_programme")]
    [InlineData(8, true, false, "not_on_air")]
    [InlineData(7, false, true, "not_on_air")]
    public async Task AudioRoute_NoBlockOnAir_Gives404Async(int now, bool hasBegun, bool isGivenUp, string state)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(
            new TrackingTimeProvider(new DateTimeOffset(2026, 12, 15, now, 30, 0, TimeSpan.Zero)),
            values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00"));
        await StationRig.PlayoutIdleAsync(host);
        await StateSeed.RunningOrderAsync(host.StateRoot, LanPageRig.Programme());
        if (hasBegun)
        {
            await StationRig.RecordsAsync(host.StateRoot, StationRig.Started(LanPageRig.Programme()));
        }

        if (isGivenUp)
        {
            await StationRig.RecordsAsync(host.StateRoot, StationRig.ProgrammeSkip(LanPageRig.ProgrammeId, PlayoutRig.StartAt, AsRunReason.HardOut, PlayoutRig.StartAt));
        }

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

    /// <summary>The keys of the fill order of the block on air get their WAV, also without its running order; the episode of the fill and a fill of another block do not.</summary>
    /// <param name="key">The key.</param>
    /// <param name="hasOrder">Whether the block has a running order.</param>
    /// <param name="expected">The status code.</param>
    [Theory]
    [InlineData(FillKey, true, HttpStatusCode.OK)]
    [InlineData(FillKey, false, HttpStatusCode.OK)]
    [InlineData(FillEpisodeKey, true, HttpStatusCode.NotFound)]
    [InlineData(OtherFillKey, true, HttpStatusCode.NotFound)]
    public async Task AudioRoute_FillOfTheBlockOnAir_ServesItsWavAsync(string key, bool hasOrder, HttpStatusCode expected)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(
            new TrackingTimeProvider(PlayoutRig.StartAt + TimeSpan.FromMinutes(30)),
            values => PlayoutRig.SetBlocks(values, "22:00", "07:00", "08:00"));
        await LanPageRig.WriteAsync(host, LanPageRig.Programme());
        if (!hasOrder)
        {
            File.Delete(new StateRootPaths(host.StateRoot).RunningOrder(LanPageRig.ProgrammeId));
        }

        await LanPageRig.AddFillAsync(host, LanPageRig.ProgrammeId, [Fill(EntryKind.PairJapanese, FillKey)], [Fill(EntryKind.Episode, FillEpisodeKey)]);
        await LanPageRig.AddFillAsync(host, "2026-12-15T0800", [Fill(EntryKind.PairJapanese, OtherFillKey)]);
        LanPageRig.Wav(host.StateRoot, key);
        string cookie = await LanPageRig.CookieAsync(host);

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, AudioRoute + key, cookie);

        // Assert
        Assert.Equal(expected, response.StatusCode);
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

    private static RunningOrderEntry Fill(EntryKind kind, string audioKey) => new(0, 0, kind, audioKey, 5, 0, 0, "Fill.", null, ["7"], Fill: true);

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
