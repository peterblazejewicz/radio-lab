// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Writer;

namespace LabRadio.Director.Host.Mcp;

/// <summary>The reply of <c>status</c>.</summary>
/// <param name="SchemaVersion">The reply schema version.</param>
/// <param name="Programme">The current programme, else the day's scheduled programme; null only before the first programme.</param>
/// <param name="Playout">The playout state.</param>
/// <param name="Mute">The mute state.</param>
/// <param name="Health">The dependency health.</param>
/// <param name="GateDrops">The gate drop rates.</param>
/// <param name="Archive">The archive of episode files.</param>
/// <param name="Shows">The configured shows, in list order.</param>
internal sealed record StatusReply(
    int SchemaVersion,
    ProgrammeReply? Programme,
    PlayoutState Playout,
    MuteState Mute,
    HealthReply Health,
    GateDrops GateDrops,
    ArchiveReply Archive,
    IReadOnlyList<ShowReply> Shows);

/// <summary>The programme of the status.</summary>
/// <param name="ProgrammeId">The programme.</param>
/// <param name="Development">Whether it is a development run.</param>
/// <param name="StartAt">Its start.</param>
/// <param name="HardOutAt">Its hard out.</param>
/// <param name="Phase">Its phase.</param>
/// <param name="SkipReason">The programme-level reason when skipped; else null.</param>
/// <param name="Segments">The result of each segment; null when unknown.</param>
internal sealed record ProgrammeReply(
    string ProgrammeId,
    bool Development,
    DateTimeOffset StartAt,
    DateTimeOffset HardOutAt,
    StatusPhase Phase,
    AsRunReason? SkipReason,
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
