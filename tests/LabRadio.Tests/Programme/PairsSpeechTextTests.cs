// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>
/// No Japanese to speech: in full preparations with a pool whose Japanese texts are katakana placeholders, the speech agent gets only
/// the chosen pairs' English texts and the continuity texts, never a Japanese text or a kana or CJK ideograph code point.
/// </summary>
public sealed class PairsSpeechTextTests
{
    private const string Ident = "This is Lab Radio calling, read by Kokoro, a synthetic voice.";
    private const string SignOff = "This is Lab Radio. That is the end of today's programme.";
    private const string PairsLink = "Now, five sentences in Japanese.";

    /// <summary>Five pairs, 9000001 to 9000005, each as long in code points as its last digit: every one is chosen.</summary>
    private static readonly (long PairId, int JaLength)[] s_five = [.. Enumerable.Range(1, 5).Select(i => (9000000L + i, i))];

    /// <summary>
    /// Ready, the 5 English texts and the 3 continuity texts (ident, pairs link, sign-off) are spoken; in fallback after the first
    /// English call fails twice, that English text twice and the 3 continuity texts. No spoken text holds Japanese.
    /// </summary>
    /// <param name="fallback">Whether the first English call fails after its retry.</param>
    /// <param name="calls">The expected number of <c>speak</c> calls.</param>
    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 5)]
    public async Task RunAsync_ReadyOrFallback_SpeaksNoJapaneseAsync(bool fallback, int calls)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        IReadOnlyList<PairRecord> pool = await PairPoolSeed.WriteAsync(rig.Host.StateRoot, s_five);
        if (fallback)
        {
            rig.Speech.Script(SpeechStep.Abort, SpeechStep.Abort);
        }

        // Act
        await rig.RunAsync();

        // Assert
        List<string> texts = [.. rig.Speech.Calls.Select(c => c.Text)];
        string[] allowed = [.. pool.Select(p => p.En), Ident, PairsLink, SignOff];
        Assert.Equal(calls, texts.Count);
        Assert.All(texts, t => Assert.Contains(t, allowed));
        Assert.All(texts, t => Assert.DoesNotContain(pool, p => t.Contains(p.Ja, StringComparison.Ordinal)));
        Assert.All(texts, t => Assert.DoesNotContain(t, IsKanaOrIdeograph));
    }

    /// <summary>Hiragana, katakana, and the CJK unified ideographs with extension A.</summary>
    private static bool IsKanaOrIdeograph(char c) => c is (>= '\u3040' and <= '\u30FF') or (>= '\u3400' and <= '\u4DBF') or (>= '\u4E00' and <= '\u9FFF');
}
