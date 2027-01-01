// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LabRadio.Contracts;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Shared.Personas;

namespace LabRadio.Tests.Support;

/// <summary>
/// Keeps every change of a <see cref="NewsroomStatus"/>, starting with its states at the moment of the creation. A report is in here when the
/// call that made it has returned, so a test reads without a wait. A persona is read as its state, its start time and its count, for
/// example <c>working 05:00 3</c> or <c>waiting - 0</c>. The status keeps only so many changes for a subscriber that does not read: a read
/// after more of them fails the test.
/// </summary>
/// <param name="status">The status.</param>
internal sealed class NewsroomChanges(NewsroomStatus status)
{
    /// <summary>A word for a test to put into every text that comes from outside; no state may hold it. The checks of a written text let it pass.</summary>
    public const string Marker = "fetchedmark";

    private static readonly string[] s_fields = ["id", "name", "state", "started_at", "count", "block"];

    private readonly NewsroomSubscription _subscription = status.Subscribe();

    private readonly List<ImmutableArray<PersonaState>> _kept = [];

    /// <summary>Gets the states of all personas at the start and after each change so far.</summary>
    public IReadOnlyList<ImmutableArray<PersonaState>> Kept
    {
        get
        {
            while (this._subscription.Changes.TryRead(out ImmutableArray<PersonaState> states))
            {
                this._kept.Add(states);
            }

            Assert.False(this._subscription.FellBehind.IsCancellationRequested, "Changes are lost, because too many waited: read them more often.");
            return [.. this._kept];
        }
    }

    /// <summary>Gets the personas that are failed at any time so far, in the order of their numbers.</summary>
    public IReadOnlyList<PersonaId> Failed =>
        [.. this.Kept.SelectMany(states => states).Where(s => s.State == WorkState.Failed).Select(s => s.Id).Distinct().Order()];

    /// <summary>The present states, as a new subscriber gets them.</summary>
    /// <param name="status">The status.</param>
    /// <returns>The states of all personas.</returns>
    public static ImmutableArray<PersonaState> Present(NewsroomStatus status)
    {
        using NewsroomSubscription subscription = status.Subscribe();
        Assert.True(subscription.Changes.TryRead(out ImmutableArray<PersonaState> states));
        return states;
    }

    /// <summary>One persona as text.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The state, the start time and the count.</returns>
    public static string Text(PersonaState persona) => string.Create(
        CultureInfo.InvariantCulture,
        $"{RecordJson.NameOf(persona.State)} {persona.StartedAt?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "-"} {persona.Count}");

    /// <summary>The states of all personas as a client gets them.</summary>
    /// <param name="states">The states.</param>
    /// <returns>The JSON array.</returns>
    public static string Json(ImmutableArray<PersonaState> states) => JsonSerializer.SerializeToNode(states, RecordJson.Options)!.ToJsonString();

    /// <summary>Ends the subscription, so the status counts only the streams of clients from now on.</summary>
    public void Leave() => this._subscription.Dispose();

    /// <summary>What one persona went through so far, without the block: its first state and each different one after it.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The states as text.</returns>
    public IReadOnlyList<string> Of(PersonaId persona)
    {
        List<PersonaState> states = [];
        foreach (PersonaState state in this.Kept.Select(all => all.Single(s => s.Id == persona)))
        {
            if (states.Count == 0 || states[^1] with { Block = state.Block } != state)
            {
                states.Add(state);
            }
        }

        return [.. states.Select(Text)];
    }

    /// <summary>The blocks that one persona named so far: the first one and each different one after it.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The ids; an empty one is that of no block.</returns>
    public IReadOnlyList<string> BlocksOf(PersonaId persona)
    {
        List<string> blocks = [];
        foreach (string block in this.Kept.Select(all => all.Single(s => s.Id == persona).Block))
        {
            if (blocks.Count == 0 || blocks[^1] != block)
            {
                blocks.Add(block);
            }
        }

        return blocks;
    }

    /// <summary>The states of <see cref="Of"/> as one text.</summary>
    /// <param name="persona">The persona.</param>
    /// <returns>The states, joined by commas.</returns>
    public string Way(PersonaId persona) => string.Join(", ", this.Of(persona));

    /// <summary>Checks that every persona but the given ones waited all the time, and that no state holds a text.</summary>
    /// <param name="worked">The personas that can have worked.</param>
    public void AssertOthersWaited(params PersonaId[] worked)
    {
        PersonaId[] others = [.. Enum.GetValues<PersonaId>().Except(worked)];
        Assert.All(this.Kept, states => Assert.Equal(others, states.Where(s => !worked.Contains(s.Id) && Text(s) == "waiting - 0").Select(s => s.Id).Order()));
        this.AssertNoFetchedText();
    }

    /// <summary>Checks that each persona that does not wait names one block in all kept states.</summary>
    /// <param name="blockId">The id of the block; empty for none.</param>
    public void AssertBlock(string blockId) =>
        Assert.All(this.Kept.SelectMany(states => states).Where(s => s.State != WorkState.Waiting), s => Assert.Equal(blockId, s.Block));

    /// <summary>Checks every kept state with <see cref="AssertNoFetchedText(JsonNode)"/>.</summary>
    public void AssertNoFetchedText() =>
        Assert.All(this.Kept, states => AssertNoFetchedText(JsonSerializer.SerializeToNode(states, RecordJson.Options)!));

    /// <summary>
    /// Checks that the states of all personas, as a client gets them, hold no text of a feed, a pair or an episode: no
    /// <see cref="Marker"/>, no field but the six of a state, and no name but that of the card, so a text without a marker is found too.
    /// </summary>
    /// <param name="personas">The JSON array of the states.</param>
    public static void AssertNoFetchedText(JsonNode personas)
    {
        Assert.DoesNotContain(Marker, personas.ToJsonString(), StringComparison.OrdinalIgnoreCase);
        Assert.All(personas.AsArray(), persona => Assert.Equal(s_fields, persona!.AsObject().Select(field => field.Key)));
        Assert.Equal(PersonaCards.Load().Cards.Select(card => card.Name), personas.AsArray().Select(persona => (string?)persona!["name"]));
    }
}
