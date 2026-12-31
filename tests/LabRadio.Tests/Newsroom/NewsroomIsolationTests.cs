// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Storage;
using LabRadio.Shared.Personas;
using LabRadio.Tests.Support;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Newsroom;

/// <summary>
/// Tests that no client of the newsroom stream and no failure in the status changes a programme, holds up the stop of the director or
/// another client. The records of a programme with clients are those of the same programme without one.
/// </summary>
/// <param name="runs">A programme without a client, and the same one with two.</param>
public sealed class NewsroomIsolationTests(NewsroomIsolationTests.Runs runs) : IClassFixture<NewsroomIsolationTests.Runs>
{
    private const int Places = 8;
    private const int MaxWaiting = 1024;

    /// <summary>With two clients the programme leaves the same running order and the same as-run records.</summary>
    [Fact]
    public void Programme_TwoClients_LeavesTheSameRecords()
    {
        // Arrange
        Records without = runs.Without;

        // Act
        Records with = runs.WithTwoClients;

        // Assert
        Assert.NotEmpty(without.AsRun);
        Assert.Equal(without.Order, with.Order);
        Assert.Equal(without.AsRun, with.AsRun);
    }

    /// <summary>The streams of two clients leave no file in the state root that is not there without them.</summary>
    [Fact]
    public void Programme_TwoClients_LeavesNoOtherFile()
    {
        // Arrange
        Records without = runs.Without;

        // Act
        Records with = runs.WithTwoClients;

        // Assert
        Assert.NotEmpty(without.Files);
        Assert.Equal(without.Files, with.Files);
    }

    /// <summary>With eight clients, and a ninth that is refused during the programme, the records are the same, and the eight get every change.</summary>
    [Fact]
    public async Task Programme_EightClientsAndOneMore_LeavesTheSameRecordsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        int before = rig.Changes.Kept.Count - 1;
        List<NewsroomStream> clients = await OpenAsync(rig.Programme.Host, Places);
        HttpStatusCode? ninth = null;

        // Act
        await rig.RunProgrammeAsync(async entry =>
        {
            if (entry == 5)
            {
                using NewsroomStream refused = await NewsroomStream.OpenAsync(rig.Programme.Host).ConfigureAwait(true);
                ninth = refused.Response.StatusCode;
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.TooManyRequests, ninth);
        string[] changes = [.. rig.Changes.Kept.Skip(before).Select(NewsroomChanges.Json)];
        foreach (NewsroomStream client in clients)
        {
            Assert.Equal(changes, await client.StatesAsync(changes.Length));
            client.Dispose();
        }

        await this.AssertSameRecordsAsync(rig);
    }

    /// <summary>
    /// A client that never reads is cut off during the programme, when more changes wait for it than the limit: the records are the same, the
    /// client beside it gets every change, and the end of the stream is in the log with its cause.
    /// </summary>
    [Fact]
    public async Task Programme_ClientNeverReads_IsCutOffAndLeavesTheSameRecordsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(SocketServer.UseSocket);
        DirectorTestHost host = rig.Programme.Host;
        NewsroomStatus status = host.Services.GetRequiredService<NewsroomStatus>();
        int before = rig.Changes.Kept.Count - 1;
        using NewsroomStream reader = await NewsroomStream.OpenAsync(host);
        await reader.StatesAsync(1);
        using HttpClient slowClient = SlowClient(host);
        using NewsroomStream slow = await NewsroomStream.SendAsync(slowClient, NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken));

        // Act
        await rig.RunProgrammeAsync(async entry =>
        {
            while (entry == 10 && !StreamLines(host).Any(line => line.Contains("ended", StringComparison.Ordinal)))
            {
                MakeChanges(status, 100);
                await reader.StatesAsync(rig.Changes.Kept.Count - before).ConfigureAwait(true);
            }
        });

        // Assert
        string[] changes = [.. rig.Changes.Kept.Skip(before).Select(NewsroomChanges.Json)];
        Assert.Equal(changes, await reader.StatesAsync(changes.Length));

        // The status counts what keeps the changes for the test as a stream too.
        Assert.Equal("Newsroom stream ended (the client fell behind); 2 open.", StreamLines(host)[^1]);
        await Assert.ThrowsAnyAsync<IOException>(slow.RestAsync);
        await this.AssertSameRecordsAsync(rig);
    }

    /// <summary>
    /// One of eight clients breaks off during the programme: its place is free again, the records are the same, and the others get every
    /// change.
    /// </summary>
    [Fact]
    public async Task Programme_ClientBreaksOff_FreesItsPlaceAndLeavesTheSameRecordsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync();
        int before = rig.Changes.Kept.Count - 1;
        List<NewsroomStream> clients = await OpenAsync(rig.Programme.Host, Places);
        string? firstStates = null;
        string? atThatMoment = null;

        // Act
        await rig.RunProgrammeAsync(async entry =>
        {
            if (entry == 5)
            {
                // It leaves while its stream waits for a change, so no failed write ends that stream.
                await clients[0].StatesAsync(rig.Changes.Kept.Count - before).ConfigureAwait(true);
                clients[0].Dispose();
                clients[0] = await NewsroomStream.OpenWhenFreeAsync(rig.Programme.Host).ConfigureAwait(true);
                firstStates = (await clients[0].StatesAsync(1).ConfigureAwait(true))[0];
                atThatMoment = NewsroomChanges.Json(rig.Changes.Kept[^1]);
            }
        });

        // Assert
        Assert.NotNull(firstStates);
        Assert.Equal(atThatMoment, firstStates);
        string[] changes = [.. rig.Changes.Kept.Skip(before).Select(NewsroomChanges.Json)];
        foreach (NewsroomStream client in clients.Skip(1))
        {
            Assert.Equal(changes, await client.StatesAsync(changes.Length));
        }

        clients.ForEach(client => client.Dispose());
        await this.AssertSameRecordsAsync(rig);
    }

    /// <summary>When every report to the status fails, the records are the same: only the states and one log line for each report are lost.</summary>
    [Fact]
    public async Task Programme_StatusFails_LeavesTheSameRecordsAsync()
    {
        // Arrange
        using NewsroomRig rig = await NewsroomRig.StartAsync(builder => builder.Services.AddSingleton(services => new NewsroomStatus(
            services.GetRequiredService<PersonaCards>(),
            new FailingClock { Fails = true },
            services.GetRequiredService<ILogger<NewsroomStatus>>())));
        using NewsroomStream client = await NewsroomStream.OpenAsync(rig.Programme.Host);

        // Act
        await rig.RunProgrammeAsync();

        // Assert
        Assert.Contains("Newsroom status: one report is lost (TimeoutException).", rig.Programme.Host.Logs.Messages);
        Assert.Equal([NewsroomChanges.Json(rig.Changes.Kept[0])], await client.StatesAsync(1));
        Assert.Single(rig.Changes.Kept);
        await this.AssertSameRecordsAsync(rig);
    }

    /// <summary>
    /// The stop of the director cuts every open stream at once, also that of a client that does not read. The host has no limit for its stop,
    /// so a stream that is not cut would hold this test for ever.
    /// </summary>
    /// <param name="reads">Whether the client reads.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_StreamIsOpen_DoesNotWaitForTheClientAsync(bool reads)
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(PlayoutRig.StartAt), configure: builder =>
        {
            SocketServer.UseSocket(builder);
            builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = Timeout.InfiniteTimeSpan);
        });
        using NewsroomStream reader = await NewsroomStream.OpenAsync(host);
        await reader.StatesAsync(1);
        using HttpClient slowClient = SlowClient(host);
        using NewsroomStream? slow = reads ? null : await NewsroomStream.SendAsync(slowClient, NewsroomStream.Request("{}", bearerToken: DirectorTestHost.ReadOnlyToken));

        // These are fewer changes than may wait, and far more than the buffers of the connection take.
        MakeChanges(host.Services.GetRequiredService<NewsroomStatus>(), 1000);
        await reader.StatesAsync(1001);

        // Act
        await host.StopAsync();

        // Assert
        Assert.Equal(reads ? 1 : 2, StreamLines(host).Count(line => line.StartsWith("Newsroom stream ended (the director stops); ", StringComparison.Ordinal)));
        await Assert.ThrowsAnyAsync<IOException>((slow ?? reader).RestAsync);
    }

    /// <summary>Each stream gives one line at its start and one at its end, with the number of streams that are open then, and the end with its cause.</summary>
    [Fact]
    public async Task Stream_StartsAndEnds_GivesOneLogLineEachAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        host.Newsroom.Leave();

        // Act
        using NewsroomStream first = await NewsroomStream.OpenAsync(host);
        await first.StatesAsync(1);
        using NewsroomStream second = await NewsroomStream.OpenAsync(host);
        await second.StatesAsync(1);
        first.Dispose();
        await Eventually.HoldsAsync(() => StreamLines(host).Count == 3);
        await host.StopAsync();
        await Eventually.HoldsAsync(() => StreamLines(host).Count == 4);

        // Assert
        Assert.Equal(
            [
                "Newsroom stream started; 1 open.",
                "Newsroom stream started; 2 open.",
                "Newsroom stream ended (the client left); 1 open.",
                "Newsroom stream ended (the director stops); 0 open.",
            ],
            StreamLines(host));
    }

    /// <summary>
    /// When the agent fails, the client gets an error with a fixed text and the stream ends; one log line has the type of the failure and
    /// nothing else of it. The place of the stream is free again.
    /// </summary>
    [Fact]
    public async Task Stream_AgentFails_EndsWithAnErrorAndFreesItsPlaceAsync()
    {
        // Arrange
        QuietTimeFails time = new();
        using DirectorTestHost host = await LanPageRig.StartAsync(time);
        host.Newsroom.Leave();
        using NewsroomStream stream = await NewsroomStream.OpenAsync(host);
        await stream.StatesAsync(1);

        // Act
        time.Fails = true;
        host.Services.GetRequiredService<NewsroomStatus>().NoBlock.Fail(PersonaId.Playout);
        JsonNode last = (await stream.RestAsync())[^1];
        string[] lines = [.. StreamLines(host)];
        time.Fails = false;
        List<NewsroomStream> clients = [];
        for (int client = 0; client < Places; client++)
        {
            clients.Add(await NewsroomStream.OpenWhenFreeAsync(host));
        }

        clients.ForEach(client => client.Dispose());

        // Assert
        Assert.True(
            JsonNode.DeepEquals(
                JsonNode.Parse("""{"type":"RUN_ERROR","message":"An error occurred while streaming the agent response.","code":"StreamingError"}"""),
                last),
            last.ToJsonString());
        Assert.Equal(
            ["Newsroom stream started; 1 open.", "Newsroom stream failed (TimeoutException).", "Newsroom stream ended (the agent failed); 0 open."],
            lines);
        Assert.DoesNotContain(host.Logs.Messages, line => line.Contains(QuietTimeFails.FailureText, StringComparison.Ordinal));
    }

    /// <summary>
    /// The connection of a run that has ended is not cut later, neither at the stop of the director nor by many changes: it can already serve
    /// another request.
    /// </summary>
    [Fact]
    public async Task RunStreaming_RunHasEnded_ItsConnectionIsNotCutAsync()
    {
        // Arrange
        int cuts = 0;
        FakeTimeProvider time = new();
        using CancellationTokenSource stopping = new();
        NewsroomStatus status = TestSettings.CreateNewsroomStatus(time);
        NewsroomStatusAgent agent = new(status, time, NullLogger<NewsroomStatusAgent>.Instance, cut: () => cuts++, stopping.Token);
        IAsyncEnumerator<AgentResponseUpdate> run = agent.RunStreamingAsync(cancellationToken: TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        await run.MoveNextAsync();
        int openBefore = status.OpenStreams;
        await run.DisposeAsync();

        // Act
        int openAfter = status.OpenStreams;
        MakeChanges(status, 2 * MaxWaiting);
        await stopping.CancelAsync();

        // Assert
        Assert.Equal((1, 0), (openBefore, openAfter));
        Assert.Equal(0, cuts);
    }

    /// <summary>Opens streams and waits until each has its first states.</summary>
    private static async Task<List<NewsroomStream>> OpenAsync(DirectorTestHost host, int count)
    {
        List<NewsroomStream> clients = [];
        for (int client = 0; client < count; client++)
        {
            clients.Add(await NewsroomStream.OpenAsync(host).ConfigureAwait(false));
            await clients[^1].StatesAsync(1).ConfigureAwait(false);
        }

        return clients;
    }

    /// <summary>The log lines of the streams, in order.</summary>
    private static List<string> StreamLines(DirectorTestHost host) =>
        [.. host.Logs.Messages.Where(line => line.StartsWith("Newsroom stream", StringComparison.Ordinal))];

    /// <summary>Makes an even number of changes that leave every state as it was.</summary>
    private static void MakeChanges(NewsroomStatus status, int count)
    {
        for (int change = 0; change < count; change += 2)
        {
            using PersonaWork work = status.NoBlock.Begin(PersonaId.Voice);
            work.Undo();
        }
    }

    /// <summary>A client of its own connection with a small buffer.</summary>
    private static HttpClient SlowClient(DirectorTestHost host) => new(new SocketsHttpHandler
    {
        ConnectCallback = async (context, cancellationToken) =>
        {
            Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { ReceiveBufferSize = SocketServer.BufferBytes };
            await socket.ConnectAsync(context.DnsEndPoint, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        },
    })
    {
        BaseAddress = host.Client.BaseAddress,
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private async Task AssertSameRecordsAsync(NewsroomRig rig)
    {
        Records records = await Records.ReadAsync(rig).ConfigureAwait(false);
        Assert.Equal(runs.Without.Order, records.Order);
        Assert.Equal(runs.Without.AsRun, records.AsRun);
    }

    /// <summary>What a programme leaves in the state root.</summary>
    /// <param name="Order">The running order.</param>
    /// <param name="AsRun">The as-run records.</param>
    /// <param name="Files">The paths of all files, relative to the state root, with a word in place of each random id.</param>
    internal sealed record Records(string Order, string AsRun, IReadOnlyList<string> Files)
    {
        private static readonly Regex s_randomId = new("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", RegexOptions.CultureInvariant);

        /// <summary>Reads them.</summary>
        /// <param name="rig">The director after its programme.</param>
        /// <returns>The records.</returns>
        public static async Task<Records> ReadAsync(NewsroomRig rig)
        {
            string root = rig.Programme.Host.StateRoot;
            return new Records(
                await rig.Programme.OrderTextAsync().ConfigureAwait(false),
                await File.ReadAllTextAsync(new StateRootPaths(root).AsRun, TestContext.Current.CancellationToken).ConfigureAwait(false),
                [
                    .. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                        .Select(file => s_randomId.Replace(Path.GetRelativePath(root, file), "id"))
                        .Order(StringComparer.Ordinal),
                ]);
        }
    }

    /// <summary>The same recorded programme without a client and with two, which the tests only read.</summary>
    public sealed class Runs : IAsyncLifetime
    {
        internal Records Without { get; private set; } = null!;

        internal Records WithTwoClients { get; private set; } = null!;

        /// <inheritdoc/>
        public async ValueTask InitializeAsync()
        {
            using (NewsroomRig rig = await NewsroomRig.StartAsync().ConfigureAwait(false))
            {
                await rig.RunProgrammeAsync().ConfigureAwait(false);
                this.Without = await Records.ReadAsync(rig).ConfigureAwait(false);
            }

            using (NewsroomRig rig = await NewsroomRig.StartAsync().ConfigureAwait(false))
            {
                List<NewsroomStream> clients = await OpenAsync(rig.Programme.Host, 2).ConfigureAwait(false);
                await rig.RunProgrammeAsync().ConfigureAwait(false);
                clients.ForEach(client => client.Dispose());
                this.WithTwoClients = await Records.ReadAsync(rig).ConfigureAwait(false);
            }
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>A clock that refuses the timer of the quiet time of a stream while a test says so.</summary>
    private sealed class QuietTimeFails : FakeTimeProvider
    {
        /// <summary>The text of the failure.</summary>
        public const string FailureText = "The timer of the test fails here.";

        private volatile bool _fails;

        /// <summary>Gets or sets a value indicating whether the timer is refused.</summary>
        public bool Fails
        {
            get => this._fails;
            set => this._fails = value;
        }

        /// <inheritdoc/>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            this.Fails && dueTime == TimeSpan.FromSeconds(10) ? throw new TimeoutException(FailureText) : base.CreateTimer(callback, state, dueTime, period);
    }
}
