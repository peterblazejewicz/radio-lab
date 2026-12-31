// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Writer;

namespace LabRadio.Director.Host.Station;

/// <summary>The status of the station.</summary>
/// <param name="SchemaVersion">The reply schema version.</param>
/// <param name="Broadcast">What the broadcast does.</param>
/// <param name="Day">The broadcast day of now, also before its start and after its end; null with an empty timetable.</param>
/// <param name="Playout">The playout state.</param>
/// <param name="Health">The dependency health.</param>
/// <param name="GateDrops">The gate drop rates.</param>
/// <param name="Archive">The archive of episode files.</param>
/// <param name="Shows">The configured shows, in list order.</param>
internal sealed record StatusReply(
    int SchemaVersion,
    BroadcastReply Broadcast,
    DayReply? Day,
    PlayoutState Playout,
    HealthReply Health,
    GateDrops GateDrops,
    ArchiveReply Archive,
    IReadOnlyList<ShowReply> Shows);

/// <summary>The broadcast of the status.</summary>
/// <param name="State">Its state.</param>
/// <param name="Since">The start of the pause; null without one.</param>
/// <param name="Running">The kinds of work that still run in the pause; empty without one.</param>
/// <param name="DevelopmentRun">The blocks of the development run that is on; null when none is.</param>
internal sealed record BroadcastReply(
    BroadcastState State,
    DateTimeOffset? Since,
    IReadOnlyList<BroadcastWork> Running,
    IReadOnlyList<BlockReply>? DevelopmentRun);

/// <summary>The broadcast day of the status.</summary>
/// <param name="Date">Its local date.</param>
/// <param name="StartAt">The start of its first block.</param>
/// <param name="EndAt">The end of its last block.</param>
/// <param name="OnAir">The id of the block on air, which can be one of a development run; null when none is.</param>
/// <param name="NextStartAt">The planned start of the next block; null in a pause.</param>
/// <param name="FilledSeconds">The seconds of fill that played in its blocks.</param>
/// <param name="SilentSeconds">Its silent seconds so far.</param>
/// <param name="Blocks">Its blocks, in the order of air.</param>
internal sealed record DayReply(
    DateOnly Date,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string? OnAir,
    DateTimeOffset? NextStartAt,
    double FilledSeconds,
    double SilentSeconds,
    IReadOnlyList<BlockReply> Blocks);

/// <summary>One block of the status.</summary>
/// <param name="Id">Its id.</param>
/// <param name="StartAt">Its planned start.</param>
/// <param name="EndAt">Its end.</param>
/// <param name="News">Whether it has news.</param>
/// <param name="Pairs">Whether it has sentence pairs.</param>
/// <param name="Shows">The feed ids of its shows; empty for a repeat.</param>
/// <param name="Repeats">The id of the block whose episodes it repeats; else null.</param>
/// <param name="State">Its state.</param>
/// <param name="Reason">The reason of its block-level record; null without one.</param>
/// <param name="FilledSeconds">The seconds of fill that played in it.</param>
/// <param name="Segments">The result of each segment; null when unknown.</param>
internal sealed record BlockReply(
    string Id,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    bool News,
    bool Pairs,
    IReadOnlyList<string> Shows,
    string? Repeats,
    BlockState State,
    AsRunReason? Reason,
    double FilledSeconds,
    IReadOnlyList<SegmentReply>? Segments);

/// <summary>The result of one segment.</summary>
/// <param name="Kind">The segment.</param>
/// <param name="Status">Its status.</param>
/// <param name="Reason">Its reason, or null.</param>
internal sealed record SegmentReply(SegmentKind Kind, SegmentStatus Status, SegmentReason? Reason);

/// <summary>The archive of episode files of the status. A value whose files or store cannot be read is null.</summary>
/// <param name="UsedBytes">The size of all episode files, part files included.</param>
/// <param name="LimitBytes">The storage limit.</param>
/// <param name="Episodes">The number of episode files.</param>
/// <param name="StockHours">The hours of the stock, to one decimal.</param>
internal sealed record ArchiveReply(long? UsedBytes, long LimitBytes, int? Episodes, double? StockHours);

/// <summary>One configured show of the status.</summary>
/// <param name="FeedId">The feed id of the show.</param>
/// <param name="Kind">Its kind.</param>
/// <param name="HasPlayed">Whether any run, a development run included, has played an episode of it; without that a lasting show takes no turn.</param>
/// <param name="LastAiredAt">Its last airing in a scheduled programme; null when it never aired.</param>
/// <param name="LostEpisodes">The number of its episodes that were requested and have no file record, a download that runs included; null when its store cannot be read.</param>
internal sealed record ShowReply(string FeedId, ShowKind Kind, bool HasPlayed, DateTimeOffset? LastAiredAt, int? LostEpisodes);

/// <summary>The dependency health of the status.</summary>
/// <param name="Speech">The speech host.</param>
/// <param name="Writer">The writer host.</param>
/// <param name="ModelServer">The writer's model server.</param>
/// <param name="Translator">The writer host that only translates; null without the feed of Japanese headlines.</param>
/// <param name="TranslatorModelServer">The model server of the translator; null without the feed of Japanese headlines.</param>
/// <param name="Feeds">The fetch state of each feed.</param>
/// <param name="EnclosureHosts">The fetch state of each enclosure host.</param>
internal sealed record HealthReply(
    SpeechHealth Speech,
    WriterHealth Writer,
    ModelServerState ModelServer,
    WriterHealth? Translator,
    ModelServerState? TranslatorModelServer,
    IReadOnlyList<FeedHealth> Feeds,
    IReadOnlyList<EnclosureHostHealth> EnclosureHosts);
