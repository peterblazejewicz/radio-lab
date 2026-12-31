// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Continuity;
using LabRadio.Director.Host.News;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Pairs;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Stories;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;
using Microsoft.Extensions.Options;

namespace LabRadio.Director.Host.Playout;

/// <summary>
/// Fills the gaps that playout finds while a block airs, one piece at a time, by the choice that also fills the plan of a block. Each piece
/// is in the fill order of its block before the caller gets it, so it is on disk before it plays and no other block takes its content. It
/// works with what is stored: it sends no request, also none to the speech host.
/// </summary>
/// <param name="orders">The store of the fill orders.</param>
/// <param name="reservations">What the blocks hold.</param>
/// <param name="episodes">The episode stores.</param>
/// <param name="stories">The list of the recorded stories.</param>
/// <param name="pool">The pool of sentence pairs.</param>
/// <param name="asRun">The index of the as-run log.</param>
/// <param name="phrases">The fixed phrases of the station.</param>
/// <param name="feeds">The feed list, which gives the lasting shows.</param>
/// <param name="director">The director settings: the lead-in and the play margin.</param>
/// <param name="programme">The programme settings: the gap after an entry.</param>
/// <param name="playout">The playout settings: the gains and the gap after which a lead-in is due.</param>
/// <param name="newsroom">The status of the newsroom, which takes the reports of each piece.</param>
internal sealed class GapFiller(
    RunningOrderStore orders,
    Reservations reservations,
    EpisodeStore episodes,
    StoryStore stories,
    PairPool pool,
    AsRunIndex asRun,
    StationPhrases phrases,
    IOptions<FeedListSettings> feeds,
    IOptions<DirectorSettings> director,
    IOptions<ProgrammeSettings> programme,
    IOptions<PlayoutSettings> playout,
    NewsroomStatus newsroom)
{
    /// <summary>Finds the recording of the ident or of the sign-off for a block whose running order does not have it.</summary>
    /// <param name="kind">The ident or the sign-off.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The entry, with no numbers and not as fill; null when there is no recording.</returns>
    public async Task<RunningOrderEntry?> FindAsync(EntryKind kind, CancellationToken cancellationToken)
    {
        (string text, TimeSpan gapAfter) = kind == EntryKind.Ident ? (RunningOrderExecutor.Ident, programme.Value.EntryGap) : (RunningOrderExecutor.SignOff, TimeSpan.Zero);
        return await phrases.FindAsync(text, cancellationToken).ConfigureAwait(false) is { } recording
            ? new RunningOrderEntry(0, 0, kind, recording.Id, recording.Seconds, gapAfter.TotalSeconds, playout.Value.GainOf(kind, showGainDb: 0), text, null, [])
            : null;
    }

    /// <summary>Chooses the next piece of fill and adds it to the fill order of its block.</summary>
    /// <param name="gap">The time to fill, that of the ident not included.</param>
    /// <param name="ident">The ident that plays before the piece and is added with it; null for none.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The fill order, which ends with the piece; null when nothing fits.</returns>
    public async Task<RunningOrder?> FillAsync(FillGap gap, RunningOrderEntry? ident, CancellationToken cancellationToken)
    {
        NewsroomReports reports = newsroom.For(gap.Block.Id);
        FillMaterial material = await FillMaterial.ReadAsync(gap.Block.Id, feeds.Value, episodes, stories, pool, asRun, cancellationToken).ConfigureAwait(false);

        // An episode file is read whole for its check, and other blocks can claim meanwhile, so the choice is then made again.
        Dictionary<string, bool> files = new(StringComparer.Ordinal);

        // The index is read once, here, and not under the lock of the claims for each text.
        Func<string, PhraseEntry?> find = await phrases.ReadFinderAsync(cancellationToken).ConfigureAwait(false);

        // What was looked for: null when there is none.
        Dictionary<string, PhraseEntry?> recordings = new(StringComparer.Ordinal);
        FillChoice choice = new(director, programme, playout, IsIntactAsync, FindRecordingAsync);
        string? toCheck;
        RunningOrder? fill;
        do
        {
            toCheck = null;
            fill = await reservations.AddFillAsync(gap.Block, AddAsync, cancellationToken).ConfigureAwait(false);
            if (toCheck is not null)
            {
                files[toCheck] = await episodes.IsIntactAsync(toCheck, reports, cancellationToken).ConfigureAwait(false);
            }
        }
        while (toCheck is not null);

        return fill;

        Task<bool> IsIntactAsync(string sha256, CancellationToken token)
        {
            if (files.TryGetValue(sha256, out bool isIntact))
            {
                // A preparation can have freed the file since its check.
                return Task.FromResult(isIntact && episodes.IsStored(sha256));
            }

            toCheck = sha256;
            return Task.FromResult(true);
        }

        Task<PhraseEntry?> FindRecordingAsync(string text, CancellationToken token)
        {
            if (!recordings.TryGetValue(text, out PhraseEntry? recording))
            {
                recording = recordings[text] = find(text);
            }

            return Task.FromResult(recording);
        }

        async Task<RunningOrder?> AddAsync(HeldChoices held)
        {
            IReadOnlyList<RunningOrderEntry>? piece = await choice.ChooseAsync(gap, material, held, new Choices([], [], [], [], Downloads: 0), cancellationToken).ConfigureAwait(false);
            if (piece is null || toCheck is not null)
            {
                return null;
            }

            using PersonaWork continuity = reports.Begin(PersonaId.Continuity);
            RunningOrder added = await orders.AddFillAsync(gap.Block, ident is null ? [piece] : [[ident], piece], cancellationToken).ConfigureAwait(false);
            FillChoice.ReportSupply(piece, reports);
            continuity.Add(1);
            continuity.Done();
            return added;
        }
    }
}
