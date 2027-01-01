// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Shared.Hosting;

namespace LabRadio.Display;

/// <summary>What is on the screen: an entry, or up to two lines of the display's own, or nothing. Two screens of equal content are equal.</summary>
/// <param name="Heading">The station name on the idle screen; else null.</param>
/// <param name="Line">The next start or the pause on the idle screen, or the lost connection; else null.</param>
/// <param name="Cue">Which entry is on the screen; null without one.</param>
/// <param name="Entry">The content of that entry; null without one.</param>
internal sealed record Screen(string? Heading, string? Line, CueEvent? Cue, DisplayEntry? Entry)
{
    /// <summary>The screen before the first answer: empty and dark.</summary>
    public static readonly Screen Empty = new(null, null, null, null);

    private const string NextStartFormat = "'Next programme: 'yyyy-MM-dd HH:mm";
    private const string PausedText = "The broadcast is paused";
    private static readonly Screen s_lost = Empty with { Line = "No connection to the radio" };

    /// <summary>Gives the screen for what the display knows.</summary>
    /// <param name="state">The last state that the director reported, or null when there was none yet.</param>
    /// <param name="lost">Whether the connection to the director is lost; this wins over the state.</param>
    /// <returns>The screen.</returns>
    public static Screen Of(DisplayState? state, bool lost)
    {
        if (lost)
        {
            return s_lost;
        }

        if (state is null)
        {
            return Empty;
        }

        return state.Phase == DisplayPhase.OnAir
            ? Empty with { Cue = state.Cue, Entry = state.Entry }
            : Empty with { Heading = StationIdentity.Name, Line = state.Paused ? PausedText : state.NextStartLocal?.ToString(NextStartFormat, CultureInfo.InvariantCulture) };
    }

    /// <summary>Compares the content. The parts of a sentence are compared in order, because each reply brings a list of its own.</summary>
    /// <param name="other">The other screen.</param>
    /// <returns>True when both show the same.</returns>
    public bool Equals(Screen? other) =>
        other is not null
        && this.Heading == other.Heading
        && this.Line == other.Line
        && this.Cue == other.Cue
        && WithoutParts(this.Entry) == WithoutParts(other.Entry)
        && (this.Entry?.Japanese ?? []).SequenceEqual(other.Entry?.Japanese ?? []);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(this.Heading, this.Line, this.Cue);

    private static DisplayEntry? WithoutParts(DisplayEntry? entry) => entry is null ? null : entry with { Japanese = null };
}
