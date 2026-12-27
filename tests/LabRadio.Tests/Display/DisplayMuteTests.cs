// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Display;

/// <summary>
/// The mute and unmute routes of the display, with the PipeWire player over a fake process runner. The tests share two director hosts:
/// one that airs the ident of the standard running order, and one with no programme, whose programme gate a test holds by hand. Every
/// test starts with mute off.
/// </summary>
public sealed class DisplayMuteTests : IClassFixture<DisplayMuteTests.AiringHost>, IClassFixture<DisplayMuteTests.IdleHost>, IAsyncLifetime
{
    private const string MuteRoute = "/control/display/mute";
    private const string UnmuteRoute = "/control/display/unmute";
    private const string OtherSinkWarning = "The default audio sink is not the sink of playout; its mute was not changed.";
    private const string MuteFailedReply = """{"outcome":"sink_control_failed","muted":false}""";
    private const string UnmuteFailedReply = """{"outcome":"sink_control_failed","muted":true}""";

    private readonly TouchedHost _airing;
    private readonly TouchedHost _idle;

    /// <summary>Initializes a new instance of the <see cref="DisplayMuteTests"/> class.</summary>
    /// <param name="airing">The host that airs a programme.</param>
    /// <param name="idle">The host with no programme.</param>
    public DisplayMuteTests(AiringHost airing, IdleHost idle)
    {
        this._airing = airing;
        this._idle = idle;
    }

    /// <inheritdoc/>
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        this._idle.Gate.Release();
        foreach (TouchedHost used in new[] { this._airing, this._idle })
        {
            used.Runner.DefaultSinkName = DirectorTestHost.SinkName;
            used.Host.RemoteAddress = IPAddress.Loopback;
            await used.Mute.UnmuteAsync(TestContext.Current.CancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>A touch during a programme changes the sink, the reply and the state, and writes one line.</summary>
    /// <param name="route">The route.</param>
    /// <param name="value">The value of the sink command.</param>
    /// <param name="reply">The expected body.</param>
    /// <param name="muted">The mute state after the touch.</param>
    /// <param name="line">The expected line.</param>
    [Theory]
    [InlineData(MuteRoute, "1", """{"outcome":"muted","muted":true}""", true, "Display mute ended: muted")]
    [InlineData(UnmuteRoute, "0", """{"outcome":"unmuted","muted":false}""", false, "Display unmute ended: unmuted")]
    public async Task Post_DuringAProgramme_ChangesTheSinkAndTheStateAsync(string route, string value, string reply, bool muted, string line)
    {
        // Arrange
        await this._airing.SetAsync(muted: !muted);
        int linesBefore = this._airing.Lines.Count;

        // Act
        (HttpStatusCode status, string body) = await this._airing.PostAsync(route);

        // Assert
        Assert.Equal((HttpStatusCode.OK, reply), (status, body));
        Assert.Equal(["set-mute", "47", value], this._airing.Runner.SinkStarts[^1].Arguments);
        await this._airing.AssertStateAsync(muted, canMute: true);
        Assert.Equal([line], this._airing.Lines.Skip(linesBefore));
    }

    /// <summary>A change over MCP is in the next state that the display reads.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="muted">The mute state after the call.</param>
    [Theory]
    [InlineData("mute", true)]
    [InlineData("unmute", false)]
    public async Task GetDisplay_ChangeOverMcp_GivesTheNewStateAsync(string tool, bool muted)
    {
        // Arrange
        await this._airing.SetAsync(muted: !muted);
        using McpTestClient client = await McpTestClient.ConnectAsync(this._airing.Host);

        // Act
        McpReply reply = await client.CallAsync(tool);

        // Assert
        Assert.False(reply.IsError);
        await this._airing.AssertStateAsync(muted, canMute: true);
    }

    /// <summary>A sink command that fails gives 500 with the outcome and the unchanged state.</summary>
    /// <param name="route">The route.</param>
    /// <param name="reply">The expected body.</param>
    /// <param name="muted">The mute state before and after the touch.</param>
    /// <param name="error">The error line of the command.</param>
    /// <param name="line">The line of the touch.</param>
    [Theory]
    [InlineData(MuteRoute, MuteFailedReply, false, "The sink mute command failed.", "Display mute ended: sink_control_failed")]
    [InlineData(UnmuteRoute, UnmuteFailedReply, true, "The sink unmute command failed.", "Display unmute ended: sink_control_failed")]
    public async Task Post_SinkCommandFails_Gives500AndKeepsTheStateAsync(string route, string reply, bool muted, string error, string line)
    {
        // Arrange
        await this._airing.SetAsync(muted);
        this._airing.Runner.SinkExitWith(1);
        int linesBefore = this._airing.Lines.Count;

        // Act
        (HttpStatusCode status, string body) = await this._airing.PostAsync(route);

        // Assert
        Assert.Equal((HttpStatusCode.InternalServerError, reply), (status, body));
        await this._airing.AssertStateAsync(muted, canMute: true);
        Assert.Equal([error, line], this._airing.Lines.Skip(linesBefore));
    }

    /// <summary>A mute file that cannot be saved: the reply is that of a mute that is saved, and the error line of the file is written.</summary>
    [Fact]
    public async Task PostMute_FileCannotBeSaved_GivesTheChangedStateAsync()
    {
        // Arrange
        int linesBefore = this._airing.Lines.Count;

        // A folder where the file should be: the rename into place fails.
        string file = new StateRootPaths(this._airing.Host.StateRoot).Mute;
        Directory.CreateDirectory(file);

        // Act
        (HttpStatusCode status, string body) = await this._airing.PostAsync(MuteRoute);
        Directory.Delete(file);

        // Assert
        Assert.Equal((HttpStatusCode.OK, """{"outcome":"muted","muted":true}"""), (status, body));
        await this._airing.AssertStateAsync(muted: true, canMute: true);
        string[] lines = [.. this._airing.Lines.Skip(linesBefore)];
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("The mute file could not be written (", lines[0], StringComparison.Ordinal);
        Assert.Equal("Display mute ended: muted", lines[1]);
    }

    /// <summary>
    /// A default sink that is not the sink of playout: 500 with the outcome and the unchanged state, no change of a sink, and the warning
    /// line before the error line.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <param name="reply">The expected body.</param>
    /// <param name="muted">The mute state before and after the touch.</param>
    /// <param name="error">The error line of the command.</param>
    /// <param name="line">The line of the touch.</param>
    [Theory]
    [InlineData(MuteRoute, MuteFailedReply, false, "The sink mute command failed.", "Display mute ended: sink_control_failed")]
    [InlineData(UnmuteRoute, UnmuteFailedReply, true, "The sink unmute command failed.", "Display unmute ended: sink_control_failed")]
    public async Task Post_OtherDefaultSink_Gives500AndChangesNoSinkAsync(string route, string reply, bool muted, string error, string line)
    {
        // Arrange
        await this._airing.SetAsync(muted);
        this._airing.Runner.DefaultSinkName = "test.other-sink:0";
        int sinkStartsBefore = this._airing.Runner.SinkStarts.Count;
        int linesBefore = this._airing.Lines.Count;

        // Act
        (HttpStatusCode status, string body) = await this._airing.PostAsync(route);

        // Assert
        Assert.Equal((HttpStatusCode.InternalServerError, reply), (status, body));
        Assert.Equal(sinkStartsBefore, this._airing.Runner.SinkStarts.Count);
        await this._airing.AssertStateAsync(muted, canMute: true);
        Assert.Equal([OtherSinkWarning, error, line], this._airing.Lines.Skip(linesBefore));
    }

    /// <summary>A repeat gives 200 with its own outcome, runs no command and leaves the state.</summary>
    /// <param name="route">The route.</param>
    /// <param name="muted">The mute state before and after the touch.</param>
    /// <param name="reply">The expected body.</param>
    /// <param name="line">The line of the touch.</param>
    [Theory]
    [InlineData(MuteRoute, true, """{"outcome":"already_muted","muted":true}""", "Display mute ended: already_muted")]
    [InlineData(UnmuteRoute, false, """{"outcome":"not_muted","muted":false}""", "Display unmute ended: not_muted")]
    public async Task Post_StateIsThatAlready_ChangesNothingAsync(string route, bool muted, string reply, string line)
    {
        // Arrange
        await this._airing.SetAsync(muted);
        int inspectsBefore = this._airing.Runner.InspectStarts.Count;
        int linesBefore = this._airing.Lines.Count;

        // Act
        (HttpStatusCode status, string body) = await this._airing.PostAsync(route);

        // Assert
        Assert.Equal((HttpStatusCode.OK, reply), (status, body));
        Assert.Equal(inspectsBefore, this._airing.Runner.InspectStarts.Count);
        Assert.Equal(muted, this._airing.Mute.State.On);
        Assert.Equal([line], this._airing.Lines.Skip(linesBefore));
    }

    /// <summary>
    /// A missing token, a wrong token, and a remote address that is not loopback or is missing are refused with no body; the sink, the
    /// mute state and the as-run log stay, and no line of a touch is written. Without a token such an address gets 401: the token comes first.
    /// </summary>
    /// <param name="route">The route.</param>
    /// <param name="caller">The caller: <c>no_token</c>, <c>wrong_token</c> or <c>not_loopback</c>.</param>
    [Theory]
    [InlineData(MuteRoute, "no_token")]
    [InlineData(MuteRoute, "wrong_token")]
    [InlineData(MuteRoute, "not_loopback")]
    [InlineData(UnmuteRoute, "no_token")]
    [InlineData(UnmuteRoute, "wrong_token")]
    [InlineData(UnmuteRoute, "not_loopback")]
    public async Task Post_CallerNotTrusted_IsRefusedAndChangesNothingAsync(string route, string caller)
    {
        // Arrange
        bool muted = route == UnmuteRoute;
        await this._airing.SetAsync(muted);
        string asRun = new StateRootPaths(this._airing.Host.StateRoot).AsRun;
        byte[] recordsBefore = await File.ReadAllBytesAsync(asRun, TestContext.Current.CancellationToken);
        int inspectsBefore = this._airing.Runner.InspectStarts.Count;
        int sinkStartsBefore = this._airing.Runner.SinkStarts.Count;
        int linesBefore = this._airing.Lines.Count;

        // Act
        List<(HttpStatusCode Status, string Body)> replies = [];
        if (caller == "not_loopback")
        {
            this._airing.Host.RemoteAddress = IPAddress.Parse("192.0.2.10");
            replies.Add(await this._airing.PostAsync(route));
            replies.Add(await this._airing.PostAsync(route, credential: null));
            this._airing.Host.RemoteAddress = null;
            replies.Add(await this._airing.PostAsync(route));
        }
        else
        {
            replies.Add(await this._airing.PostAsync(route, caller == "no_token" ? null : "wrong-token-wrong-token-wrong-token-0"));
        }

        // Assert
        HttpStatusCode[] expected = caller == "not_loopback"
            ? [HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden]
            : [HttpStatusCode.Unauthorized];
        Assert.Equal(expected, replies.Select(r => r.Status));
        Assert.All(replies, r => Assert.Empty(r.Body));
        Assert.Equal((inspectsBefore, sinkStartsBefore), (this._airing.Runner.InspectStarts.Count, this._airing.Runner.SinkStarts.Count));
        Assert.Equal(muted, this._airing.Mute.State.On);
        Assert.Equal(recordsBefore, await File.ReadAllBytesAsync(asRun, TestContext.Current.CancellationToken));
        Assert.Equal(linesBefore, this._airing.Lines.Count);
    }

    /// <summary>Any other failure gives 500 with no body and one error line with the type of the exception.</summary>
    [Fact]
    public async Task PostMute_UnexpectedFailure_Gives500WithNoBodyAsync()
    {
        // Arrange
        this._airing.Runner.Inspect(_ => throw new NotSupportedException("not in the log"));
        int linesBefore = this._airing.Lines.Count;

        // Act
        (HttpStatusCode status, string body) = await this._airing.PostAsync(MuteRoute);

        // Assert
        Assert.Equal((HttpStatusCode.InternalServerError, string.Empty), (status, body));
        Assert.False(this._airing.Mute.State.On);
        Assert.Equal(["Display mute failed (NotSupportedException)"], this._airing.Lines.Skip(linesBefore));
    }

    /// <summary>The caller leaves while the touch waits for another change of the mute: the touch goes on to its end and writes its line.</summary>
    [Fact]
    public async Task PostUnmute_CallerLeaves_GoesOnToItsEndAsync()
    {
        // Arrange
        TaskCompletionSource read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this._airing.Runner.Inspect(async token =>
        {
            await read.Task.WaitAsync(token).ConfigureAwait(false);
            return (0, FakeAudioPlayer.InspectOutput(DirectorTestHost.SinkName));
        });
        int inspectsBefore = this._airing.Runner.InspectStarts.Count;
        int linesBefore = this._airing.Lines.Count;
        using CancellationTokenSource caller = new();
        using HttpRequestMessage request = new(HttpMethod.Post, UnmuteRoute);
        request.Headers.Authorization = new("Bearer", HostTestConfig.ControlToken);

        // Act
        Task<MuteChange> other = this._airing.Mute.MuteAsync(TestContext.Current.CancellationToken);
        await Eventually.HoldsAsync(() => this._airing.Runner.InspectStarts.Count == inspectsBefore + 1);
        Task<HttpResponseMessage> call = this._airing.Host.Client.SendAsync(request, caller.Token);
        await caller.CancelAsync();
        read.SetResult();
        await ((Task)call).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        MuteChange first = await other.ConfigureAwait(true);
        await Eventually.HoldsAsync(() => this._airing.Lines.Count > linesBefore);

        // Assert
        Assert.True(first.State.On);
        Assert.False(this._airing.Mute.State.On);
        Assert.Equal(["Display unmute ended: unmuted"], this._airing.Lines.Skip(linesBefore));
    }

    /// <summary>The programme ends while mute is on: the state has mute off and no mute possible, and the sink is unmuted.</summary>
    [Fact]
    public async Task GetDisplay_ProgrammeEndsWithMuteOn_GivesMuteOffAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-11";
        await this._idle.HoldAsync(ProgrammeId, ProgrammePhase.Airing);
        await this._idle.PostAsync(MuteRoute);
        await this._idle.AssertStateAsync(muted: true, canMute: true);

        // Act
        await this._idle.Host.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync(ProgrammeId, PlayoutRig.StartAt, AsRunReason.PreparationTimeout, TestContext.Current.CancellationToken);
        this._idle.Gate.Release();
        await this._idle.Mute.WaitForGateWorkAsync();

        // Assert
        await this._idle.AssertStateAsync(muted: false, canMute: false);
        Assert.Equal(["set-mute", "47", "0"], this._idle.Runner.SinkStarts[^1].Arguments);
    }

    /// <summary>With no programme a mute gives <c>nothing_to_mute</c> and changes no sink.</summary>
    [Fact]
    public async Task PostMute_NoProgramme_GivesNothingToMuteAsync()
    {
        // Arrange
        int inspectsBefore = this._idle.Runner.InspectStarts.Count;
        int linesBefore = this._idle.Lines.Count;

        // Act
        (HttpStatusCode status, string body) = await this._idle.PostAsync(MuteRoute);

        // Assert
        Assert.Equal((HttpStatusCode.OK, """{"outcome":"nothing_to_mute","muted":false}"""), (status, body));
        Assert.Equal(inspectsBefore, this._idle.Runner.InspectStarts.Count);
        await this._idle.AssertStateAsync(muted: false, canMute: false);
        Assert.Equal(["Display mute ended: nothing_to_mute"], this._idle.Lines.Skip(linesBefore));
    }

    /// <summary>A preparation in progress can be muted.</summary>
    [Fact]
    public async Task PostMute_PreparationInProgress_MutesAsync()
    {
        // Arrange
        await this._idle.HoldAsync("2026-12-12", ProgrammePhase.Preparing);

        // Act
        (HttpStatusCode status, string body) = await this._idle.PostAsync(MuteRoute);

        // Assert
        Assert.Equal((HttpStatusCode.OK, """{"outcome":"muted","muted":true}"""), (status, body));
        Assert.Equal(["set-mute", "47", "1"], this._idle.Runner.SinkStarts[^1].Arguments);
        await this._idle.AssertStateAsync(muted: true, canMute: true);
    }

    /// <summary>Mute is still on after its programme let go of the gate without an end: the state says so, and an unmute works.</summary>
    [Fact]
    public async Task PostUnmute_MuteStillOnWithNoProgramme_UnmutesAsync()
    {
        // Arrange
        await this._idle.HoldAsync("2026-12-13", ProgrammePhase.Preparing);
        await this._idle.PostAsync(MuteRoute);
        this._idle.Gate.Release();
        await this._idle.Mute.WaitForGateWorkAsync();
        await this._idle.AssertStateAsync(muted: true, canMute: false);

        // Act
        (HttpStatusCode status, string body) = await this._idle.PostAsync(UnmuteRoute);

        // Assert
        Assert.Equal((HttpStatusCode.OK, """{"outcome":"unmuted","muted":false}"""), (status, body));
        Assert.Equal(["set-mute", "47", "0"], this._idle.Runner.SinkStarts[^1].Arguments);
        await this._idle.AssertStateAsync(muted: false, canMute: false);
    }

    /// <summary>A director host that the tests of this class share.</summary>
    public abstract class TouchedHost : IAsyncLifetime
    {
        private static readonly string[] s_lineStarts = ["Display ", "The sink ", "The default audio sink ", "The mute "];

        internal DirectorTestHost Host { get; private set; } = null!;

        internal FakeAudioPlayer Runner { get; } = new();

        internal MuteControl Mute => this.Host.Services.GetRequiredService<MuteControl>();

        internal ProgrammeGate Gate => this.Host.Services.GetRequiredService<ProgrammeGate>();

        /// <summary>Gets the log lines of the display routes, of the mute and of the check of the default sink.</summary>
        internal IReadOnlyList<string> Lines =>
        [
            .. this.Host.Logs.Messages.Where(m => s_lineStarts.Any(start => m.StartsWith(start, StringComparison.Ordinal))),
        ];

        /// <inheritdoc/>
        public async ValueTask InitializeAsync() => this.Host = await this.StartAsync().ConfigureAwait(false);

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            this.Host.Dispose();
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }

        internal abstract Task<DirectorTestHost> StartAsync();

        /// <summary>Posts to a route, with the control token unless another credential or none is given.</summary>
        internal async Task<(HttpStatusCode Status, string Body)> PostAsync(string route, string? credential = HostTestConfig.ControlToken)
        {
            using HttpResponseMessage response = await this.Host.PostAsync(route, credential).ConfigureAwait(false);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
        }

        /// <summary>Brings mute to a state before the touch of a test.</summary>
        internal async Task SetAsync(bool muted)
        {
            await (muted ? this.Mute.MuteAsync(TestContext.Current.CancellationToken) : this.Mute.UnmuteAsync(TestContext.Current.CancellationToken)).ConfigureAwait(false);
            Assert.Equal(muted, this.Mute.State.On);
        }

        /// <summary>Holds the free programme gate for a programme.</summary>
        internal async Task HoldAsync(string programmeId, ProgrammePhase phase)
        {
            await Eventually.HoldsAsync(this.Gate.TryTake).ConfigureAwait(false);
            this.Gate.Hold(programmeId, phase);
        }

        /// <summary>Checks the mute state that the state route gives.</summary>
        internal async Task AssertStateAsync(bool muted, bool canMute) =>
            Assert.Contains(
                $"\"muted\":{(muted ? "true" : "false")},\"can_mute\":{(canMute ? "true" : "false")}",
                await DisplayStateTests.ReadAsync(this.Host).ConfigureAwait(false),
                StringComparison.Ordinal);
    }

    /// <summary>The host that airs the ident of the standard running order until the end of the class.</summary>
    public sealed class AiringHost : TouchedHost
    {
        internal override Task<DirectorTestHost> StartAsync() =>
            StationRig.StartAiringAsync(this.Runner, new FakeTimeProvider(PlayoutRig.StartAt), entriesPlayed: 0);
    }

    /// <summary>The host with no programme, one hour before the start of the day's programme.</summary>
    public sealed class IdleHost : TouchedHost
    {
        internal override async Task<DirectorTestHost> StartAsync()
        {
            DirectorTestHost host = await StationRig.StartAsync(
                new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromHours(1)),
                root => StationRig.RecordsAsync(root, StationRig.EarlierDay()),
                this.Runner).ConfigureAwait(false);

            // The start-up of playout has set the sink when it lets go of the gate.
            ProgrammeGate gate = host.Services.GetRequiredService<ProgrammeGate>();
            await Eventually.HoldsAsync(gate.TryTake).ConfigureAwait(false);
            gate.Release();
            return host;
        }
    }
}
