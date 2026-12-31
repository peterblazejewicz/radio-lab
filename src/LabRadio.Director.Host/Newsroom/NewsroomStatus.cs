// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>What a persona does.</summary>
internal enum WorkState
{
    /// <summary>It has not worked since the last reset.</summary>
    Waiting,

    /// <summary>At least one piece of its work is open.</summary>
    Working,

    /// <summary>No piece is open, and none has failed since the last reset.</summary>
    Done,

    /// <summary>No piece is open, and at least one has failed since the last reset.</summary>
    Failed,
}

/// <summary>The state of one persona, as a client gets it.</summary>
/// <param name="Id">The persona.</param>
/// <param name="Name">The name on its card.</param>
/// <param name="State">What it does.</param>
/// <param name="StartedAt">The start of the first piece of its present or last work; null while it waits.</param>
/// <param name="Count">What it has passed on since the last reset.</param>
/// <param name="Block">
/// The id of the block that its present or last work belongs to: of several pieces the one that began last. Empty while it waits and for work
/// that belongs to no block.
/// </param>
internal sealed record PersonaState(PersonaId Id, string Name, WorkState State, DateTimeOffset? StartedAt, int Count, string Block);

/// <summary>
/// The states of all personas, made from what the working code reports of each piece of work. They are kept in memory only. A report never
/// blocks its caller and never throws: a fault in here loses the report and gives one log line with the type of the fault.
/// </summary>
internal sealed class NewsroomStatus
{
    /// <summary>The personas whose work is the preparation of a block, or can be a part of it. The one that reads the feeds is not here: its next piece resets it.</summary>
    private static readonly PersonaId[] s_ofPreparation =
    [
        PersonaId.ItemFilter,
        PersonaId.NewsWriting,
        PersonaId.Bulletin,
        PersonaId.StoryChoice,
        PersonaId.Continuity,
        PersonaId.Pronunciation,
        PersonaId.Recordings,
        PersonaId.Voice,
        PersonaId.JapaneseHeadlines,
        PersonaId.Translation,
        PersonaId.TranslationCheck,
        PersonaId.PodcastChoice,
    ];

    private readonly TimeProvider _time;
    private readonly ILogger<NewsroomStatus> _logger;
    private readonly Lock _lock = new();
    private readonly PersonaRecord[] _personas;
    private readonly List<NewsroomSubscription> _subscribers = [];
    private ImmutableArray<PersonaState> _states;

    /// <summary>Initializes a new instance of the <see cref="NewsroomStatus"/> class, in which every persona waits.</summary>
    /// <param name="cards">The cards of the personas.</param>
    /// <param name="time">The clock of the start times.</param>
    /// <param name="logger">The logger.</param>
    public NewsroomStatus(PersonaCards cards, TimeProvider time, ILogger<NewsroomStatus> logger)
    {
        this._time = time;
        this._logger = logger;
        this._personas = [.. cards.Cards.Select(card => new PersonaRecord(card))];
        this._states = [.. this._personas.Select(record => record.State)];
    }

    /// <summary>Gets the reports of work that belongs to no block: the reads of the feeds, the stock, the fixed phrases and the layout of a day.</summary>
    public NewsroomReports NoBlock => this.For(string.Empty);

    /// <summary>Gets the number of the subscribers that have not left.</summary>
    public int OpenStreams
    {
        get
        {
            lock (this._lock)
            {
                return this._subscribers.Count;
            }
        }
    }

    /// <summary>
    /// Subscribes to the states of all personas, in the order of their numbers: the present ones first, then those after each change, in the
    /// order in which the changes were made. Every subscriber gets the same changes in the same order.
    /// </summary>
    /// <returns>The subscription. Dispose it when the subscriber leaves.</returns>
    public NewsroomSubscription Subscribe()
    {
        NewsroomSubscription subscription = new(this);
        lock (this._lock)
        {
            subscription.Publish(this._states);
            this._subscribers.Add(subscription);
        }

        return subscription;
    }

    /// <summary>The reports of the work for one block. The steps of a preparation and of playout pass them on, so none of them forgets the block.</summary>
    /// <param name="blockId">The id of the block.</param>
    /// <returns>The reports.</returns>
    public NewsroomReports For(string blockId) => new(this, blockId);

    /// <summary>
    /// Starts the count of a new preparation for the personas of a preparation: one without an open piece waits again. One that works for a
    /// block, that of another preparation or the one on air, keeps its state and its count; one that works for no block works on with the
    /// count 0. The persona that reads the feeds is reset by its next piece instead, because the feeds are read before the preparation.
    /// </summary>
    public void ResetForPreparation()
    {
        this.Reset(s_ofPreparation);
        this.Report(PersonaId.FeedIntake, record => record.ResetWithTheNextPiece());
    }

    /// <summary>Starts the count of a block on air, as <see cref="ResetForPreparation"/> does it, for the personas of playout and of the as-run record.</summary>
    public void ResetForBlock() => this.Reset(PersonaId.Playout, PersonaId.AsRunRecord);

    /// <summary>Starts the count of a broadcast day, as <see cref="ResetForPreparation"/> does it, for the persona that lays out the day.</summary>
    public void ResetForDay() => this.Reset(PersonaId.Timetable);

    /// <summary>Begins a piece of work, for <see cref="NewsroomReports"/>.</summary>
    /// <param name="persona">The persona that works.</param>
    /// <param name="blockId">The id of its block; empty for none.</param>
    /// <param name="tentative">Whether the piece is undone, not failed, when the caller leaves it without a word.</param>
    /// <returns>The open piece.</returns>
    internal PersonaWork Begin(PersonaId persona, string blockId, bool tentative)
    {
        PersonaWork work = new(this, persona, tentative);
        this.Report(persona, record => record.Begin(work, blockId, this._time.GetUtcNow()));
        return work;
    }

    /// <summary>Begins a piece of work and ends it as failed, in one change, for <see cref="NewsroomReports"/>.</summary>
    /// <param name="persona">The persona that should have worked.</param>
    /// <param name="blockId">The id of its block; empty for none.</param>
    internal void Fail(PersonaId persona, string blockId) => this.Report(persona, record =>
    {
        PersonaWork work = new(this, persona, tentative: false);
        record.Begin(work, blockId, this._time.GetUtcNow());
        record.End(work, failed: true);
    });

    /// <summary>Takes one report of a piece of work.</summary>
    /// <param name="persona">The persona that works.</param>
    /// <param name="report">What the report does to the record of the persona.</param>
    internal void Report(PersonaId persona, Action<PersonaRecord> report) => this.Guard(() => this.Change(persona, report));

    /// <summary>Ends a subscription: it gets no more changes.</summary>
    /// <param name="subscription">The subscription.</param>
    internal void Leave(NewsroomSubscription subscription)
    {
        lock (this._lock)
        {
            this._subscribers.Remove(subscription);
        }
    }

    private void Reset(params PersonaId[] personas) => this.Guard(() => Array.ForEach(personas, persona => this.Change(persona, record => record.Reset())));

    /// <summary>
    /// Changes the record of one persona. Each new state passes here, inside the lock, and goes to every subscriber from here, so all changes
    /// have one order. A report that gives the same state, start time, count and block is no change.
    /// </summary>
    private void Change(PersonaId persona, Action<PersonaRecord> report)
    {
        int index = Array.FindIndex(this._personas, record => record.Id == persona);
        report(this._personas[index]);
        PersonaState state = this._personas[index].State;
        if (state != this._states[index])
        {
            this._states = this._states.SetItem(index, state);
            this._subscribers.ForEach(subscriber => subscriber.Publish(this._states));
        }
    }

    /// <summary>Runs a report in the lock and keeps every fault from the caller. The log line is written outside the lock: a log can be slow.</summary>
    private void Guard(Action report)
    {
        try
        {
            lock (this._lock)
            {
                report();
            }
        }
        catch (Exception ex)
        {
            try
            {
                this._logger.LogWarning("Newsroom status: one report is lost ({Failure}).", ex.GetType().Name);
            }
            catch (AggregateException)
            {
                // The logger throws this when a log provider fails, and the work that reported goes on also then.
            }
        }
    }

    /// <summary>
    /// What is kept of one persona. An undo only takes a piece out of the open ones, so nothing that an open piece did may reach what is kept of
    /// the ended ones before it ends. The resets number rounds: the count and the failures of a piece belong to a round, and the newest round
    /// in which a piece is open or has ended is the one that shows. The begins number the pieces: the block of the last one shows.
    /// </summary>
    internal sealed class PersonaRecord
    {
        private readonly PersonaState _waiting;
        private readonly Dictionary<PersonaWork, Piece> _open = [];

        /// <summary>The state from the ended pieces alone, its round, and the number of the last one of them, whose block it has.</summary>
        private (int Round, int Number, PersonaState State) _ended;

        /// <summary>The round of the next piece.</summary>
        private int _round;

        /// <summary>The number of the last piece that began.</summary>
        private int _number;

        /// <summary>The start of the first piece of the present work.</summary>
        private DateTimeOffset _startedAt;

        /// <summary>Initializes a new instance of the <see cref="PersonaRecord"/> class, of a persona that waits.</summary>
        /// <param name="card">The card of the persona.</param>
        public PersonaRecord(PersonaCard card)
        {
            this._waiting = new PersonaState(card.Id, card.Name, WorkState.Waiting, StartedAt: null, Count: 0, Block: string.Empty);
            this._ended = (this._round, this._number, this._waiting);
        }

        /// <summary>Gets the persona.</summary>
        public PersonaId Id => this._waiting.Id;

        /// <summary>Gets the state that shows.</summary>
        public PersonaState State
        {
            get
            {
                (int round, int number, PersonaState ended) = this.Ended();
                if (this._open.Count == 0)
                {
                    return ended;
                }

                Piece last = this._open.Values.MaxBy(piece => piece.Number);
                return ended with
                {
                    State = WorkState.Working,
                    StartedAt = this._startedAt,
                    Count = ended.Count + this._open.Values.Where(piece => piece.Round == round).Sum(piece => piece.Count),
                    Block = last.Number > number ? last.Block : ended.Block,
                };
            }
        }

        /// <summary>Opens a piece.</summary>
        /// <param name="work">The piece.</param>
        /// <param name="block">The id of its block; empty for none.</param>
        /// <param name="now">The present time.</param>
        public void Begin(PersonaWork work, string block, DateTimeOffset now)
        {
            if (this._open.Count == 0)
            {
                this._startedAt = now;
            }

            this._open.Add(work, new Piece(this._round, ++this._number, block, Count: 0, FaultRound: null));
        }

        /// <summary>Adds to the count of an open piece.</summary>
        /// <param name="work">The piece.</param>
        /// <param name="count">What to add.</param>
        public void Add(PersonaWork work, int count)
        {
            if (this._open.TryGetValue(work, out Piece piece))
            {
                this._open[work] = piece with { Count = piece.Count + count };
            }
        }

        /// <summary>Notes a fault of an open piece, in the round that shows now.</summary>
        /// <param name="work">The piece.</param>
        public void Fault(PersonaWork work)
        {
            if (this._open.TryGetValue(work, out Piece piece))
            {
                this._open[work] = piece with { FaultRound = this.Ended().Round };
            }
        }

        /// <summary>Ends an open piece. Its end and its faults count in the round that shows, its count only in its own round.</summary>
        /// <param name="work">The piece.</param>
        /// <param name="failed">Whether it failed.</param>
        public void End(PersonaWork work, bool failed)
        {
            // Read before the piece is taken out, because an open piece can be the one that made its round show.
            (int round, int number, PersonaState ended) = this.Ended();
            if (this._open.Remove(work, out Piece piece))
            {
                bool anyFailed = failed || piece.FaultRound >= round || ended.State == WorkState.Failed;
                this._ended = (round, Math.Max(number, piece.Number), ended with
                {
                    State = anyFailed ? WorkState.Failed : WorkState.Done,
                    StartedAt = this._startedAt,
                    Count = ended.Count + (piece.Round == round ? piece.Count : 0),
                    Block = piece.Number > number ? piece.Block : ended.Block,
                });
            }
        }

        /// <summary>Takes an open piece out.</summary>
        /// <param name="work">The piece.</param>
        public void Undo(PersonaWork work) => this._open.Remove(work);

        /// <summary>Begins a new round, unless a piece for a block is open.</summary>
        public void Reset()
        {
            if (this._open.Values.All(piece => piece.Block.Length == 0))
            {
                this._round++;
                this._ended = (this._round, 0, this._waiting);
            }
        }

        /// <summary>Has the next piece begin a new round.</summary>
        public void ResetWithTheNextPiece() => this._round++;

        /// <summary>The state from the ended pieces in the round that shows: that of an open piece when it is newer, in which none has ended yet.</summary>
        private (int Round, int Number, PersonaState State) Ended()
        {
            int newest = this._open.Values.Select(piece => piece.Round).DefaultIfEmpty().Max();
            return newest > this._ended.Round ? (newest, 0, this._waiting) : this._ended;
        }

        /// <summary>What an open piece did.</summary>
        /// <param name="Round">The round in which it began.</param>
        /// <param name="Number">Its number among the pieces of the persona.</param>
        /// <param name="Block">The id of its block; empty for none.</param>
        /// <param name="Count">What it added.</param>
        /// <param name="FaultRound">The round that showed at its last fault; null without one.</param>
        private readonly record struct Piece(int Round, int Number, string Block, int Count, int? FaultRound);
    }
}
