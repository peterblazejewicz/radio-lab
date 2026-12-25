// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Mcp;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Writer;

namespace LabRadio.Director.Host.Station;

/// <summary>Builds the station status: the current programme, playout, mute, the two health probes run at once, fetch health and gate drops.</summary>
/// <param name="current">The current-programme resolver.</param>
/// <param name="playout">The playout service.</param>
/// <param name="mute">The mute control.</param>
/// <param name="speech">The speech readiness check.</param>
/// <param name="writer">The writer readiness check, which also gives the state of the model server.</param>
/// <param name="fetch">The fetch health.</param>
/// <param name="drops">The gate drop rates.</param>
internal sealed class StationStatus(
    CurrentProgrammeResolver current,
    PlayoutService playout,
    MuteControl mute,
    SpeechReadiness speech,
    WriterReadiness writer,
    FetchHealth fetch,
    GateDropRates drops)
{
    /// <summary>Builds the status.</summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The reply.</returns>
    public async Task<StatusReply> ReadAsync(CancellationToken cancellationToken)
    {
        // Both probes run at once, so the reply waits at most the longer of their two timeouts.
        Task<SpeechHealth> speechHealth = speech.CheckAsync(cancellationToken);
        Task<(WriterHealth Writer, ModelServerState ModelServer)> writerHealth = writer.CheckAsync(cancellationToken);
        await Task.WhenAll(speechHealth, writerHealth).ConfigureAwait(false);
        CurrentProgramme programme = await current.ResolveAsync(cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<FeedHealth> feeds, IReadOnlyList<EnclosureHostHealth> hosts) = await fetch.ReadAsync(cancellationToken).ConfigureAwait(false);

        // This version of the reply has no field for the writer host, so a model server that is not known to be ready is unreachable.
        ModelServerState modelServer = (await writerHealth.ConfigureAwait(false)).ModelServer == ModelServerState.Ready ? ModelServerState.Ready : ModelServerState.Unreachable;
        HealthReply health = new(await speechHealth.ConfigureAwait(false), modelServer, feeds, hosts);
        return new StatusReply(StationTools.SchemaVersion, ProgrammeOf(programme), playout.State, mute.State, health, drops.Read());
    }

    /// <summary>The programme of the reply; null before the first programme.</summary>
    private static ProgrammeReply? ProgrammeOf(CurrentProgramme programme) =>
        programme.ProgrammeId is not { } id
            ? null
            : new ProgrammeReply(
                id,
                ProgrammeIds.IsDevelopment(id),
                programme.StartAt!.Value,
                programme.HardOutAt!.Value,
                programme.Phase!.Value,
                programme.SkipReason,
                programme.Segments is { } summary ? [.. summary.Segments.Select(s => new SegmentReply(s.Kind, s.Status, s.Reason))] : null);
}
