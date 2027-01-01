// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Podcast;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Storage;

namespace LabRadio.Director.Host.Programme;

/// <summary>An episode that a block chose or whose entry its running order has.</summary>
/// <param name="FeedId">The feed id of the show.</param>
/// <param name="EpisodeId">The episode id.</param>
internal sealed record ChosenEpisode(string FeedId, string EpisodeId);

/// <summary>What one block chose.</summary>
/// <param name="Items">The ids of the news items and of the Japanese headlines.</param>
/// <param name="Pairs">The ids of the sentence pairs.</param>
/// <param name="Episodes">The episodes, in the order in which they were chosen.</param>
/// <param name="Stories">The ids of the recorded stories.</param>
/// <param name="Downloads">The enclosure requests of the preparation, those before a restart included.</param>
internal sealed record Choices(IReadOnlyList<string> Items, IReadOnlyList<string> Pairs, IReadOnlyList<ChosenEpisode> Episodes, IReadOnlyList<string> Stories, int Downloads);

/// <summary>An episode that a block holds.</summary>
/// <param name="BlockId">The id of the block.</param>
/// <param name="Episode">The episode.</param>
internal sealed record HeldEpisode(string BlockId, ChosenEpisode Episode);

/// <summary>What the blocks hold at the moment of a question; for a choice, what the other blocks hold.</summary>
/// <param name="Items">The ids of the news items and of the Japanese headlines.</param>
/// <param name="Pairs">The ids of the sentence pairs.</param>
/// <param name="Episodes">The episodes, each with its block.</param>
/// <param name="Stories">The ids of the recorded stories.</param>
/// <param name="Day">
/// The blocks of the broadcast day, that of a choice included, with what each does with its episodes; for a development run its own blocks.
/// </param>
internal sealed record HeldChoices(
    IReadOnlySet<string> Items,
    IReadOnlySet<string> Pairs,
    IReadOnlyList<HeldEpisode> Episodes,
    IReadOnlySet<string> Stories,
    IReadOnlyList<BlockEpisodes> Day);

/// <summary>The choice file of a block in preparation.</summary>
/// <param name="BlockId">The id of the block.</param>
/// <param name="Block">The block as it was when the preparation started.</param>
/// <param name="Items">The ids of the news items and of the Japanese headlines.</param>
/// <param name="Pairs">The ids of the sentence pairs.</param>
/// <param name="Episodes">The episodes, in the order in which they were chosen.</param>
/// <param name="Downloads">The enclosure requests of the preparation.</param>
internal sealed record ChoiceFile(
    string BlockId,
    PreparedBlock Block,
    IReadOnlyList<string> Items,
    IReadOnlyList<string> Pairs,
    IReadOnlyList<ChosenEpisode> Episodes,
    int Downloads);

/// <summary>The part of a block that decides whether its choices are still of use.</summary>
/// <param name="EndAt">The end of the block.</param>
/// <param name="News">Whether the block has news.</param>
/// <param name="Pairs">Whether the block has sentence pairs.</param>
/// <param name="Shows">The feed ids of its shows.</param>
/// <param name="Repeats">The id of the block that it repeats; null for none.</param>
internal sealed record PreparedBlock(DateTimeOffset EndAt, bool News, bool Pairs, IReadOnlyList<string> Shows, string? Repeats);

/// <summary>
/// What the blocks hold: the news items, sentence pairs, episodes and stories that no other block may take. A block holds what its choice file
/// names until its running order is written, then what the entries of its running order name, until it ends. Beside that it holds what its
/// fill order names, until the end that the timetable gives it, also against its own preparation. One lock covers a choice from the
/// reading of what is held to the write of the choice file or of the fill order, so two that choose at the same moment share nothing. The
/// first question after a start reads the running orders, the fill orders and the choice files of the blocks that have not ended.
/// </summary>
/// <param name="paths">The state-root layout.</param>
/// <param name="orders">The running orders.</param>
/// <param name="asRun">The as-run log, which tells what a block has aired and whether it has ended.</param>
/// <param name="timetable">The blocks of a day.</param>
/// <param name="control">What may go on air: the blocks of the development run that is on.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The logger.</param>
internal sealed class Reservations(
    StateRootPaths paths,
    RunningOrderStore orders,
    AsRunIndex asRun,
    Timetable timetable,
    BroadcastControl control,
    TimeProvider time,
    ILogger<Reservations> logger) : IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>The fill order of each block that has one, by block id; one whose block has passed leaves at the next question.</summary>
    private readonly Dictionary<string, RunningOrder> _fill = new(StringComparer.Ordinal);

    /// <summary>What each block holds without its fill order, by block id; null until the first question has read the state root.</summary>
    private SortedDictionary<string, Choices>? _held;

    /// <summary>
    /// Writes the choice file at the start of a preparation. Choices and downloads of an earlier start of the same preparation stay.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="cancellationToken">The token of the preparation.</param>
    /// <returns>A task that completes when the file is written.</returns>
    /// <exception cref="IOException">The file cannot be written.</exception>
    public Task StartAsync(Block block, CancellationToken cancellationToken) =>
        this.ChooseAsync(block, (_, own) => Task.FromResult((own, true)), cancellationToken);

    /// <summary>Tells whether the choices of a preparation are known, so that its run can go on from a checkpoint.</summary>
    /// <param name="blockId">The id of the block.</param>
    /// <param name="cancellationToken">The token of the preparation.</param>
    /// <returns>True when they are; false when the choice file is missing or damaged.</returns>
    public async Task<bool> HasChoicesAsync(string blockId, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            this._held ??= await this.ReadAllAsync(cancellationToken).ConfigureAwait(false);
            return this._held.ContainsKey(blockId);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Lets a step of a preparation choose. The step gets what the other blocks hold and what its own block holds, and gives back what its
    /// own block holds from then on; it replaces only what it chooses itself. That is written to the choice file before this call returns.
    /// When the step or the write fails, the block goes on holding what it held before.
    /// </summary>
    /// <typeparam name="T">The type of the result of the step.</typeparam>
    /// <param name="block">The block.</param>
    /// <param name="choose">The choice: it reads local files at most, sends no request, and does not call this class.</param>
    /// <param name="cancellationToken">The token of the step.</param>
    /// <returns>The result of the step.</returns>
    /// <exception cref="IOException">The file cannot be written, or the state root cannot be read.</exception>
    public async Task<T> ChooseAsync<T>(Block block, Func<HeldChoices, Choices, Task<(Choices Own, T Result)>> choose, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SortedDictionary<string, Choices> all = this._held ??= await this.ReadAllAsync(cancellationToken).ConfigureAwait(false);
            HeldChoices held = await this.HeldAsync(all, block.Id, this.DayOf(block), cancellationToken).ConfigureAwait(false);
            (Choices own, T result) = await choose(held, all.GetValueOrDefault(block.Id) ?? new Choices([], [], [], [], Downloads: 0)).ConfigureAwait(false);
            ChoiceFile file = new(
                block.Id,
                new PreparedBlock(block.End, block.News, block.Pairs, block.Shows, block.Repeats),
                own.Items,
                own.Pairs,
                own.Episodes,
                own.Downloads);
            await AtomicFile.WriteJsonAsync(paths.Choices(block.Id), file, cancellationToken).ConfigureAwait(false);
            all[block.Id] = own;
            return result;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Lets playout choose fill for a block and add it to the fill order of the block, which is the claim: no choice file is written. The
    /// choice gets what all blocks hold, its own block included, because fill repeats nothing that the block airs or can still air as planned.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="add">
    /// The choice, which reads local files at most and does not call this class; it gives the fill order that it has written, or null when it
    /// adds nothing.
    /// </param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The fill order, or null.</returns>
    /// <exception cref="IOException">The file cannot be written, or the state root cannot be read.</exception>
    public async Task<RunningOrder?> AddFillAsync(Block block, Func<HeldChoices, Task<RunningOrder?>> add, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SortedDictionary<string, Choices> all = this._held ??= await this.ReadAllAsync(cancellationToken).ConfigureAwait(false);
            RunningOrder? fill = await add(await this.HeldAsync(all, chooserId: null, this.DayOf(block), cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            if (fill is not null)
            {
                this._fill[block.Id] = fill;
            }

            return fill;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Lets a caller that is no block read what all blocks hold, and act on it before the next choice: no block chooses until the reader has
    /// finished. It takes nothing and writes no choice file.
    /// </summary>
    /// <typeparam name="T">The type of the result of the reader.</typeparam>
    /// <param name="day">The broadcast day whose blocks the reader gets.</param>
    /// <param name="read">The reader: it sends no request and does not call this class.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The result of the reader.</returns>
    /// <exception cref="IOException">The state root cannot be read.</exception>
    public async Task<T> ReadAsync<T>(DateOnly day, Func<HeldChoices, Task<T>> read, CancellationToken cancellationToken)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SortedDictionary<string, Choices> all = this._held ??= await this.ReadAllAsync(cancellationToken).ConfigureAwait(false);
            return await read(await this.HeldAsync(all, chooserId: null, timetable.BlocksOf(day), cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Lets the entries of a written running order take the place of what the preparation of its block chose.</summary>
    /// <param name="order">The running order, already on disk.</param>
    /// <returns>A task that completes when the block holds what the order names.</returns>
    public Task OrderWrittenAsync(RunningOrder order) => this.ChangeAsync(held => held[order.ProgrammeId] = NamedBy(order));

    /// <summary>
    /// Frees what a block holds: it has ended, or its preparation has ended without a running order. What its fill order names stays held until
    /// the end of the block.
    /// </summary>
    /// <param name="blockId">The id of the block.</param>
    /// <returns>A task that completes when that is free.</returns>
    public Task ReleaseAsync(string blockId) => this.ChangeAsync(held => held.Remove(blockId));

    /// <inheritdoc/>
    public void Dispose() => this._lock.Dispose();

    /// <summary>The blocks of the broadcast day of a block; for a block of a development run those of the run.</summary>
    private IReadOnlyList<Block> DayOf(Block block) =>
        ProgrammeIds.IsDevelopment(block.Id) ? control.RunBlocks : timetable.BlocksOf(block.BroadcastDay);

    /// <summary>What a running order names. Both sentences of a pair name the pair.</summary>
    private static Choices NamedBy(RunningOrder order) =>
        new(
            [.. order.Entries.Where(e => e.Kind == EntryKind.NewsItem).SelectMany(e => e.RefIds)],
            [.. order.Entries.Where(e => e.Kind == EntryKind.PairJapanese).SelectMany(e => e.RefIds)],
            EpisodesOf(order.Entries),
            [.. order.Entries.Where(e => e.Kind == EntryKind.Story).SelectMany(e => e.RefIds)],
            Downloads: 0);

    private static ChosenEpisode[] EpisodesOf(IEnumerable<RunningOrderEntry> entries) =>
        [.. entries.Where(e => e.Kind == EntryKind.Episode).SelectMany(e => e.RefIds, (e, episodeId) => new ChosenEpisode(e.FeedId!, episodeId))];

    /// <summary>Changes what is held. Before the first question there is nothing to change: that question reads the changed state root.</summary>
    private async Task ChangeAsync(Action<SortedDictionary<string, Choices>> change)
    {
        await this._lock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (this._held is not null)
            {
                change(this._held);
            }
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Reads what every block that has not ended holds: by its running order, or by its choice file while it has none. The running order of an
    /// earlier build, or of a development run that is not on any more, holds nothing: playout does not go on with it after a start. A damaged
    /// file holds nothing: playout ends the block of such a running order, and the block of such a choice file starts its choices again.
    /// </summary>
    private async Task<SortedDictionary<string, Choices>> ReadAllAsync(CancellationToken cancellationToken)
    {
        SortedDictionary<string, Choices> held = new(StringComparer.Ordinal);
        HashSet<string> written = [.. orders.ProgrammeIds()];
        HashSet<string> run = [.. control.RunBlocks.Select(b => b.Id)];
        foreach (string id in written.Where(id => (ProgrammeIds.IsBlock(id) || run.Contains(id)) && !asRun.HasEnded(id, order: null)))
        {
            if (await this.ReadOrderAsync(id, orders.ReadAsync, cancellationToken).ConfigureAwait(false) is { } order && !asRun.HasEnded(id, order))
            {
                held.Add(id, NamedBy(order));
            }
        }

        foreach (string id in orders.FillIds())
        {
            if (await this.ReadOrderAsync(id, orders.ReadFillAsync, cancellationToken).ConfigureAwait(false) is { } fill)
            {
                this._fill[id] = fill;
            }
        }

        string[] folders = Directory.Exists(paths.Checkpoints) ? Directory.GetDirectories(paths.Checkpoints) : [];
        foreach (string id in folders.Select(folder => Path.GetFileName(folder)).Where(id => !written.Contains(id) && !asRun.HasEnded(id, order: null)))
        {
            try
            {
                if (await AtomicFile.ReadJsonAsync<ChoiceFile>(paths.Choices(id), cancellationToken).ConfigureAwait(false) is { } file && file.Block.EndAt > time.GetUtcNow())
                {
                    // Only the fill has stories, and the step that adds it chooses it again.
                    held.Add(id, new Choices(file.Items, file.Pairs, file.Episodes, [], file.Downloads));
                }
            }
            catch (JsonException ex)
            {
                logger.LogWarning("Choices of {BlockId} not readable ({Failure}); the block starts them again.", id, ex.GetType().Name);
            }
        }

        return held;
    }

    /// <summary>
    /// What all blocks hold but the one that chooses, with what every fill order names, and what the blocks of a day do with their episodes.
    /// </summary>
    private async Task<HeldChoices> HeldAsync(SortedDictionary<string, Choices> all, string? chooserId, IReadOnlyList<Block> day, CancellationToken cancellationToken)
    {
        foreach ((string blockId, RunningOrder fill) in this._fill)
        {
            if (fill.HardOutAt <= time.GetUtcNow())
            {
                this._fill.Remove(blockId);
            }
        }

        KeyValuePair<string, Choices>[] others = [.. all.Where(h => h.Key != chooserId), .. this._fill.Select(f => KeyValuePair.Create(f.Key, NamedBy(f.Value)))];
        return new HeldChoices(
            others.SelectMany(h => h.Value.Items).ToHashSet(StringComparer.Ordinal),
            others.SelectMany(h => h.Value.Pairs).ToHashSet(StringComparer.Ordinal),
            [.. others.SelectMany(h => h.Value.Episodes, (h, episode) => new HeldEpisode(h.Key, episode))],
            others.SelectMany(h => h.Value.Stories).ToHashSet(StringComparer.Ordinal),
            await this.DayAsync(day, all, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// What the blocks of a day do with their episodes. A repeat takes those of the running order of its block without what is a fill there,
    /// or before that order those that the block has chosen.
    /// </summary>
    private async Task<IReadOnlyList<BlockEpisodes>> DayAsync(IReadOnlyList<Block> blocks, SortedDictionary<string, Choices> held, CancellationToken cancellationToken)
    {
        List<BlockEpisodes> day = [];
        foreach (Block block in blocks)
        {
            IReadOnlyList<ChosenEpisode> own = held.GetValueOrDefault(block.Id)?.Episodes ?? [];
            RunningOrder? order = await this.ReadOrderAsync(block.Id, orders.ReadAsync, cancellationToken).ConfigureAwait(false);
            day.Add(new BlockEpisodes(
                block,
                asRun.RecordsOf(block.Id),
                [.. own, .. EpisodesOf(this._fill.GetValueOrDefault(block.Id)?.Entries ?? [])],
                order is null ? own : EpisodesOf(order.Entries.Where(e => !e.Fill))));
        }

        return day;
    }

    /// <summary>Reads a running order or a fill order; one that cannot be read is logged and gives null.</summary>
    private async Task<RunningOrder?> ReadOrderAsync(string blockId, Func<string, CancellationToken, Task<RunningOrder?>> read, CancellationToken cancellationToken)
    {
        try
        {
            return await read(blockId, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            logger.LogWarning("Running order of {BlockId} not readable ({Failure}); it holds nothing.", blockId, ex.GetType().Name);
            return null;
        }
    }
}
