// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Storage;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using LabRadio.Tests.Workflow;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Mcp;

/// <summary>The segments of the <c>status</c> programme, from the segment summary of the running-order build (values as literals).</summary>
public sealed class StatusSegmentsTests
{
    private static readonly SegmentResult s_newsFallback = new(
        SegmentKind.News,
        SegmentStatus.Fallback,
        SegmentReason.NoItems,
        [
            new SegmentEntry(EntryKind.DateLine, new string('a', 64), 2, "Here is the news.", null, []),
            new SegmentEntry(EntryKind.Attribution, new string('b', 64), 1, "From The Mainichi.", null, []),
            new SegmentEntry(EntryKind.NewsItem, new string('c', 64), 7, "The hall opens.", "The Mainichi", ["https://feed.example/a"]),
        ]);

    /// <summary>
    /// After a running-order build, <c>status</c> shows each segment's status and reason from the segment summary; that the build writes
    /// the summary before the running order is pinned by
    /// <see cref="RunningOrderExecutorTests.HandleAsync_RunningOrderWriteFails_SegmentFileIsAlreadyWrittenAsync"/>.
    /// </summary>
    [Fact]
    public async Task Status_AfterABuild_ShowsEachSegmentFromTheSummaryAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        SegmentResult podcast = new(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.EpisodeTooLong, []);
        await rig.RunningOrderAsync(s_newsFallback, RunningOrderExecutorTests.Pairs(SegmentStatus.Ready, 1), podcast);
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        JsonElement programme = reply.Structured!.Value.GetProperty("programme");
        Assert.Equal("2026-12-15", programme.GetProperty("programme_id").GetString());
        Assert.Equal(
            """[{"kind":"news","status":"fallback","reason":"no_items"},{"kind":"pairs","status":"ready","reason":null},{"kind":"podcast","status":"omitted","reason":"episode_too_long"}]""",
            programme.GetProperty("segments").GetRawText());
    }

    /// <summary>A programme without a segment summary, as one written before the summary existed, has its segments unknown.</summary>
    [Fact]
    public async Task Status_NoSummary_SegmentsAreUnknownAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(PlayoutRig.StartAt - TimeSpan.FromMinutes(30)),
            root => StateSeed.RunningOrderAsync(root, StationRig.Order));
        using McpTestClient client = await McpTestClient.ConnectAsync(host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        JsonElement programme = reply.Structured!.Value.GetProperty("programme");
        Assert.Equal("2026-12-15T0700", programme.GetProperty("programme_id").GetString());
        Assert.Equal(JsonValueKind.Null, programme.GetProperty("segments").ValueKind);
    }

    /// <summary>
    /// A build that omits every segment writes a summary and no running order; <c>status</c> of that skipped programme shows each
    /// segment omitted with its reason.
    /// </summary>
    [Fact]
    public async Task Status_EverySegmentOmitted_ShowsTheSkippedProgrammeWithEachOmittedSegmentAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync(DirectorTestHost.AddDayBlock);
        await rig.RunningOrderAsync(
            new SegmentResult(SegmentKind.News, SegmentStatus.Omitted, SegmentReason.NoItems, []),
            new SegmentResult(SegmentKind.Pairs, SegmentStatus.Omitted, SegmentReason.NoCandidates, []),
            new SegmentResult(SegmentKind.Podcast, SegmentStatus.Omitted, SegmentReason.NoEpisode, []),
            new FakeWorkflowContext(ProgrammeRig.Window(programmeId: "2026-12-15T0700")));
        await rig.Services.GetRequiredService<AsRunLog>().RecordProgrammeSkipAsync("2026-12-15T0700", ProgrammeRig.Window().StartAt, AsRunReason.ContentOmitted, TestContext.Current.CancellationToken);
        using McpTestClient client = await McpTestClient.ConnectAsync(rig.Host);

        // Act
        McpReply reply = await client.CallAsync("status");

        // Assert
        Assert.False(File.Exists(new StateRootPaths(rig.Host.StateRoot).RunningOrder("2026-12-15T0700")));
        JsonElement programme = reply.Structured!.Value.GetProperty("programme");
        Assert.Equal("skipped", programme.GetProperty("phase").GetString());
        Assert.Equal("content_omitted", programme.GetProperty("skip_reason").GetString());
        Assert.Equal(
            """[{"kind":"news","status":"omitted","reason":"no_items"},{"kind":"pairs","status":"omitted","reason":"no_candidates"},{"kind":"podcast","status":"omitted","reason":"no_episode"}]""",
            programme.GetProperty("segments").GetRawText());
    }
}
