// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using LabRadio.Director.Host.Podcast;

namespace LabRadio.Tests.Fakes;

/// <summary>
/// An episode meter that answers from a script, by file name: the seconds of a file, or null for a file it cannot read. A file with
/// no script gives <see cref="DefaultMeasurement"/>. It records the path of each call.
/// </summary>
/// <param name="isAvailable">Whether the decoder counts as available.</param>
internal sealed class FakeEpisodeMeter(bool isAvailable = true) : IEpisodeMeter
{
    private readonly ConcurrentDictionary<string, EpisodeMeasurement?> _script = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _calls = new();

    /// <summary>Gets the answer for a file with no script: one minute at the sample rate of <see cref="GeneratedMp3"/>, mono.</summary>
    public static EpisodeMeasurement DefaultMeasurement { get; } = new(GeneratedMp3.SampleRate, 1, 60);

    /// <summary>Gets the paths of the calls, in order.</summary>
    public IReadOnlyList<string> Calls => [.. this._calls];

    /// <inheritdoc/>
    public bool IsAvailable => isAvailable;

    /// <summary>Scripts the seconds of a file, at the sample rate of <see cref="GeneratedMp3"/>, mono.</summary>
    /// <param name="fileName">The file name, without a folder.</param>
    /// <param name="seconds">The measured seconds.</param>
    public void Script(string fileName, double seconds) => this._script[fileName] = new EpisodeMeasurement(GeneratedMp3.SampleRate, 1, seconds);

    /// <summary>Scripts a file as unreadable.</summary>
    /// <param name="fileName">The file name, without a folder.</param>
    public void ScriptUnreadable(string fileName) => this._script[fileName] = null;

    /// <inheritdoc/>
    public Task<EpisodeMeasurement?> MeasureAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        this._calls.Enqueue(path);
        return Task.FromResult(this._script.GetValueOrDefault(Path.GetFileName(path), DefaultMeasurement));
    }
}
