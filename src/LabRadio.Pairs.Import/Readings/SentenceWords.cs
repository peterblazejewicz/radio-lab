// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using DotNetG2P;
using LabRadio.Shared.Text;

namespace LabRadio.Pairs.Import.Readings;

/// <summary>One word of a sentence that has a kanji.</summary>
/// <param name="Start">The UTF-16 index of the word in the sentence.</param>
/// <param name="Text">The word as it stands in the sentence.</param>
/// <param name="Reading">The reading of the whole word in hiragana, or null when it has none.</param>
/// <param name="FromTable">Whether the closed table gave the reading, not the analyser; such a reading is not judged.</param>
/// <param name="Reason">Why the word has no reading, or null when it has one.</param>
internal sealed record SentenceWord(int Start, string Text, string? Reading, bool FromTable, string? Reason);

/// <summary>
/// Finds the words of a sentence that have a kanji. The analyser is wrong too often in two classes, 何 read alone and a number with a
/// counter: a word of these gets its reading from a closed table, or none. A few words with two common readings get none. Every other word
/// keeps the reading of the analyser.
/// </summary>
internal static class SentenceWords
{
    /// <summary>The reason of a word that the analyser gives no reading in kana.</summary>
    public const string NoReading = "no_reading";

    /// <summary>The reason of a word of the two classes that no row of the table reads, and of a word with two common readings.</summary>
    public const string HeldBack = "held_back";

    private const string What = "何";

    /// <summary>Words with two common readings that only the sentence tells apart; the model that judges the readings does not find a wrong one.</summary>
    private static readonly string[] s_twoReadings = ["十分", "人気", "一月", "何分"];

    /// <summary>The closed table: a word, its reading and when it has it. After digits the word is the counter alone.</summary>
    private static readonly Row[] s_table =
    [
        // 何 read alone.
        new(What, "なん", c => c.Next?.OriginalForm == "です"),
        new(What, "なん", c => c.Next is { POS: "助動詞", Surface: "だ" }),
        new(What, "なん", c => c.Next?.Surface == "の"),
        new(What, "なん", c => c.Next?.Surface == "て"),
        new(What, "なん", c => c.Next?.Surface == "でも"),
        new(What, "なに", c => c.Next?.Surface == "を"),
        new(What, "なに", c => c.Next?.Surface == "が"),
        new(What, "なに", c => c.Next?.Surface == "か"),
        new(What, "なに", c => c.Next?.Surface == "も"),
        new(What, "なに", c => c.Next is { POS: "動詞", POSGroup1: "自立", Surface: not (['つ', 'っ' or 'う', ..]) }),
        new(What, "なに", c => c.Next?.Surface == "これ"),

        // Digits and a counter.
        new("時", "じ", _ => true),
        new("時半", "じはん", _ => true),
        new("時間", "じかん", _ => true),
        new("秒", "びょう", _ => true),
        new("週間", "しゅうかん", _ => true),
        new("枚", "まい", _ => true),
        new("円", "えん", _ => true),
        new("度", "ど", _ => true),
        new("月", "がつ", c => c.Number is [>= '1' and <= '9'] or ['1', >= '0' and <= '2'] && !IsMonthCount(c.Next)),
        new("分", "ぷん", c => c.Number is not "0" and [.., '0' or '1' or '3' or '4' or '6' or '8'] && IsMinute(c)),
        new("分", "ふん", c => c.Number is [.., '2' or '5' or '7' or '9'] && IsMinute(c)),
        new("歳", "さい", c => c.Number != "20"),
        new("人", "にん", c => c.Number is not ("1" or "2")),
        new("階", "かい", c => c.Number is not [.., '3']),
        new("杯", "ぱい", c => c.Number == "1"),
        new("日", "か", c => c.Number is "4" or "14" or "24"),

        // A numeral in kanji and its counter.
        new("一人", "ひとり", c => !IsKanjiNoun(c.Next)),
        new("二人", "ふたり", c => !IsKanjiNoun(c.Next)),
        new("一回", "いっかい", _ => true),
        new("一杯", "いっぱい", _ => true),
        new("一週間", "いっしゅうかん", _ => true),
        new("一晩", "ひとばん", _ => true),
        new("一箱", "ひとはこ", _ => true),
        new("三分", "さんぷん", c => IsMinute(c) && c.Next?.OriginalForm != "する"),

        // 何 and a counter.
        new("何歳", "なんさい", _ => true),
        new("何冊", "なんさつ", _ => true),
        new("何年", "なんねん", _ => true),
        new("何日", "なんにち", _ => true),
        new("何センチ", "なんせんち", _ => true),
        new("何時", "なんじ", c => (c.Next?.Surface == "に" && c.AfterNext?.Surface is not ['な' or 'も', ..]) || c.Before?.Surface is "今" or "いま"),
        new("何人", "なんにん", c => c.Next?.OriginalForm is "いる" or "いらっしゃる" || c.Next?.Surface is "くらい" or "ぐらい"),
    ];

    /// <summary>Gives the words of a sentence that have a kanji.</summary>
    /// <param name="sentence">The sentence.</param>
    /// <param name="tokens">What the analyser gives for the sentence.</param>
    /// <returns>The words, in order.</returns>
    public static IReadOnlyList<SentenceWord> Of(string sentence, IReadOnlyList<IToken> tokens)
    {
        List<SentenceWord> words = [];
        int end = 0;
        for (int i = 0; i < tokens.Count; i++)
        {
            int counter = i;
            while (counter < tokens.Count && tokens[counter].POSGroup1 == "数")
            {
                counter++;
            }

            // Numbers without a noun after them are words of their own.
            bool counted = counter > i && IsNoun(tokens.ElementAtOrDefault(counter));
            int last = counted ? counter : i;
            Context context = new(
                string.Concat(tokens.Take(i..last).Select(t => t.Surface)).Normalize(NormalizationForm.FormKC),
                tokens.ElementAtOrDefault(i - 1),
                tokens.ElementAtOrDefault(last + 1),
                tokens.ElementAtOrDefault(last + 2));

            // The analyser drops spaces, so each token is looked for in the sentence. Digits before the first kanji token are not part of the word.
            int? start = null;
            foreach (IToken token in tokens.Take(i..(last + 1)))
            {
                int at = sentence.IndexOf(token.Surface, end, StringComparison.Ordinal);
                end = at + token.Surface.Length;
                start ??= HasKanji(token.Surface) ? at : null;
            }

            if (start is not null)
            {
                string text = sentence[start.Value..end];
                words.Add(counted || text == What || s_twoReadings.Contains(text) ? FromTable(start.Value, text, context) : FromAnalyser(start.Value, text, tokens[i].Reading));
            }

            i = last;
        }

        return words;
    }

    private static SentenceWord FromTable(int start, string text, Context context)
    {
        string? reading = s_table.FirstOrDefault(row => row.Word == text && row.When(context))?.Reading;
        return new SentenceWord(start, text, reading, reading is not null, reading is null ? HeldBack : null);
    }

    private static SentenceWord FromAnalyser(int start, string text, string analysed)
    {
        string reading = ReadingAlignment.ToHiragana(analysed);
        return reading.All(c => c is (>= 'ぁ' and <= 'ゖ') or 'ー')
            ? new SentenceWord(start, text, reading, false, null)
            : new SentenceWord(start, text, null, false, NoReading);
    }

    private static bool HasKanji(string text) => text.EnumerateRunes().Any(JapaneseCharacters.IsKanji);

    private static bool IsNoun(IToken? token) => token?.POS == "名詞";

    private static bool IsKanjiNoun(IToken? token) => IsNoun(token) && JapaneseCharacters.IsKanji(token!.Surface.EnumerateRunes().First());

    /// <summary>Whether 分 after a number is a minute, not a part: 3分の1, 7分咲き, 37度5分, 3割5分 and 5分5分 have another reading.</summary>
    private static bool IsMinute(Context context) =>
        !IsNoun(context.Next) && context.Next?.Surface != "の" && context.Before?.Surface is not ("度" or "割" or "腹" or "分");

    /// <summary>
    /// Whether the token after 月 can make it a count of months, ひとつき, and not the name of a month: 1月あたり, 1月半, 1月ほど. The analyser
    /// gives 月間, 月余 and 月足らず as one word, which has no row.
    /// </summary>
    private static bool IsMonthCount(IToken? next) => next?.Surface is
        "あたり" or "当たり" or "当り" or "辺り" or "ごと" or "毎" or "ぶん" or "分" or "おき" or "置き" or "ずつ" or "半" or "はん"
        or "ほど" or "程" or "くらい" or "ぐらい" or "位" or "ぶり" or "振り" or "余り" or "あまり" or "以上" or "以内" or "以下" or "未満" or "前" or "後"
        or "ばかり" or "弱" or "強" or "近く" or "ちかく" or "まえ" or "あと" or "のち" or "あいだ" or "たら";

    /// <summary>One row of the table.</summary>
    /// <param name="Word">The word as it stands in the sentence.</param>
    /// <param name="Reading">Its reading.</param>
    /// <param name="When">When the word has this reading.</param>
    private sealed record Row(string Word, string Reading, Func<Context, bool> When);

    /// <summary>What stands around a word.</summary>
    /// <param name="Number">The number before the counter, its digits in ASCII; empty for a word without a counter.</param>
    /// <param name="Before">The token before the word and its number.</param>
    /// <param name="Next">The token after the word.</param>
    /// <param name="AfterNext">The token after <paramref name="Next"/>.</param>
    private sealed record Context(string Number, IToken? Before, IToken? Next, IToken? AfterNext);
}
