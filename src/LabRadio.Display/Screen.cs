// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using LabRadio.Contracts;
using LabRadio.Shared.Hosting;

namespace LabRadio.Display;

/// <summary>What is on the screen: an entry, or up to two lines of the display's own, or nothing; with them the button and a message. Two screens of equal content are equal.</summary>
/// <param name="Heading">The station name on the idle screen; else null.</param>
/// <param name="Line">The next start on the idle screen, or the lost connection; else null.</param>
/// <param name="Cue">Which entry is on the screen; null without one.</param>
/// <param name="Entry">The content of that entry; null without one.</param>
/// <param name="Muted">The reported mute state, which the button changes; null without a button.</param>
/// <param name="Message">The message after a failed touch; else null.</param>
internal sealed record Screen(string? Heading, string? Line, CueEvent? Cue, DisplayEntry? Entry, bool? Muted, string? Message)
{
    /// <summary>The screen before the first answer: empty and dark.</summary>
    public static readonly Screen Empty = new(null, null, null, null, null, null);

    private const string NextStartFormat = "'Next programme: 'yyyy-MM-dd HH:mm' UTC'";
    private const string FailedTouchText = "That did not work";
    private static readonly Screen s_lost = Empty with { Line = "No connection to the radio" };

    /// <summary>Gets the text on the button, which names the change that a touch asks for; null without a button.</summary>
    public string? Button => this.Muted switch
    {
        null => null,
        true => "Unmute",
        false => "Mute",
    };

    /// <summary>Gives the screen for what the display knows.</summary>
    /// <param name="state">The last state that the director reported, or null when there was none yet.</param>
    /// <param name="lost">Whether the connection to the director is lost; this wins over the state and the message.</param>
    /// <param name="failedTouch">Whether the message of a failed touch shows.</param>
    /// <returns>The screen.</returns>
    public static Screen Of(DisplayState? state, bool lost, bool failedTouch)
    {
        if (lost)
        {
            return s_lost;
        }

        if (state is null)
        {
            return Empty;
        }

        Screen content = state.Phase == DisplayPhase.OnAir
            ? Empty with { Cue = state.Cue, Entry = state.Entry }
            : Empty with { Heading = StationIdentity.Name, Line = state.NextStartAt?.UtcDateTime.ToString(NextStartFormat, CultureInfo.InvariantCulture) };
        return content with
        {
            Muted = state.CanMute || state.Muted ? state.Muted : null,
            Message = failedTouch ? FailedTouchText : null,
        };
    }

    /// <summary>Compares the content. The parts of a sentence are compared in order, because each reply brings a list of its own.</summary>
    /// <param name="other">The other screen.</param>
    /// <returns>True when both show the same.</returns>
    public bool Equals(Screen? other) =>
        other is not null
        && this.Heading == other.Heading
        && this.Line == other.Line
        && this.Cue == other.Cue
        && this.Muted == other.Muted
        && this.Message == other.Message
        && WithoutParts(this.Entry) == WithoutParts(other.Entry)
        && (this.Entry?.Japanese ?? []).SequenceEqual(other.Entry?.Japanese ?? []);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(this.Heading, this.Line, this.Cue);

    private static DisplayEntry? WithoutParts(DisplayEntry? entry) => entry is null ? null : entry with { Japanese = null };
}
