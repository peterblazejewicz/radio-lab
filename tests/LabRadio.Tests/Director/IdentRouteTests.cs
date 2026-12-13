// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playback;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the ident route (FR-014 to FR-018, SC-005, data-model.md "Ident run").</summary>
public sealed class IdentRouteTests : IAsyncLifetime
{
    private const string IdentText = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private FakeSpeechServer _server = null!;

    /// <inheritdoc/>
    public async ValueTask InitializeAsync() => this._server = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this._server.Dispose();
        return ValueTask.CompletedTask;
    }

    /// <summary>A good run plays the ident and the player gets the lead-in and the stored copy.</summary>
    [Fact]
    public async Task Good_run_reports_played_and_plays_the_lead_in_then_the_stored_copyAsync()
    {
        FakeAudioPlayer player = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, player).ConfigureAwait(true);

        (HttpStatusCode status, string outcome, string? reason) = await CallAsync(host);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("played", outcome);
        Assert.Null(reason);
        Assert.Equal(IdentText, Assert.Single(this._server.Calls).Text);
        Assert.Equal(2, player.Starts.Count);
        string played = player.Starts[1].Arguments[0];
        Assert.StartsWith(Path.Combine(host.StateRoot, "audio"), played, StringComparison.Ordinal);
        Assert.EndsWith(".wav", played, StringComparison.Ordinal);
        Assert.Single(OutcomeLines(host));
        Assert.Contains("outcome=played", OutcomeLines(host).Single(), StringComparison.Ordinal);
    }

    /// <summary>The body of a good run is exactly the contract body.</summary>
    [Fact]
    public async Task Played_body_is_exactly_the_contract_bodyAsync()
    {
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer()).ConfigureAwait(true);

        using HttpResponseMessage response = await host.PostIdentAsync();

        Assert.Equal("""{"outcome":"played"}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>Each failure gives its reason in 3 of 3 runs, one log line each, and the host keeps serving.</summary>
    [Theory]
    [InlineData("refused", "speech_unavailable")]
    [InlineData("timeout", "speech_unavailable")]
    [InlineData("typed", "speech_error")]
    [InlineData("http", "speech_error")]
    [InlineData("download", "download_failed")]
    [InlineData("exit", "sink_unavailable")]
    [InlineData("start", "sink_unavailable")]
    public async Task Each_failure_gives_its_reason_in_three_of_three_runs_and_the_host_keeps_servingAsync(string scenario, string reason)
    {
        FakeAudioPlayer player = new();
        Uri speech = scenario == "refused" ? FakeSpeechServer.ClosedPortUrl() : this._server.BaseUrl;
        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            speech,
            player,
            adjust: v => v["LabRadio:Speech:CallTimeout"] = "00:00:00.3").ConfigureAwait(true);

        for (int run = 1; run <= 3; run++)
        {
            this.Arrange(scenario, player);

            (HttpStatusCode status, string outcome, string? actual) = await CallAsync(host);

            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("failed", outcome);
            Assert.Equal(reason, actual);
            string[] lines = OutcomeLines(host);
            Assert.Equal(run, lines.Length);
            Assert.Contains($"reason={reason}", lines[^1], StringComparison.Ordinal);
        }

        // The host still serves: with the fault removed the next run plays (not possible when nothing listens).
        this._server.Audio = AudioBehaviour.Valid;
        (HttpStatusCode lastStatus, string lastOutcome, _) = await CallAsync(host);
        Assert.Equal(HttpStatusCode.OK, lastStatus);
        Assert.Equal(scenario == "refused" ? "failed" : "played", lastOutcome);
    }

    /// <summary>A second call during a run gets 409 busy and the first run still finishes.</summary>
    [Fact]
    public async Task Second_call_during_a_run_gets_409_busy_and_the_first_run_finishesAsync()
    {
        this._server.Script(SpeechStep.DelayThenSuccess(TimeSpan.FromSeconds(1)));
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer()).ConfigureAwait(true);

        Task<(HttpStatusCode Status, string Outcome, string? Reason)> first = CallAsync(host);
        await this._server.WaitForCallsAsync(1, TestContext.Current.CancellationToken);
        using HttpResponseMessage second = await host.PostIdentAsync();

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("""{"outcome":"busy"}""", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal("played", (await first.ConfigureAwait(true)).Outcome);
        (_, string after, _) = await CallAsync(host);
        Assert.Equal("played", after);
    }

    /// <summary>A missing or wrong token gives 401 and no run starts.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("a-wrong-token-of-sufficient-length-0123456789")]
    public async Task Missing_or_wrong_token_gives_401_and_no_run_startsAsync(string? token)
    {
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer()).ConfigureAwait(true);

        using HttpResponseMessage response = await host.PostIdentAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(this._server.Calls);
    }

    /// <summary>The same audio is not downloaded twice.</summary>
    [Fact]
    public async Task Second_run_reuses_the_stored_copyAsync()
    {
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer()).ConfigureAwait(true);

        await CallAsync(host);
        await CallAsync(host);

        Assert.Equal(2, this._server.Calls.Count);
        Assert.Equal(1, this._server.AudioRequests);
    }

    /// <summary>
    /// A player that does not exit ends the run as <c>sink_unavailable</c> at lead-in + the ident's seconds from the speech
    /// reply + the margin, and the next run plays (the ident does not stay busy).
    /// </summary>
    [Fact]
    public async Task Player_that_does_not_exit_ends_the_run_as_sink_unavailableAsync()
    {
        FakeAudioPlayer player = new();
        player.ExitWith(0);
        player.Hang();
        FakeTimeProvider time = new();
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, player, time).ConfigureAwait(true);

        Task<(HttpStatusCode Status, string Outcome, string? Reason)> run = CallAsync(host);
        await player.WaitForHangAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        time.Advance(TimeSpan.FromSeconds(0.7) + PwPlayPlayer.PlaybackMargin);
        bool killedWithoutTheIdentSeconds = player.Starts[1].Token.IsCancellationRequested;
        time.Advance(TimeSpan.FromSeconds(0.5));
        (HttpStatusCode status, string outcome, string? reason) = await run.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken).ConfigureAwait(true);

        Assert.False(killedWithoutTheIdentSeconds);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("failed", outcome);
        Assert.Equal("sink_unavailable", reason);
        Assert.Equal("played", (await CallAsync(host).ConfigureAwait(true)).Outcome);
    }

    /// <summary>Part files left by a crash are deleted when the host starts.</summary>
    [Fact]
    public async Task Part_files_are_deleted_when_the_host_startsAsync()
    {
        string stateRoot = Directory.CreateTempSubdirectory("labradio-director-").FullName;
        Directory.CreateDirectory(Path.Combine(stateRoot, "audio"));
        string part = Path.Combine(stateRoot, "audio", new string('e', 64) + ".part");
        await File.WriteAllBytesAsync(part, [1], TestContext.Current.CancellationToken);

        using DirectorTestHost host = await DirectorTestHost.StartAsync(
            DirectorTestHost.ValidConfig(stateRoot, this._server.BaseUrl),
            new FakeAudioPlayer()).ConfigureAwait(true);

        Assert.False(File.Exists(part));
    }

    private static string[] OutcomeLines(DirectorTestHost host) =>
        [.. host.Logs.Messages.Where(m => m.Contains("ident outcome=", StringComparison.Ordinal))];

    private static async Task<(HttpStatusCode Status, string Outcome, string? Reason)> CallAsync(DirectorTestHost host)
    {
        using HttpResponseMessage response = await host.PostIdentAsync().ConfigureAwait(false);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
        string? reason = body.RootElement.TryGetProperty("reason", out JsonElement r) ? r.GetString() : null;
        return (response.StatusCode, body.RootElement.GetProperty("outcome").GetString()!, reason);
    }

    private void Arrange(string scenario, FakeAudioPlayer player)
    {
        switch (scenario)
        {
            case "timeout":
                this._server.Script(SpeechStep.DelayThenSuccess(TimeSpan.FromSeconds(10)), SpeechStep.DelayThenSuccess(TimeSpan.FromSeconds(10)));
                break;
            case "typed":
                this._server.Script(SpeechStep.TypedError(SpeechErrorCode.NoPhonemes));
                break;
            case "http":
                this._server.Script(SpeechStep.Crash);
                break;
            case "download":
                this._server.Audio = AudioBehaviour.RiffSizeMismatch;
                break;
            case "exit":
                player.ExitWith(1);
                break;
            case "start":
                player.FailToStart();
                break;
            default:
                break;
        }
    }
}
