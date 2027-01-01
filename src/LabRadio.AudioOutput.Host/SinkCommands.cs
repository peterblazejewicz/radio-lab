// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using LabRadio.Shared.Processes;
using Microsoft.Extensions.Options;

namespace LabRadio.AudioOutput.Host;

/// <summary>What the sound system says about the sink.</summary>
/// <param name="Id">The id of the sink, which a change names, so a default that moves in between is not changed.</param>
/// <param name="Level">The level in per cent; another program can set more than 100.</param>
/// <param name="Muted">Whether the sink is muted.</param>
internal sealed record SinkReading(string Id, int Level, bool Muted);

/// <summary>Reads and changes the level and the mute of the configured sink with <c>wpctl</c>, only while it is the default audio sink.</summary>
/// <param name="runner">The process runner.</param>
/// <param name="settings">The settings, for the name of the sink.</param>
internal sealed partial class SinkCommands(IProcessRunner runner, IOptions<AudioOutputSettings> settings)
{
    private const string Program = "wpctl";

    /// <summary>The name that the program resolves to the default audio sink.</summary>
    private const string DefaultSink = "@DEFAULT_AUDIO_SINK@";

    /// <summary>Reads the default audio sink.</summary>
    /// <param name="cancellationToken">A cancellation token, which kills a running command.</param>
    /// <returns>The reading; null when the default sink is another one or cannot be read.</returns>
    public async Task<SinkReading?> ReadAsync(CancellationToken cancellationToken)
    {
        (int exitCode, string properties) = await this.RunAsync(["inspect", DefaultSink], cancellationToken).ConfigureAwait(false);
        Match id = SinkId().Match(properties);
        if (exitCode != 0 || !id.Success || !properties.Split('\n').Any(line => line.Trim(' ', '*') == $"node.name = \"{settings.Value.Sink}\""))
        {
            return null;
        }

        // The program ends with 0 also when it cannot read the volume: only the text shows it.
        (_, string volume) = await this.RunAsync(["get-volume", id.Groups[1].Value], cancellationToken).ConfigureAwait(false);
        Match match = Volume().Match(volume);
        return match.Success
            ? new SinkReading(id.Groups[1].Value, int.Parse(match.Groups[1].Value + match.Groups[2].Value, CultureInfo.InvariantCulture), match.Groups[3].Success)
            : null;
    }

    /// <summary>Sets the mute of a sink.</summary>
    /// <param name="id">The id of the sink.</param>
    /// <param name="muted">True to mute, false to unmute.</param>
    /// <param name="cancellationToken">A cancellation token, which kills the running command.</param>
    /// <returns>True when the command ended with 0.</returns>
    public async Task<bool> SetMuteAsync(string id, bool muted, CancellationToken cancellationToken) =>
        (await this.RunAsync(["set-mute", id, muted ? "1" : "0"], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    /// <summary>Sets the level of a sink.</summary>
    /// <param name="id">The id of the sink.</param>
    /// <param name="level">The level in per cent.</param>
    /// <param name="cancellationToken">A cancellation token, which kills the running command.</param>
    /// <returns>True when the command ended with 0.</returns>
    public async Task<bool> SetLevelAsync(string id, int level, CancellationToken cancellationToken) =>
        (await this.RunAsync(["set-volume", id, string.Create(CultureInfo.InvariantCulture, $"{level}%")], cancellationToken).ConfigureAwait(false)).ExitCode == 0;

    /// <summary>The first line that the program prints for a sink: its id, then its type.</summary>
    [GeneratedRegex(@"\Aid ([0-9]+), ", RegexOptions.CultureInvariant)]
    private static partial Regex SinkId();

    /// <summary>The volume that the program prints: a factor with two decimals, then the mark of a mute.</summary>
    [GeneratedRegex(@"\AVolume: ([0-9]{1,4})\.([0-9]{2})( \[MUTED\])?\r?\n?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Volume();

    private async Task<(int ExitCode, string Output)> RunAsync(string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            return await runner.RunForOutputAsync(Program, arguments, PipeWireEnvironment.Read(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            // A command that cannot start has failed.
            return (-1, string.Empty);
        }
    }
}
