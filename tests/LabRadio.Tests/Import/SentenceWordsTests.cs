// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import.Readings;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Import;

/// <summary>
/// The words of a sentence and where their readings come from. A row writes a sentence as its words with a space between them;
/// <c>何/数</c> is the word 何 that the analyser takes for a number, and <c>/</c> marks other words with a second set of fields too.
/// </summary>
public sealed class SentenceWordsTests
{
    private const string HeldBack = "held_back";
    private const string NoReading = "no_reading";

    /// <summary>
    /// The words of the sentences with the fields that the real analyser gives them there: reading, part of speech, its first
    /// subclass and dictionary form. A number in digits is not listed: it has no reading and no dictionary form. <c>だ/フィラー</c> is an
    /// entry of its dictionary that it was not seen to choose.
    /// </summary>
    private static readonly Dictionary<string, string> s_analyser = new(StringComparer.Ordinal)
    {
        ["何"] = "ナニ 名詞 代名詞 何",
        ["です"] = "デス 助動詞 * です",
        ["か"] = "カ 助詞 副助詞／並立助詞／終助詞 か",
        ["それ"] = "ソレ 名詞 代名詞 それ",
        ["は"] = "ハ 助詞 係助詞 は",
        ["だ"] = "ダ 助動詞 * だ",
        ["だ/フィラー"] = "ダ フィラー * だ",
        ["の"] = "ノ 助詞 連体化 の",
        ["歌"] = "ウタ 名詞 一般 歌",
        ["て"] = "テ 助詞 接続助詞 て",
        ["言う"] = "イウ 動詞 自立 言う",
        ["でも"] = "デモ 助詞 副助詞 でも",
        ["食べる"] = "タベル 動詞 自立 食べる",
        ["を"] = "ヲ 助詞 格助詞 を",
        ["見る"] = "ミル 動詞 自立 見る",
        ["が"] = "ガ 助詞 格助詞 が",
        ["好き"] = "スキ 名詞 形容動詞語幹 好き",
        ["飲む"] = "ノム 動詞 自立 飲む",
        ["も"] = "モ 助詞 係助詞 も",
        ["見"] = "ミ 動詞 自立 見る",
        ["ない"] = "ナイ 助動詞 * ない",
        ["これ"] = "コレ 名詞 代名詞 これ",
        ["時"] = "ジ 名詞 接尾 時",
        ["に"] = "ニ 助詞 格助詞 に",
        ["寝る"] = "ネル 動詞 自立 寝る",
        ["時半"] = "ジハン 名詞 接尾 時半",
        ["時間"] = "ジカン 名詞 副詞可能 時間",
        ["秒"] = "ビョウ 名詞 接尾 秒",
        ["待つ"] = "マツ 動詞 自立 待つ",
        ["週間"] = "シュウカン 名詞 接尾 週間",
        ["休む"] = "ヤスム 動詞 自立 休む",
        ["枚"] = "マイ 名詞 接尾 枚",
        ["買う"] = "カウ 動詞 自立 買う",
        ["円"] = "エン 名詞 接尾 円",
        ["度"] = "ド 名詞 接尾 度",
        ["月"] = "ツキ 名詞 接尾 月",
        ["会う"] = "アウ 動詞 自立 会う",
        ["分"] = "フン 名詞 接尾 分",
        ["歳"] = "サイ 名詞 接尾 歳",
        ["人"] = "ニン 名詞 接尾 人",
        ["いる"] = "イル 動詞 自立 いる",
        ["階"] = "カイ 名詞 接尾 階",
        ["杯"] = "ハイ 名詞 接尾 杯",
        ["日"] = "ニチ 名詞 接尾 日",
        ["一"] = "イチ 名詞 数 一",
        ["で"] = "デ 助詞 格助詞 で",
        ["行く"] = "イク 動詞 自立 行く",
        ["二"] = "ニ 名詞 数 二",
        ["回"] = "カイ 名詞 接尾 回",
        ["読む"] = "ヨム 動詞 自立 読む",
        ["水"] = "ミズ 名詞 一般 水",
        ["晩"] = "バン 名詞 接尾 晩",
        ["箱"] = "ハコ 名詞 接尾 箱",
        ["三"] = "サン 名詞 数 三",
        ["何/数"] = "ナン 名詞 数 何",
        ["冊"] = "サツ 名詞 接尾 冊",
        ["年"] = "ネン 名詞 接尾 年",
        ["住む"] = "スム 動詞 自立 住む",
        ["センチ"] = "センチ 名詞 接尾 センチ",
        ["でしょ"] = "デショ 助動詞 * です",
        ["う"] = "ウ 助動詞 * う",
        ["食べ"] = "タベ 動詞 自立 食べる",
        ["たい"] = "タイ 助動詞 * たい",
        ["今日"] = "キョウ 名詞 副詞可能 今日",
        ["７"] = "ナナ 名詞 数 ７",
        ["１"] = "イチ 名詞 数 １",
        ["０"] = "ゼロ 名詞 数 ０",
        ["きり"] = "キリ 名詞 非自立 きり",
        ["今"] = "イマ 名詞 副詞可能 今",
        ["いま"] = "イマ 名詞 副詞可能 いま",
        ["い"] = "イ 動詞 自立 いる",
        ["ます"] = "マス 助動詞 * ます",
        ["いらっしゃる"] = "イラッシャル 動詞 自立 いらっしゃる",
        ["いらっしゃい"] = "イラッシャイ 動詞 自立 いらっしゃる",
        ["くらい"] = "クライ 助詞 副助詞 くらい",
        ["来る"] = "クル 動詞 自立 来る",
        ["ぐらい"] = "グライ 助詞 副助詞 ぐらい",
        ["使う"] = "ツカウ 動詞 自立 使う",
        ["から"] = "カラ 助詞 格助詞 から",
        ["話す"] = "ハナス 動詞 自立 話す",
        ["百"] = "ヒャク 名詞 数 百",
        ["ある"] = "アル 動詞 自立 ある",
        ["本"] = "ホン 名詞 接尾 本",
        ["語"] = "ゴ 名詞 接尾 語",
        ["万"] = "マン 名詞 数 万",
        ["。"] = "。 記号 句点 。",
        ["あの"] = "アノ 連体詞 * あの",
        ["なら"] = "ナラ 助動詞 * だ",
        ["だっ"] = "ダッ 助動詞 * だ",
        ["た"] = "タ 助動詞 * た",
        ["つっ"] = "ツッ 動詞 自立 つる",
        ["つうじる"] = "ツウジル 動詞 自立 つうじる",
        ["てる"] = "テル 動詞 非自立 てる",
        ["月/一般"] = "ツキ 名詞 一般 月",
        ["あたり"] = "アタリ 名詞 接尾 あたり",
        ["当たり"] = "アタリ 名詞 一般 当たり",
        ["当り"] = "アタリ 名詞 接尾 当り",
        ["辺り"] = "アタリ 名詞 接尾 辺り",
        ["ごと"] = "ゴト 名詞 接尾 ごと",
        ["毎"] = "ゴト 名詞 接尾 毎",
        ["ぶん"] = "ブン 名詞 一般 ぶん",
        ["分/ブン"] = "ブン 名詞 接尾 分",
        ["おき"] = "オキ 名詞 接尾 おき",
        ["置き"] = "オキ 動詞 自立 置く",
        ["ずつ"] = "ズツ 助詞 副助詞 ずつ",
        ["半"] = "ハン 名詞 接尾 半",
        ["はん"] = "ハン 名詞 接尾 はん",
        ["ほど"] = "ホド 助詞 副助詞 ほど",
        ["程"] = "ホド 助詞 副助詞 程",
        ["位"] = "イ 名詞 接尾 位",
        ["ぶり"] = "ブリ 名詞 接尾 ぶり",
        ["振り"] = "ブリ 名詞 接尾 振り",
        ["余り"] = "アマリ 名詞 接尾 余り",
        ["あまり"] = "アマリ 名詞 接尾 あまり",
        ["以上"] = "イジョウ 名詞 非自立 以上",
        ["以内"] = "イナイ 名詞 非自立 以内",
        ["以下"] = "イカ 名詞 非自立 以下",
        ["未満"] = "ミマン 名詞 接尾 未満",
        ["後"] = "ゴ 名詞 接尾 後",
        ["たら"] = "タラ 助動詞 * た",
        ["あいだ"] = "アイダ 名詞 副詞可能 あいだ",
        ["あと"] = "アト 名詞 副詞可能 あと",
        ["のち"] = "ノチ 名詞 副詞可能 のち",
        ["ちかく"] = "チカク 名詞 副詞可能 ちかく",
        ["まえ"] = "マエ 名詞 副詞可能 まえ",
        ["近く"] = "チカク 名詞 副詞可能 近く",
        ["強"] = "キョウ 名詞 接尾 強",
        ["弱"] = "ジャク 名詞 接尾 弱",
        ["ばかり"] = "バカリ 助詞 副助詞 ばかり",
        ["月余"] = "ゲツヨ 名詞 一般 月余",
        ["月足らず"] = "ツキタラズ 名詞 一般 月足らず",
        ["月間"] = "ゲッカン 名詞 一般 月間",
        ["月ごろ"] = "ツキゴロ 名詞 副詞可能 月ごろ",
        ["月末"] = "ゲツマツ 名詞 副詞可能 月末",
        ["以降"] = "イコウ 名詞 副詞可能 以降",
        ["前半"] = "ゼンハン 名詞 一般 前半",
        ["後半"] = "コウハン 名詞 副詞可能 後半",
        ["前"] = "マエ 名詞 副詞可能 前",
        ["着く"] = "ツク 動詞 自立 着く",
        ["割"] = "ワリ 名詞 接尾 割",
        ["腹"] = "ハラ 名詞 一般 腹",
        ["咲き"] = "ザキ 名詞 接尾 咲き",
        ["旅"] = "タビ 名詞 サ変接続 旅",
        ["する"] = "スル 動詞 自立 する",
        ["し"] = "シ 動詞 自立 する",
        ["ごろ"] = "ゴロ 名詞 接尾 ごろ",
        ["なく"] = "ナク 形容詞 自立 ない",
        ["静か"] = "シズカ 名詞 形容動詞語幹 静か",
        ["増し"] = "マシ 動詞 自立 増す",
        ["か月"] = "カゲツ 名詞 接尾 か月",
        ["か国"] = "カコク 名詞 接尾 か国",
        ["十分"] = "ジュウブン 名詞 形容動詞語幹 十分",
        ["に/副詞化"] = "ニ 助詞 副詞化 に",
        ["人気"] = "ニンキ 名詞 一般 人気",
        ["の/格助詞"] = "ノ 助詞 格助詞 の",
        ["一月"] = "イチガツ 名詞 副詞可能 一月",
        ["何分"] = "ナニブン 副詞 一般 何分",
        ["かかる"] = "カカル 動詞 自立 かかる",
        ["一つ"] = "ヒトツ 名詞 一般 一つ",
        ["一番"] = "イチバン 名詞 副詞可能 一番",
        ["足す"] = "タス 動詞 自立 足す",
        ["何と"] = "ナント 副詞 一般 何と",
        ["生ビール"] = "ナマビール 名詞 一般 生ビール",
        ["𠮟"] = "* 記号 一般 *",
        ["る"] = "ル 助動詞 * り",
        ["とって返す"] = "トッテ:カエス 動詞 自立 とって:返す",
        ["と"] = "ト 助詞 並立助詞 と",
    };

    /// <summary>Each row of the closed table gives its reading.</summary>
    [Theory]
    [InlineData("何 です か", "何", "なん")]
    [InlineData("それ は 何 だ", "何", "なん")]
    [InlineData("何 の 歌", "何", "なん")]
    [InlineData("何 て 言う", "何", "なん")]
    [InlineData("何 でも 食べる", "何", "なん")]
    [InlineData("何 を 見る", "何", "なに")]
    [InlineData("何 が 好き", "何", "なに")]
    [InlineData("何 か 飲む", "何", "なに")]
    [InlineData("何 も 見 ない", "何", "なに")]
    [InlineData("何 食べる", "何", "なに")]
    [InlineData("何 これ", "何", "なに")]
    [InlineData("3 時 に 寝る", "時", "じ")]
    [InlineData("3 時半 に 寝る", "時半", "じはん")]
    [InlineData("3 時間 寝る", "時間", "じかん")]
    [InlineData("30 秒 待つ", "秒", "びょう")]
    [InlineData("2 週間 休む", "週間", "しゅうかん")]
    [InlineData("5 枚 買う", "枚", "まい")]
    [InlineData("100 円 です", "円", "えん")]
    [InlineData("38 度 です", "度", "ど")]
    [InlineData("4 月 に 会う", "月", "がつ")]
    [InlineData("10 分 待つ", "分", "ぷん")]
    [InlineData("5 分 待つ", "分", "ふん")]
    [InlineData("5 歳 です", "歳", "さい")]
    [InlineData("3 人 いる", "人", "にん")]
    [InlineData("5 階 です", "階", "かい")]
    [InlineData("1 杯 飲む", "杯", "ぱい")]
    [InlineData("4 日 に 会う", "日", "か")]
    [InlineData("一 人 で 行く", "一人", "ひとり")]
    [InlineData("二 人 で 行く", "二人", "ふたり")]
    [InlineData("一 回 読む", "一回", "いっかい")]
    [InlineData("一 杯 の 水", "一杯", "いっぱい")]
    [InlineData("一 週間 休む", "一週間", "いっしゅうかん")]
    [InlineData("一 晩 寝る", "一晩", "ひとばん")]
    [InlineData("一 箱 買う", "一箱", "ひとはこ")]
    [InlineData("三 分 待つ", "三分", "さんぷん")]
    [InlineData("何/数 歳 です か", "何歳", "なんさい")]
    [InlineData("何/数 冊 読む", "何冊", "なんさつ")]
    [InlineData("何/数 年 住む", "何年", "なんねん")]
    [InlineData("何/数 日 休む", "何日", "なんにち")]
    [InlineData("何/数 センチ です か", "何センチ", "なんせんち")]
    [InlineData("何/数 時 に 寝る", "何時", "なんじ")]
    [InlineData("何/数 人 いる", "何人", "なんにん")]
    public void Of_RowOfTheTable_GivesItsReading(string words, string word, string reading)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, reading, true, null), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>The other forms, numbers and contexts that a row names give its reading too.</summary>
    [Theory]
    [InlineData("何 でしょ う", "何", "なん")]
    [InlineData("何 食べ たい", "何", "なに")]
    [InlineData("今日 何/数 買う", "何", "なに")]
    [InlineData("７ 時 に 寝る", "時", "じ")]
    [InlineData("1 月 に 会う", "月", "がつ")]
    [InlineData("9 月 に 会う", "月", "がつ")]
    [InlineData("10 月 に 会う", "月", "がつ")]
    [InlineData("12 月 に 会う", "月", "がつ")]
    [InlineData("3 月/一般 の 旅", "月", "がつ")]
    [InlineData("3 月 以降 に 会う", "月", "がつ")]
    [InlineData("3 月/一般 前半 に 会う", "月", "がつ")]
    [InlineData("3 月 後半 に 会う", "月", "がつ")]
    [InlineData("1 分 待つ", "分", "ぷん")]
    [InlineData("3 分 待つ", "分", "ぷん")]
    [InlineData("4 分 待つ", "分", "ぷん")]
    [InlineData("6 分 待つ", "分", "ぷん")]
    [InlineData("8 分 待つ", "分", "ぷん")]
    [InlineData("１ ０ 分 待つ", "分", "ぷん")]
    [InlineData("2 分 待つ", "分", "ふん")]
    [InlineData("7 分 待つ", "分", "ふん")]
    [InlineData("19 分 待つ", "分", "ふん")]
    [InlineData("10 時 5 分 に 寝る", "分", "ふん")]
    [InlineData("120 歳 です", "歳", "さい")]
    [InlineData("11 人 いる", "人", "にん")]
    [InlineData("14 日 に 会う", "日", "か")]
    [InlineData("24 日 に 会う", "日", "か")]
    [InlineData("一 人 きり だ", "一人", "ひとり")]
    [InlineData("一 人 行く", "一人", "ひとり")]
    [InlineData("今日 は 一 人", "一人", "ひとり")]
    [InlineData("二 人 行く", "二人", "ふたり")]
    [InlineData("今日 は 二 人", "二人", "ふたり")]
    [InlineData("今 何/数 時", "何時", "なんじ")]
    [InlineData("いま 何/数 時", "何時", "なんじ")]
    [InlineData("何/数 人 い ます か", "何人", "なんにん")]
    [InlineData("何/数 人 いらっしゃる", "何人", "なんにん")]
    [InlineData("何/数 人 いらっしゃい ます か", "何人", "なんにん")]
    [InlineData("何/数 人 くらい 来る", "何人", "なんにん")]
    [InlineData("何/数 人 ぐらい 来る", "何人", "なんにん")]
    public void Of_OtherCaseOfARow_GivesItsReading(string words, string word, string reading)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, reading, true, null), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>A word of the two classes that no row reads is held back, whatever the analyser says.</summary>
    [Theory]
    [InlineData("何 に 使う", "何")]
    [InlineData("何 から 話す", "何")]
    [InlineData("何/数 百 も ある", "何")]
    [InlineData("3 本 買う", "本")]
    [InlineData("二 本 買う", "二本")]
    [InlineData("何/数 語 を 話す", "何語")]
    [InlineData("一 日 休む", "一日")]
    [InlineData("3 万 円 です", "万円")]
    [InlineData("1 月余 休む", "月余")]
    [InlineData("1 月足らず で 行く", "月足らず")]
    [InlineData("1 月間 休む", "月間")]
    [InlineData("3 月ごろ 会う", "月ごろ")]
    [InlineData("3 月末 に 会う", "月末")]
    public void Of_WordWithoutARow_IsHeldBack(string words, string word)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, null, false, HeldBack), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>A word that has a row, in a context or with a number that the row leaves out, is held back.</summary>
    [Theory]
    [InlineData("それ は 何", "何")]
    [InlineData("それ は 何 。", "何")]
    [InlineData("あの 歌 何/数 。", "何")]
    [InlineData("何 なら 行く", "何")]
    [InlineData("何 だっ た", "何")]
    [InlineData("何 つっ てる", "何")]
    [InlineData("何 つうじる", "何")]
    [InlineData("それ は 何 だ/フィラー", "何")]
    [InlineData("何 てる 歌", "何")]
    [InlineData("0 月 に 会う", "月")]
    [InlineData("13 月 に 会う", "月")]
    [InlineData("1 月/一般 あたり 10 枚 買う", "月")]
    [InlineData("1 月/一般 当たり 10 枚 買う", "月")]
    [InlineData("1 月/一般 当り 10 枚 買う", "月")]
    [InlineData("1 月 辺り 10 枚 買う", "月")]
    [InlineData("1 月/一般 ごと に 買う", "月")]
    [InlineData("1 月/一般 毎 に 買う", "月")]
    [InlineData("1 月/一般 ぶん を 買う", "月")]
    [InlineData("1 月/一般 分/ブン を 買う", "月")]
    [InlineData("1 月/一般 おき に 買う", "月")]
    [InlineData("1 月 置き に 買う", "月")]
    [InlineData("1 月 ずつ 休む", "月")]
    [InlineData("1 月/一般 半 休む", "月")]
    [InlineData("1 月/一般 はん 休む", "月")]
    [InlineData("1 月/一般 ほど 休む", "月")]
    [InlineData("1 月 程 休む", "月")]
    [InlineData("1 月 くらい 休む", "月")]
    [InlineData("1 月 ぐらい 休む", "月")]
    [InlineData("1 月/一般 位 休む", "月")]
    [InlineData("1 月/一般 ぶり に 会う", "月")]
    [InlineData("1 月/一般 振り に 会う", "月")]
    [InlineData("1 月/一般 余り 休む", "月")]
    [InlineData("1 月/一般 あまり 休む", "月")]
    [InlineData("1 月 以上 休む", "月")]
    [InlineData("1 月 以内 に 行く", "月")]
    [InlineData("1 月 以下 です", "月")]
    [InlineData("1 月/一般 未満 です", "月")]
    [InlineData("1 月 前 に 会う", "月")]
    [InlineData("1 月 後 に 会う", "月")]
    [InlineData("1 月 ばかり 休む", "月")]
    [InlineData("1 月 弱 休む", "月")]
    [InlineData("1 月 強 休む", "月")]
    [InlineData("1 月 近く 休む", "月")]
    [InlineData("1 月 ちかく 休む", "月")]
    [InlineData("1 月 のち 休む", "月")]
    [InlineData("1 月 まえ 休む", "月")]
    [InlineData("1 月 あと 休む", "月")]
    [InlineData("1 月 あいだ 休む", "月")]
    [InlineData("1 月 たら 休む", "月")]
    [InlineData("0 分 待つ", "分")]
    [InlineData("3 分 の 1 です", "分")]
    [InlineData("3 分 前 に 着く", "分")]
    [InlineData("38 度 3 分 です", "分")]
    [InlineData("3 割 1 分 です", "分")]
    [InlineData("腹 8 分 です", "分")]
    [InlineData("5 分 の 1 です", "分")]
    [InlineData("7 分 咲き です", "分")]
    [InlineData("37 度 5 分 です", "分")]
    [InlineData("3 割 5 分 です", "分")]
    [InlineData("腹 7 分 です", "分")]
    [InlineData("20 歳 です", "歳")]
    [InlineData("1 人 いる", "人")]
    [InlineData("2 人 いる", "人")]
    [InlineData("3 階 です", "階")]
    [InlineData("13 階 です", "階")]
    [InlineData("2 杯 飲む", "杯")]
    [InlineData("5 日 に 会う", "日")]
    [InlineData("34 日 です", "日")]
    [InlineData("一 人 旅 が 好き", "一人")]
    [InlineData("二 人 旅 が 好き", "二人")]
    [InlineData("一 度 に 食べる", "一度")]
    [InlineData("三 分 の 一 です", "三分")]
    [InlineData("三 分 前 に 着く", "三分")]
    [InlineData("三 分 する", "三分")]
    [InlineData("三 割 三 分 です", "三分")]
    [InlineData("三 度 三 分 です", "三分")]
    [InlineData("7 分 三 分 です", "三分")]
    [InlineData("三 分 し て 食べる", "三分")]
    [InlineData("何/数 時 です か", "何時")]
    [InlineData("何/数 時 ごろ 寝る", "何時")]
    [InlineData("何/数 時 に なく 静か だ", "何時")]
    [InlineData("何/数 時 に も 増し て 静か だ", "何時")]
    [InlineData("何/数 人 です か", "何人")]
    public void Of_OutsideTheConditionOfARow_IsHeldBack(string words, string word)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, null, false, HeldBack), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>分 twice is a share of ten, ごぶごぶ, so neither of them is a minute.</summary>
    [Theory]
    [InlineData("5 分 5 分 です")]
    [InlineData("6 分 4 分 です")]
    public void Of_PartAfterAPart_HoldsBothBack(string words)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal([new SentenceWord(1, "分", null, false, HeldBack), new SentenceWord(3, "分", null, false, HeldBack)], result);
    }

    /// <summary>何 before a counter that starts with か is part of that word, so the rule for 何か does not read it.</summary>
    [Theory]
    [InlineData("何/数 か月 です か", "何か月")]
    [InlineData("何/数 か国 です か", "何か国")]
    public void Of_CounterThatStartsWithKa_IsOneWordWithItsNumber(string words, string word)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal([new SentenceWord(0, word, null, false, HeldBack)], result);
    }

    /// <summary>A word with two common readings is held back when the analyser gives it whole, whatever follows it.</summary>
    [Theory]
    [InlineData("十分 です", "十分")]
    [InlineData("十分 に/副詞化 寝る", "十分")]
    [InlineData("人気 が ある", "人気")]
    [InlineData("人気 の/格助詞 ある 歌 です", "人気")]
    [InlineData("一月 に 会う", "一月")]
    [InlineData("何分 かかる", "何分")]
    public void Of_WholeWordWithTwoReadings_IsHeldBack(string words, string word)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, null, false, HeldBack), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>Every other word keeps the reading of the analyser, a number word that the analyser gives whole too.</summary>
    [Theory]
    [InlineData("一つ 買う", "一つ", "ひとつ")]
    [InlineData("一番 です", "一番", "いちばん")]
    [InlineData("三 を 足す", "三", "さん")]
    [InlineData("何と 言う", "何と", "なんと")]
    [InlineData("生ビール を 飲む", "生ビール", "なまびーる")]
    public void Of_OrdinaryWord_KeepsTheReadingOfTheAnalyser(string words, string word, string reading)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, reading, false, null), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>A word that the analyser cannot read, or whose reading is not kana only, has none.</summary>
    [Theory]
    [InlineData("𠮟 る", "𠮟")]
    [InlineData("とって返す", "とって返す")]
    public void Of_NoKanaReading_HasNoReading(string words, string word)
    {
        // Arrange
        (string sentence, IReadOnlyList<FakeToken> tokens) = Analysed(words);

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of(sentence, tokens);

        // Assert
        Assert.Equal(new SentenceWord(sentence.IndexOf(word, StringComparison.Ordinal), word, null, false, NoReading), Assert.Single(result, w => w.Text == word));
    }

    /// <summary>The analyser drops a space; the words still stand at their place in the sentence, and a word without a kanji is not among them.</summary>
    [Fact]
    public void Of_SentenceWithSpaces_GivesTheKanjiWordsAtTheirPlace()
    {
        // Arrange
        IReadOnlyList<FakeToken> tokens = Analysed("水 と 水 を 3 枚 買う").Tokens;

        // Act
        IReadOnlyList<SentenceWord> result = SentenceWords.Of("水と 水を 3枚 買う", tokens);

        // Assert
        Assert.Equal(
            [
                new SentenceWord(0, "水", "みず", false, null),
                new SentenceWord(3, "水", "みず", false, null),
                new SentenceWord(7, "枚", "まい", true, null),
                new SentenceWord(9, "買う", "かう", false, null),
            ],
            result);
    }

    private static (string Sentence, IReadOnlyList<FakeToken> Tokens) Analysed(string words)
    {
        FakeToken[] tokens = [.. words.Split(' ').Select(Token)];
        return (string.Concat(tokens.Select(t => t.Surface)), tokens);
    }

    private static FakeToken Token(string word)
    {
        string surface = word.Split('/')[0];
        string[] fields = (surface.All(char.IsAsciiDigit) ? "* 名詞 数 *" : s_analyser[word]).Split(' ');
        return new FakeToken(surface, fields[0], fields[1], fields[2], fields[3]);
    }
}
