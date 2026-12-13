// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.FrontEnd;

/// <summary>Tests for the native front end (FR-007: espeak keeps global state, so native calls are serialised).</summary>
public sealed class PiperFrontEndTests
{
    private static readonly string[] s_texts =
    [
        "Hello world.",
        "Good night, and good luck.",
        "The vote was held on Dec. 13 in Tokyo.",
        "It was $5 and 20%.",
        "A café in Zürich.",
        "Tōkyō and Ōsaka.",
        "Wait — what?",
        "This is Lab Radio calling, read by Kokoro, a synthetic voice.",
    ];

    /// <summary>400 calls on 8 threads give the same phonemes as the same texts phonemised one at a time.</summary>
    [Fact]
    public void Phonemize_ParallelCalls_GivesSerialResult()
    {
        // Arrange
        PiperFrontEnd.Initialize(TestAssets.EspeakDataDir);
        string[][] expected = [.. s_texts.Select(t => PiperFrontEnd.Phonemize(t).ToArray())];
        string[][] actual = new string[s_texts.Length * 50][];

        // Act
        Parallel.For(
            0,
            actual.Length,
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = TestContext.Current.CancellationToken },
            i => actual[i] = [.. PiperFrontEnd.Phonemize(s_texts[i % s_texts.Length])]);

        // Assert
        for (int i = 0; i < actual.Length; i++)
        {
            Assert.Equal(expected[i % s_texts.Length], actual[i]);
        }
    }
}
