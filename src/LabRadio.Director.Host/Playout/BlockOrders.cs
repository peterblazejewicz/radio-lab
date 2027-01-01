// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Playout;

/// <summary>The running order and the fill order of one block, with what its records say of them.</summary>
/// <param name="blockId">The id of the block.</param>
/// <param name="store">The running-order store.</param>
/// <param name="asRun">The as-run log service.</param>
/// <param name="index">The index of the as-run log.</param>
/// <param name="time">The clock.</param>
/// <param name="reports">The reports of the work for the block.</param>
/// <param name="isPreparing">Whether the preparation of a block runs, by its id.</param>
/// <param name="logger">The logger of playout.</param>
internal sealed class BlockOrders(
    string blockId,
    RunningOrderStore store,
    AsRunLog asRun,
    AsRunIndex index,
    TimeProvider time,
    NewsroomReports reports,
    Func<string, bool> isPreparing,
    ILogger logger)
{
    /// <summary>Gets the records of the block at the last read.</summary>
    public IReadOnlyList<AsRunEntry> Records { get; private set; } = [];

    /// <summary>Gets the <c>ended</c> record of each entry that has one, at the last read.</summary>
    public Dictionary<int, AsRunEntry> Ended { get; private set; } = [];

    /// <summary>Gets the running order; null while it is not there, and when the block has a record of its own, so that nothing of it airs.</summary>
    public RunningOrder? Planned
    {
        get => this.IsGivenUp ? null : field;
        private set;
    }

    /// <summary>Gets or sets the fill order; null when the block has none.</summary>
    public RunningOrder? Fill { get; set; }

    /// <summary>Gets a value indicating whether the block has its running order or a record that says why it has none; else it is late.</summary>
    public bool IsKnown => this.Planned is not null || this.IsGivenUp;

    /// <summary>Gets a value indicating whether an entry of the running order has a record.</summary>
    public bool HasPlannedRecord => this.Records.Any(r => r.EntryIndex < RunningOrder.FillIndexBase);

    /// <summary>Gets a value indicating whether an ident of the block has played, planned or not.</summary>
    public bool HasPlayedIdent => this.Records.Any(r => r.Kind == EntryKind.Ident && r.Outcome == AsRunOutcome.Played);

    /// <summary>Gets a value indicating whether the sign-off of the block has ended, whatever its outcome: it airs once.</summary>
    public bool HasSignedOff => this.Records.Any(r => r.Kind == EntryKind.SignOff && r.Event == AsRunEvent.Ended);

    /// <summary>Gets or sets a value indicating whether nothing of a running order airs: it is unreadable, or the block has a record of its own.</summary>
    private bool IsGivenUp
    {
        get => field || this.Records.Any(r => r.IsProgrammeLevel);
        set;
    }

    /// <summary>
    /// Reads the fill order and, as <see cref="ReadAsync"/>, the running order. A fill order that cannot be read is logged and counts as none.
    /// </summary>
    /// <param name="cancellationToken">The caller's token; it does not cancel a record.</param>
    /// <returns>A task that completes when both are read.</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        this.ReadRecords();
        try
        {
            this.Fill = await store.ReadFillAsync(blockId, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "The fill order is unreadable; it does not go on.");
        }

        if (this.Fill is { } fill)
        {
            await this.EndInterruptedAsync(fill).ConfigureAwait(false);
        }

        await this.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the records, and the running order when it was not there and the preparation has ended. One that cannot be read gets a
    /// block-level <c>running_order_unreadable</c>. Content that a crash cut gets its <c>interrupted</c> record.
    /// </summary>
    /// <param name="cancellationToken">The caller's token; it does not cancel a record.</param>
    /// <returns>A task that completes when they are read.</returns>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        this.ReadRecords();
        if (this.IsKnown || isPreparing(blockId))
        {
            return;
        }

        try
        {
            this.Planned = await store.ReadAsync(blockId, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "The running order is unreadable; nothing of it airs.");

            // The start time is in the file that cannot be read, so the record carries the time of the read.
            this.IsGivenUp = true;
            if (await asRun.RecordProgrammeSkipAsync(blockId, time.GetUtcNow(), AsRunReason.RunningOrderUnreadable, CancellationToken.None).ConfigureAwait(false))
            {
                reports.Fail(PersonaId.Playout);
            }
        }

        if (this.Planned is { } planned)
        {
            await this.EndInterruptedAsync(planned).ConfigureAwait(false);
        }

        this.ReadRecords();
    }

    /// <summary>
    /// Ends the block: each entry without an <c>ended</c> record gets one. A running order of which no entry has a record gets one record
    /// for the block instead.
    /// </summary>
    /// <param name="reason">Why the block ends.</param>
    /// <returns>A task that completes when the records are written.</returns>
    public async Task CloseAsync(AsRunReason reason)
    {
        this.ReadRecords();
        if (this.Planned is { } planned)
        {
            if (this.HasPlannedRecord)
            {
                await this.SkipUnrecordedAsync(planned, reason).ConfigureAwait(false);
            }
            else
            {
                await asRun.RecordProgrammeSkipAsync(blockId, planned.StartAt, reason, CancellationToken.None).ConfigureAwait(false);
            }
        }

        if (this.Fill is { } fill)
        {
            await this.SkipUnrecordedAsync(fill, reason).ConfigureAwait(false);
        }
    }

    /// <summary>Whether an entry is content, which plays at most once; every other kind is a continuity phrase, which plays again when it was cut.</summary>
    /// <param name="kind">The kind of the entry.</param>
    /// <returns>True for content.</returns>
    public static bool IsContentKind(EntryKind kind) => kind is EntryKind.NewsItem or EntryKind.PairJapanese or EntryKind.PairEnglish or EntryKind.Episode or EntryKind.Story;

    /// <summary>Whether an <c>ended</c> record is that of content that a crash or a stop of the host cut.</summary>
    /// <param name="ended">The <c>ended</c> record.</param>
    /// <returns>True for cut content.</returns>
    public static bool IsCut(AsRunEntry ended) =>
        IsContentKind(ended.Kind) && (ended.Outcome == AsRunOutcome.Interrupted || ended.Reason == AsRunReason.Shutdown);

    /// <summary>
    /// Whether an <c>ended</c> record breaks its unit, so that the open entries of the unit do not play: the record of an entry that did
    /// not play, except a link, cut content, and a phrase that did not air because the ident had not played. An entry skipped
    /// <c>unit_incomplete</c> breaks nothing itself: it follows the one that did, or a cut Japanese sentence.
    /// </summary>
    /// <param name="ended">The <c>ended</c> record.</param>
    /// <returns>True when it does.</returns>
    public static bool Breaks(AsRunEntry ended) =>
        ended.Outcome != AsRunOutcome.Played
        && ended.Reason is not (AsRunReason.UnitIncomplete or AsRunReason.IdentUnavailable)
        && ended.Kind != EntryKind.Link
        && !IsCut(ended);

    /// <summary>
    /// Ends each entry of a running order or a fill order that has not ended, in index order: <c>ident_unavailable</c> when no ident of the
    /// block played, <c>unit_incomplete</c> in a broken unit, else for the reason why the block ends; a cut phrase is <c>interrupted</c>
    /// instead. An ident entry gets the reason why the block ends. When that is a pause or the sink and an ident is still open, the same kept
    /// the entries after it off the air. The writes are not cancellable, so the block ends with one <c>ended</c> record per entry.
    /// </summary>
    /// <param name="order">The running order or the fill order.</param>
    /// <param name="passed">Why the block ends.</param>
    /// <returns>A task that completes when the records are written.</returns>
    public async Task SkipUnrecordedAsync(RunningOrder order, AsRunReason passed)
    {
        bool identCut = passed != AsRunReason.HardOut && order.Entries.Any(e => e.Kind == EntryKind.Ident && !this.Ended.ContainsKey(e.Index));
        HashSet<int> brokenUnits = [.. order.Entries.Where(e => this.Ended.TryGetValue(e.Index, out AsRunEntry? record) && Breaks(record)).Select(e => e.Unit)];
        foreach (RunningOrderEntry entry in order.Entries.Where(e => !this.Ended.ContainsKey(e.Index)).OrderBy(e => e.Index))
        {
            AsRunReason reason = !this.HasPlayedIdent && !identCut && entry.Kind != EntryKind.Ident ? AsRunReason.IdentUnavailable
                : brokenUnits.Contains(entry.Unit) ? AsRunReason.UnitIncomplete
                : passed;
            await this.SkipAsync(order, entry, reason).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ends an open entry that does not play: <c>skipped</c> with the reason, or <c>interrupted</c> with no reason when an earlier session
    /// started it, so it was cut and can no longer play again. The write is not cancellable.
    /// </summary>
    /// <param name="order">The running order or the fill order that has the entry.</param>
    /// <param name="entry">The entry.</param>
    /// <param name="reason">Why it does not play.</param>
    /// <returns>A task that completes when the record is written.</returns>
    public Task SkipAsync(RunningOrder order, RunningOrderEntry entry, AsRunReason reason) =>
        this.Records.Any(r => r.EntryIndex == entry.Index && r.Event == AsRunEvent.Started)
            ? asRun.RecordEntryAsync(order, entry, AsRunOutcome.Interrupted, null, CancellationToken.None)
            : asRun.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, reason, CancellationToken.None);

    /// <summary>
    /// Ends the content that a crash cut, which has a <c>started</c> and no <c>ended</c> record: outcome <c>interrupted</c>, no reason and
    /// the time of the write. The English sentence of a cut Japanese one, cut by a crash or a stop, is skipped <c>unit_incomplete</c>. A cut
    /// phrase stays open, because it can play again. The writes are not cancellable.
    /// </summary>
    private async Task EndInterruptedAsync(RunningOrder order)
    {
        ILookup<int?, AsRunEvent> events = this.Records.ToLookup(r => r.EntryIndex, r => r.Event);
        HashSet<int?> cut = [.. this.Records.Where(IsCut).Select(r => r.EntryIndex)];
        foreach (RunningOrderEntry entry in order.Entries.Where(e => !events[e.Index].Contains(AsRunEvent.Ended)).OrderBy(e => e.Index))
        {
            if (IsContentKind(entry.Kind) && events[entry.Index].Contains(AsRunEvent.Started))
            {
                await asRun.RecordEntryAsync(order, entry, AsRunOutcome.Interrupted, null, CancellationToken.None).ConfigureAwait(false);
                cut.Add(entry.Index);
            }
            else if (entry.Kind == EntryKind.PairEnglish && cut.Contains(entry.Index - 1))
            {
                await asRun.RecordEntryAsync(order, entry, AsRunOutcome.Skipped, AsRunReason.UnitIncomplete, CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private void ReadRecords()
    {
        this.Records = index.RecordsOf(blockId);
        this.Ended = this.Records.Where(r => !r.IsProgrammeLevel && r.Event == AsRunEvent.Ended)
            .GroupBy(r => r.EntryIndex!.Value).ToDictionary(g => g.Key, g => g.Last());
    }
}
