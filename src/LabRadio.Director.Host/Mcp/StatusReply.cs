// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Writer;

namespace LabRadio.Director.Host.Mcp;

/// <summary>The health of the writer's model server, as the writer host reports it. On the wire each is its snake_case name.</summary>
internal enum ModelServerState
{
    /// <summary>The model server is ready.</summary>
    Ready,

    /// <summary>The model server gave the writer host no answer, or one that is not ready.</summary>
    Unreachable,

    /// <summary>The writer host answers from its corpus only and asks no model server.</summary>
    NotUsed,

    /// <summary>The writer host is not ready, so it did not say.</summary>
    Unknown,
}

/// <summary>The reply of <c>status</c>.</summary>
/// <param name="SchemaVersion">The reply schema version.</param>
/// <param name="Programme">The current programme, else the day's scheduled programme; null only before the first programme.</param>
/// <param name="Playout">The playout state.</param>
/// <param name="Mute">The mute state.</param>
/// <param name="Health">The dependency health.</param>
/// <param name="GateDrops">The gate drop rates.</param>
internal sealed record StatusReply(int SchemaVersion, ProgrammeReply? Programme, PlayoutState Playout, MuteState Mute, HealthReply Health, GateDrops GateDrops);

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

/// <summary>The dependency health of the status.</summary>
/// <param name="Speech">The speech host.</param>
/// <param name="Writer">The writer host.</param>
/// <param name="ModelServer">The writer's model server.</param>
/// <param name="Feeds">The fetch state of each feed.</param>
/// <param name="EnclosureHosts">The fetch state of each enclosure host.</param>
internal sealed record HealthReply(SpeechHealth Speech, WriterHealth Writer, ModelServerState ModelServer, IReadOnlyList<FeedHealth> Feeds, IReadOnlyList<EnclosureHostHealth> EnclosureHosts);
