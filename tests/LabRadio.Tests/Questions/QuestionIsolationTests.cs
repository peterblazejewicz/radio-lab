// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Questions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Questions;

/// <summary>
/// Tests that a question and the programme do not touch each other: the preparation, the programme gate, the on-air hours (06:00 to 22:00
/// UTC in the test configuration) and the state root.
/// </summary>
public sealed class QuestionIsolationTests
{
    private const string Accepted = "accepted";
    private const string AskRoute = "/control/ask";
    private const string PrepareRoute = "/control/prepare";
    private const string ProgrammeId = "2026-12-15";
    private const string Yes = "yes";

    /// <summary>A budget that no other timer of the director has as its due time.</summary>
    private static readonly TimeSpan s_pairsBudget = TimeSpan.FromSeconds(70);

    /// <summary>
    /// The running order of a preparation with an open question, and that of one with an answered question, is byte for byte that of a
    /// preparation without a question. It holds every segment, and the open question is still open after it.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_QuestionOpenOrAnswered_WritesTheSameRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig without = await StartSeededAsync();
        using ProgrammeRig withOpen = await StartSeededAsync();
        using ProgrammeRig withAnswered = await StartSeededAsync();
        string open = await AskAsync(withOpen.Host);
        string answered = await AskAsync(withAnswered.Host);
        string reply = await Questions(withAnswered.Host).AnswerAsync(answered, Yes, TestContext.Current.CancellationToken);

        // Act
        await without.PrepareScheduledAsync();
        await withOpen.PrepareScheduledAsync();
        await withAnswered.PrepareScheduledAsync();

        // Assert
        string expected = await without.OrderTextAsync();
        RunningOrder order = JsonSerializer.Deserialize<RunningOrder>(expected, RecordJson.Options)!;
        Assert.Superset(new HashSet<EntryKind> { EntryKind.NewsItem, EntryKind.PairJapanese, EntryKind.Episode }, order.Entries.Select(e => e.Kind).ToHashSet());
        Assert.Equal(expected, await withOpen.OrderTextAsync());
        Assert.Equal(expected, await withAnswered.OrderTextAsync());
        Assert.Equal([open], await OpenIdsAsync(withOpen.Host));
        Assert.Equal(Accepted, reply);
    }

    /// <summary>
    /// A question that fails while a preparation is in its pairs step leaves the preparation alone: the only error line of the host is that of
    /// the question, so no error event of the programme workflow, and the running order is written.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_QuestionFailsMeanwhile_HasNoWorkflowErrorAsync()
    {
        // Arrange
        WorkflowHold failure = new();
        using ListLoggerProvider errors = new(LogLevel.Error);
        using ProgrammeRig rig = await StartSeededAsync(builder =>
        {
            builder.Logging.AddProvider(errors);
            builder.Services.AddSingleton(() => QuestionTestWorkflows.FailsWhileRequestIsOpen(failure));
        });
        string id = await AskAsync(rig.Host);
        using TimerHold pairs = rig.Time.HoldNextTimer(s_pairsBudget);
        Task preparation = rig.PrepareScheduledAsync();
        await pairs.WaitForTimerAsync();

        // Act
        failure.Release();
        await Eventually.HoldsAsync(() => errors.Messages.Count > 0);
        bool endedBeforeTheFailure = preparation.IsCompleted;
        pairs.Dispose();
        await preparation.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(endedBeforeTheFailure);
        Assert.Equal([$"Question {id} ended: failed (InvalidOperationException)"], errors.Messages);
        Assert.True(File.Exists(rig.OrderPath));
        Assert.Empty(rig.Services.GetRequiredService<AsRunReader>().RecordsOf(ProgrammeId));
    }

    /// <summary>
    /// A question that is answered and one that expires, asked over the route and answered with the tool, leave the files of the state root as
    /// they were: the same names with the same sizes, also after the stop of the host.
    /// </summary>
    [Fact]
    public async Task StateRoot_AfterAnAnsweredAndAnExpiredQuestion_HoldsTheSameFilesAsync()
    {
        // Arrange
        using QuestionRig rig = await QuestionRig.StartAsync();
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);

        // The host writes one file by itself, the key of the sign-in cookie, before its start ends: it is in each list. Playout has read
        // the state root when it releases the gate, so from here on nothing but a question can write.
        await Eventually.HoldsAsync(rig.Host.Services.GetRequiredService<ProgrammeGate>().TryTake);
        (string Name, long Size)[] before = Files(rig.Host.StateRoot);

        // Act
        string answered = await AskAsync(rig.Host);
        string expired = await AskAsync(rig.Host);
        McpReply reply = await client.CallAsync("answer", new Dictionary<string, object?>(StringComparer.Ordinal) { ["question_id"] = answered, ["choice"] = Yes });
        rig.Time.Advance(QuestionRig.SweepInterval);
        string[] ends = [await rig.EndedAsync(answered), await rig.EndedAsync(expired)];
        (string Name, long Size)[] after = Files(rig.Host.StateRoot);
        await rig.Host.StopAsync();

        // Assert
        Assert.False(reply.IsError);
        Assert.Equal(["answered", "expired"], ends);
        Assert.Equal(before, after);
        Assert.Equal(before, Files(rig.Host.StateRoot));
    }

    /// <summary>Outside the on-air hours, where the preparation trigger replies <c>off_air</c>, a question is accepted, open and can be answered.</summary>
    [Fact]
    public async Task PostAsk_OutsideTheOnAirHours_IsAcceptedAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 23, 0, 0, TimeSpan.Zero)),
            configure: builder => builder.Services.AddQuestionSweeper());
        using HttpResponseMessage prepare = await host.PostAsync(PrepareRoute);

        // Act
        string id = await AskAsync(host);
        IReadOnlyList<string> open = await OpenIdsAsync(host);
        string reply = await Questions(host).AnswerAsync(id, Yes, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("""{"outcome":"off_air"}""", await prepare.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal([id], open);
        Assert.Equal(Accepted, reply);
    }

    /// <summary>
    /// While a programme holds the gate, where the preparation trigger replies <c>busy</c>, a question is accepted, open and can be answered,
    /// and the programme still holds the gate.
    /// </summary>
    [Fact]
    public async Task PostAsk_ProgrammeGateHeld_IsAcceptedAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(ProgrammeRig.Now), configure: builder => builder.Services.AddQuestionSweeper());
        ProgrammeGate gate = host.Services.GetRequiredService<ProgrammeGate>();
        await Eventually.HoldsAsync(gate.TryTake);
        gate.Hold(ProgrammeId, ProgrammePhase.Preparing);
        using HttpResponseMessage prepare = await host.PostAsync(PrepareRoute);

        // Act
        string id = await AskAsync(host);
        IReadOnlyList<string> open = await OpenIdsAsync(host);
        string reply = await Questions(host).AnswerAsync(id, Yes, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("""{"outcome":"busy"}""", await prepare.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal([id], open);
        Assert.Equal(Accepted, reply);
        Assert.Equal(new ProgrammeGateHolder(ProgrammeId, ProgrammePhase.Preparing), gate.Current);
        Assert.False(gate.TryTake());
    }

    /// <summary>Starts a rig with the question sweeper and the content and the writer's answer of a programme that holds every segment.</summary>
    private static async Task<ProgrammeRig> StartSeededAsync(Action<WebApplicationBuilder>? configure = null)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(
            adjust: values => values[ProgrammeSettings.PairsBudgetKey] = s_pairsBudget.ToString(),
            configure: builder =>
            {
                builder.Services.AddQuestionSweeper();
                configure?.Invoke(builder);
            }).ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        rig.Model.Script(ModelStep.Reply("The hall opens."));
        return rig;
    }

    /// <summary>Asks a question over the route, checks that it is accepted and gives its id.</summary>
    private static async Task<string> AskAsync(DirectorTestHost host)
    {
        using HttpResponseMessage response = await host.PostAsync(AskRoute).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(false));
        return body.RootElement.GetProperty("question_id").GetString()!;
    }

    private static PendingQuestions Questions(DirectorTestHost host) => host.Services.GetRequiredService<PendingQuestions>();

    private static async Task<IReadOnlyList<string>> OpenIdsAsync(DirectorTestHost host) =>
        [.. (await Questions(host).ListAsync(TestContext.Current.CancellationToken).ConfigureAwait(false)).Select(q => q.QuestionId)];

    /// <summary>The files under a folder, by their relative names, with their sizes.</summary>
    private static (string Name, long Size)[] Files(string root) =>
        [.. new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories).Select(f => (Path.GetRelativePath(root, f.FullName), f.Length)).Order()];
}
