// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Storage;
using LabRadio.Speech.Host.Synthesis;

namespace LabRadio.Speech.Host.Tests.Support;

/// <summary>What the fake synthesiser returns.</summary>
public enum FakeOutput
{
    /// <summary>A 440 Hz tone at half scale, <see cref="FakeSynthesiser.Seconds"/> long.</summary>
    Speech,

    /// <summary>Zeros, <see cref="FakeSynthesiser.Seconds"/> long.</summary>
    Silence,

    /// <summary>No samples.</summary>
    Empty,
}

/// <summary>A scripted synthesiser that counts calls and can block until released.</summary>
internal sealed class FakeSynthesiser : ISynthesiser, IDisposable
{
    private int _calls;

    /// <summary>Gets or sets the output of the next calls.</summary>
    public FakeOutput Output { get; set; } = FakeOutput.Speech;

    /// <summary>Gets or sets the length of the speech or silence output.</summary>
    public double Seconds { get; set; } = 1.2;

    /// <summary>Gets or sets a gate that each call waits for, until it is set or the test is cancelled; null means no wait.</summary>
    public ManualResetEventSlim? Gate { get; set; }

    /// <summary>Gets an event that is set when a call starts.</summary>
    public ManualResetEventSlim Entered { get; } = new();

    /// <summary>Gets the number of calls.</summary>
    public int Calls => Volatile.Read(ref this._calls);

    /// <summary>Gets the phonemes of the last call.</summary>
    public int[][]? LastPhonemes { get; private set; }

    /// <inheritdoc/>
    public float[] Synthesise(int[][] phonemes)
    {
        Interlocked.Increment(ref this._calls);
        this.LastPhonemes = phonemes;
        this.Entered.Set();
        this.Gate?.Wait(TestContext.Current.CancellationToken);

        int count = (int)Math.Round(this.Seconds * AudioStore.SampleRate);
        return this.Output switch
        {
            FakeOutput.Speech => Tone(count),
            FakeOutput.Silence => new float[count],
            _ => [],
        };
    }

    /// <inheritdoc/>
    public void Dispose() => this.Entered.Dispose();

    /// <summary>A 440 Hz tone at half scale.</summary>
    public static float[] Tone(int count, float amplitude = 0.5f)
    {
        float[] samples = new float[count];
        for (int i = 0; i < count; i++)
        {
            samples[i] = amplitude * MathF.Sin(2 * MathF.PI * 440 * i / AudioStore.SampleRate);
        }

        return samples;
    }
}
