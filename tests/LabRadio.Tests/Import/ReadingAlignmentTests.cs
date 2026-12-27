// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Pairs.Import.Readings;

namespace LabRadio.Tests.Import;

/// <summary>
/// The parts of a sentence: a reading stands over the kanji of its word only. The rows write words and parts as <c>text=reading</c>,
/// with a space between words and <c>|</c> between parts.
/// </summary>
public sealed class ReadingAlignmentTests
{
    /// <summary>A reading that matches the kana of its word in exactly one way gives the parts.</summary>
    [Theory]
    [InlineData("one kanji", "犬がいる。", "犬=いぬ", "犬=いぬ|がいる。")]
    [InlineData("kanji only", "学校と図書館。", "学校=がっこう 図書館=としょかん", "学校=がっこう|と|図書館=としょかん|。")]
    [InlineData("kanji and then kana", "パンを食べる。", "食べる=たべる", "パンを|食=た|べる。")]
    [InlineData("kana and then kanji", "お茶です。", "お茶=おちゃ", "お|茶=ちゃ|です。")]
    [InlineData("kana between kanji", "食べ物がある。", "食べ物=たべもの", "食=た|べ|物=もの|がある。")]
    [InlineData("kana at both ends", "お待ちください。", "お待ち=おまち", "お|待=ま|ちください。")]
    [InlineData("katakana and kanji in one word", "イタリア語です。", "イタリア語=いたりあご", "イタリア|語=ご|です。")]
    [InlineData("a digit before a kanji", "3時です。", "時=じ", "3|時=じ|です。")]
    [InlineData("the repetition mark", "人々がいる。", "人々=ひとびと", "人々=ひとびと|がいる。")]
    [InlineData("the same kanji with two readings", "学生が生きる。", "学生=がくせい 生きる=いきる", "学生=がくせい|が|生=い|きる。")]
    [InlineData("an irregular reading of a whole word", "今日は大人です。", "今日=きょう 大人=おとな", "今日=きょう|は|大人=おとな|です。")]
    [InlineData("the same kana in the reading and after it", "そう言います。", "言い=いい", "そう|言=い|います。")]
    [InlineData("a kana-only sentence", "ひらがなだけです。", "", "ひらがなだけです。")]
    [InlineData("punctuation and Latin letters", "CDを聞く、ABC！", "聞く=きく", "CDを|聞=き|く、ABC！")]
    [InlineData("a kanji of Extension A", "㐂ぶ。", "㐂ぶ=よろこぶ", "㐂=よろこ|ぶ。")]
    [InlineData("a kanji of the compatibility range", "﨑です。", "﨑=さき", "﨑=さき|です。")]
    [InlineData("a kanji outside the basic plane", "𠮟るな。", "𠮟る=しかる", "𠮟=しか|るな。")]
    public void Align_OneWayToMatch_GivesTheParts(string shape, string sentence, string words, string expected)
    {
        // Arrange
        SentenceWord[] given = Words(sentence, words);

        // Act
        (IReadOnlyList<ReadingPart> parts, IReadOnlyList<SentenceWord> aligned) = ReadingAlignment.Align(sentence, given);

        // Assert
        Assert.True(expected == Text(parts), $"{shape}: {Text(parts)}");
        Assert.Equal(given, aligned);
    }

    /// <summary>A reading that matches in no way, or in more than one, is dropped with its reason; the sentence stays one part.</summary>
    [Theory]
    [InlineData("more than one way to match", "飲み水です。", "飲み水=のみみず")]
    [InlineData("kana that do not match", "霞ヶ関です。", "霞ヶ関=かすみがせき")]
    public void Align_NotExactlyOneWayToMatch_DropsTheReading(string shape, string sentence, string words)
    {
        // Arrange
        SentenceWord[] given = Words(sentence, words);

        // Act
        (IReadOnlyList<ReadingPart> parts, IReadOnlyList<SentenceWord> aligned) = ReadingAlignment.Align(sentence, given);

        // Assert
        Assert.True(sentence == Text(parts), $"{shape}: {Text(parts)}");
        Assert.Equal([given[0] with { Reading = null, Reason = "not_aligned" }], aligned);
    }

    /// <summary>A word that has no reading keeps its reason, and the text between the words is that of the sentence.</summary>
    [Fact]
    public void Align_WordWithoutReading_KeepsItsReasonAndTheSpaces()
    {
        // Arrange
        const string Sentence = "一日 犬と 水";
        SentenceWord[] given = [new(0, "一日", null, false, "held_back"), new(3, "犬", "いぬ", false, null), new(6, "水", "みず", true, null)];

        // Act
        (IReadOnlyList<ReadingPart> parts, IReadOnlyList<SentenceWord> aligned) = ReadingAlignment.Align(Sentence, given);

        // Assert
        Assert.Equal("一日 |犬=いぬ|と |水=みず", Text(parts));
        Assert.Equal(given, aligned);
    }

    private static SentenceWord[] Words(string sentence, string words)
    {
        List<SentenceWord> list = [];
        int cursor = 0;
        foreach (string[] word in words.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => w.Split('=')))
        {
            int start = sentence.IndexOf(word[0], cursor, StringComparison.Ordinal);
            list.Add(new SentenceWord(start, word[0], word[1], false, null));
            cursor = start + word[0].Length;
        }

        return [.. list];
    }

    private static string Text(IEnumerable<ReadingPart> parts) => string.Join('|', parts.Select(p => p.Reading is null ? p.Text : $"{p.Text}={p.Reading}"));
}
