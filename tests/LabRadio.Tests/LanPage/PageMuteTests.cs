// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests that mute changes no reply of the page routes.</summary>
public sealed class PageMuteTests
{
    /// <summary>The key of the ident of the programme on air, whose WAV each test writes.</summary>
    private const string IdentKey = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>For the same programme on air, the reply of a page route has the same status, headers and body with mute off and on.</summary>
    /// <param name="route">The route.</param>
    [Theory]
    [InlineData("/page")]
    [InlineData("/page/audio/" + IdentKey)]
    public async Task Reply_MuteOffAndOn_IsTheSameAsync(string route)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAiringAsync(
            new FakeAudioPlayer(),
            new FakeTimeProvider(PlayoutRig.StartAt),
            entriesPlayed: 4,
            seed: root =>
            {
                LanPageRig.Wav(root, IdentKey);
                return Task.CompletedTask;
            });
        string cookie = await LanPageRig.CookieAsync(host);
        using McpTestClient client = await McpTestClient.ConnectAsync(host);
        (HttpStatusCode Status, string Headers, string Body) off = await ReplyAsync(host, route, cookie);
        McpReply muted = await client.CallAsync("mute");

        // Act
        (HttpStatusCode Status, string Headers, string Body) on = await ReplyAsync(host, route, cookie);

        // Assert
        Assert.Equal("muted", muted.Structured!.Value.GetProperty("outcome").GetString());
        Assert.Equal(HttpStatusCode.OK, off.Status);
        Assert.Equal(off, on);
    }

    private static async Task<(HttpStatusCode Status, string Headers, string Body)> ReplyAsync(DirectorTestHost host, string route, string cookie)
    {
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, route, cookie).ConfigureAwait(false);
        string headers = string.Join('\n', response.Headers.Concat(response.Content.Headers).Select(h => h.Key + ": " + string.Join(',', h.Value)).Order(StringComparer.Ordinal));
        return (response.StatusCode, headers, Convert.ToBase64String(await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(false)));
    }
}
