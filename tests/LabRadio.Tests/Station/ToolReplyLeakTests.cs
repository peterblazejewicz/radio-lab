// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Speech;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Station;

/// <summary>
/// No reply and no error of the status holds an address, a host name, a path, a token or exception text: each status of these tests passes
/// the leak check.
/// </summary>
public sealed class ToolReplyLeakTests
{
    private const string FaultHost = "board-a.example";

    /// <summary>
    /// A speech probe that throws with a state-root path and a host name in its message gives 500 without a body. The log has the line of the
    /// failure, with the type only.
    /// </summary>
    [Fact]
    public async Task Status_SpeechProbeThrowsWithAPathAndAHostName_Gives500WithoutThatTextAsync()
    {
        // Arrange
        string message = string.Empty;
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt),
            root =>
            {
                message = "Cannot read " + Path.Combine(root, "as-run", "as-run.jsonl") + " from " + FaultHost;
                return Task.CompletedTask;
            },
            configure: builder => builder.Services.AddHttpClient(AudioDownloader.HttpClientName).AddHttpMessageHandler(() => new FaultHandler(message)));

        // Act
        using HttpResponseMessage response = await LanPageRig.SendAsync(host, StationRig.StatusRoute, cookie: null, HostTestConfig.ControlToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("Broadcast status failed (InvalidOperationException).", Assert.Single(host.Logs.Messages, m => m.StartsWith("Broadcast status", StringComparison.Ordinal)));
    }

    /// <summary>
    /// The status in each phase of the standard programme passes the leak check and holds no feed or enclosure host name: it names them by
    /// feed id and index.
    /// </summary>
    /// <param name="phase">The phase.</param>
    [Theory]
    [InlineData("not_prepared")]
    [InlineData("preparing")]
    [InlineData("waiting_to_air")]
    [InlineData("airing")]
    [InlineData("ended")]
    [InlineData("skipped")]
    public async Task Status_EachPhase_HoldsNoLeakAsync(string phase)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartInPhaseAsync(phase);

        // Act
        JsonElement reply = await StationRig.StatusAsync(host);

        // Assert
        FeedListSettings feeds = host.Services.GetRequiredService<IOptions<FeedListSettings>>().Value;
        string[] hosts = [.. feeds.Feeds.Select(f => f.Url.Host), .. feeds.Feeds.SelectMany(f => f.EnclosureHosts)];
        Assert.NotEmpty(hosts);
        Assert.All(hosts, h => Assert.DoesNotContain(h, reply.GetRawText(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Throws, before sending, an error whose message holds lab text.</summary>
    private sealed class FaultHandler(string message) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(message);
    }
}
