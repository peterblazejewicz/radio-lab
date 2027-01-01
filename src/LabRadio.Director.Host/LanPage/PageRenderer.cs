// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using LabRadio.Contracts;
using LabRadio.Director.Host.Newsroom;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Workflow;
using LabRadio.Shared.Configuration;
using LabRadio.Shared.Hosting;

namespace LabRadio.Director.Host.LanPage;

/// <summary>What the page shows. Its name, in snake_case, is the state of the page's <c>main</c> element.</summary>
internal enum PageState
{
    /// <summary>A block is on air, of the timetable or of a development run.</summary>
    Current,

    /// <summary>The broadcast is paused, and no block has begun.</summary>
    Paused,

    /// <summary>The time of a block has come, and it is late or was given up; or a development run waits.</summary>
    NotOnAir,

    /// <summary>The timetable is empty.</summary>
    NothingPlanned,

    /// <summary>The first block of this day, or of the next one, is still to come.</summary>
    BeforeFirstProgramme,
}

/// <summary>
/// Writes the sign-in form and the page of the day as HTML5 with no script and no inline style. Every text goes through
/// the HTML encoder, and only an absolute <c>https</c> URL becomes a link. The markup is also well-formed XML (every element closed,
/// every attribute with a value), and its <c>data-</c> attributes name the parts of the page for a reader that checks them.
/// </summary>
internal static class PageRenderer
{
    /// <summary>The attribute of the page's <c>main</c> element, and of each block of the day, that names its state.</summary>
    internal const string StateAttribute = "data-state";

    /// <summary>The text of a refused sign-in, wrong token and rate limit alike.</summary>
    private const string SignInFailed = "Sign-in failed.";

    /// <summary>The mark of a news fallback.</summary>
    private const string EarlierBulletin = "Earlier bulletin";

    /// <summary>The mark of a development run in the heading.</summary>
    private const string DevelopmentRun = "development run";

    /// <summary>The credit of the synthetic English voice.</summary>
    private const string KokoroCredit = "English voice: Kokoro, a synthetic voice, https://huggingface.co/hexgrad/Kokoro-82M, Apache-2.0";

    private const string StartFormat = "HH:mm";
    private const string SlotFormat = "yyyy-MM-dd " + StartFormat;

    /// <summary>
    /// Encodes markup characters and everything outside the ranges of English and Japanese text, which stays readable in the page
    /// source.
    /// </summary>
    private static readonly HtmlEncoder s_encoder = HtmlEncoder.Create(
        UnicodeRanges.BasicLatin,
        UnicodeRanges.CjkUnifiedIdeographs,
        UnicodeRanges.Hiragana,
        UnicodeRanges.Katakana,
        UnicodeRanges.CjkSymbolsandPunctuation,
        UnicodeRanges.HalfwidthandFullwidthForms);

    /// <summary>The sign-in form; after a refused attempt it says that sign-in failed, never why.</summary>
    /// <param name="failed">Whether the attempt before was refused.</param>
    /// <returns>The HTML.</returns>
    public static string SignIn(bool failed)
    {
        StringBuilder html = Start();
        html.Append("<main><h1>" + StationIdentity.Name + "</h1>");
        if (failed)
        {
            html.Append("<p role=\"alert\">").Append(SignInFailed).Append("</p>");
        }

        const string Field = LanPageRoutes.CredentialField;
        html.Append("<form method=\"post\" action=\"").Append(LanPageRoutes.SignInRoute).Append("\"><p><label for=\"").Append(Field)
            .Append("\">LAN page token</label> <input id=\"").Append(Field).Append("\" name=\"").Append(Field)
            .Append("\" type=\"password\" autocomplete=\"current-password\" required=\"\" /></p><p><button type=\"submit\">Sign in</button></p></form></main>");
        return End(html);
    }

    /// <summary>
    /// The page: the link to the newsroom, the block on air by unit with its marks and credits, or why there is none, and the blocks of the day.
    /// </summary>
    /// <param name="day">What the station does today.</param>
    /// <param name="order">The running order of the block on air with its fill; null without one.</param>
    /// <param name="summary">The segment summary of the block on air; null without one.</param>
    /// <param name="poolEnglish">The English sentence of each pool pair by pair id, for a pair whose English the running order lacks.</param>
    /// <param name="feeds">The feed list, for the titles of the shows.</param>
    /// <param name="clock">The programme clock, for the starts in local time.</param>
    /// <returns>The HTML.</returns>
    public static string Page(DayState day, RunningOrder? order, SegmentSummary? summary, IReadOnlyDictionary<string, string> poolEnglish, IReadOnlyList<FeedDefinition> feeds, ProgrammeClock clock)
    {
        PageState state = day.OnAir is not null ? PageState.Current
            : day.IsPaused ? PageState.Paused
            : day.OfNow is not null ? PageState.NotOnAir
            : day.Blocks.Count == 0 ? PageState.NothingPlanned
            : PageState.BeforeFirstProgramme;
        StringBuilder html = Start();
        html.Append("<nav><a href=\"" + NewsroomRoutes.PageRoute + "\">Newsroom</a></nav><main ").Append(StateAttribute).Append("=\"").Append(RecordJson.NameOf(state)).Append("\">");
        if (day.OfNow is { } ofNow)
        {
            Heading(html, ofNow.Block.Id);
        }
        else
        {
            html.Append("<h1>" + StationIdentity.Name + "</h1>");
        }

        if (day.IsPaused)
        {
            html.Append("<p>The broadcast is paused.</p>");
        }
        else if (day.Blocks.Count == 0)
        {
            html.Append("<p>No broadcast is planned.</p>");
        }

        if (day.OfNow is { State: not BlockState.OnAir } waiting)
        {
            html.Append("<p>Not on air: ").Append(WordsOf(waiting.State)).Append(".</p>");
        }
        else if (day.OfNow is null && day.NextStart is { } nextStart)
        {
            html.Append("<p>Next programme; it starts at:</p><p data-slot=\"\">").Append(clock.LocalTime(nextStart).ToString(SlotFormat, CultureInfo.InvariantCulture)).Append("</p>");
        }

        if (order is not null)
        {
            Programme(html, order, summary, poolEnglish);
        }

        Blocks(html, day.Blocks, feeds, clock);
        html.Append("</main>");
        return End(html);
    }

    /// <summary>The blocks of the day, each with its planned start, its parts, its shows or the block that it repeats, and its state; nothing without a block.</summary>
    private static void Blocks(StringBuilder html, IReadOnlyList<DayBlock> blocks, IReadOnlyList<FeedDefinition> feeds, ProgrammeClock clock)
    {
        if (blocks.Count == 0)
        {
            return;
        }

        html.Append("<h2>Blocks of the day</h2><ul>");
        foreach (DayBlock entry in blocks)
        {
            Block block = entry.Block;
            List<string> parts = [];
            if (block.News)
            {
                parts.Add("news");
            }

            if (block.Pairs)
            {
                parts.Add("pairs");
            }

            parts.AddRange(block.Shows.Select(id => feeds.First(f => f.Id == id).ShowTitle!));
            if (block.Repeats is { } source)
            {
                parts.Add("Repeat of " + ProgrammeIds.StartOf(source).ToString(StartFormat, CultureInfo.InvariantCulture));
            }

            html.Append("<li data-block=\"").Append(Encode(block.Id)).Append("\" ").Append(StateAttribute).Append("=\"").Append(RecordJson.NameOf(entry.State)).Append("\">")
                .Append(clock.LocalTime(block.PlannedStart).ToString(StartFormat, CultureInfo.InvariantCulture))
                .Append(": ").Append(Encode(string.Join(", ", parts)))
                .Append("; ").Append(WordsOf(entry.State)).Append("</li>");
        }

        html.Append("</ul>");
    }

    private static string WordsOf(BlockState state) => RecordJson.NameOf(state).Replace('_', ' ');

    private static void Programme(StringBuilder html, RunningOrder order, SegmentSummary? summary, IReadOnlyDictionary<string, string> poolEnglish)
    {
        bool fallback = summary?.Segments.Any(s => s.Kind == SegmentKind.News && s.Status == SegmentStatus.Fallback) == true;
        HashSet<int> playlist = [.. Playlist(order).Select(e => e.Index)];
        foreach (RunningOrderEntry[] unit in RunningOrderUnits.Of(order))
        {
            UnitKind kind = KindOf(unit);
            html.Append("<section data-unit=\"").Append(unit[0].Unit.ToString(CultureInfo.InvariantCulture)).Append("\" data-kind=\"").Append(RecordJson.NameOf(kind)).Append("\">");
            if (fallback && kind == UnitKind.News)
            {
                // The mark goes on the first news unit only.
                html.Append("<p data-fallback=\"\">").Append(EarlierBulletin).Append("</p>");
                fallback = false;
            }

            HashSet<string> pairsShown = new(StringComparer.Ordinal);
            foreach (RunningOrderEntry entry in unit)
            {
                if (RunningOrderUnits.IsPair(entry.Kind))
                {
                    if (entry.RefIds.Count > 0 && pairsShown.Add(entry.RefIds[0]))
                    {
                        Pair(html, entry.RefIds[0], unit, poolEnglish, playlist);
                    }
                }
                else if (entry.Kind is EntryKind.Episode or EntryKind.Story)
                {
                    html.Append("<p data-room-speaker-only=\"\">On the room speaker only: ").Append(entry.Replay ? RunningOrderExecutor.RepeatMark : string.Empty).Append(Encode(entry.DisplayText)).Append('.');
                    if (entry.Credit is not null)
                    {
                        html.Append(' ').Append(Encode(entry.Credit)).Append('.');
                    }

                    if (entry.PublisherLink is not null)
                    {
                        html.Append(' ');
                        Link(html, entry.PublisherLink);
                    }

                    html.Append("</p>");
                }
                else
                {
                    html.Append("<p data-entry=\"").Append(entry.Index.ToString(CultureInfo.InvariantCulture)).Append("\">").Append(Encode(entry.DisplayText)).Append("</p>");
                    Audio(html, entry, playlist);
                }
            }

            html.Append("</section>");
        }

        foreach (SegmentSummaryEntry omitted in summary?.Segments.Where(s => s.Status == SegmentStatus.Omitted) ?? [])
        {
            string name = RecordJson.NameOf(omitted.Kind);
            html.Append("<p data-omitted=\"").Append(name).Append("\">Not in this programme: ").Append(name).Append("</p>");
        }

        Credits(html, order);
    }

    /// <summary>
    /// The entries whose audio the page offers: every entry of every unit, a unit's link included, by unit in index order; the podcast and
    /// story units and their links are left out. The audio route serves the keys of these entries only.
    /// </summary>
    /// <param name="order">The running order.</param>
    /// <returns>The entries.</returns>
    public static IEnumerable<RunningOrderEntry> Playlist(RunningOrder order) =>
        RunningOrderUnits.Of(order).Where(u => KindOf(u) is not (UnitKind.Podcast or UnitKind.Story)).SelectMany(u => u);

    /// <summary>
    /// One pair: its Japanese sentence, its English sentence from the running order or else from the pool, and its credit line; a pair
    /// with neither shows its Japanese only. Each sentence from the running order is followed by its audio.
    /// </summary>
    private static void Pair(StringBuilder html, string pairId, IEnumerable<RunningOrderEntry> unit, IReadOnlyDictionary<string, string> poolEnglish, HashSet<int> playlist)
    {
        RunningOrderEntry[] entries = [.. unit.Where(e => e.RefIds.Count > 0 && e.RefIds[0] == pairId)];
        html.Append("<div data-pair=\"").Append(Encode(pairId)).Append("\">");
        foreach (RunningOrderEntry japanese in entries.Where(e => e.Kind == EntryKind.PairJapanese))
        {
            html.Append("<p lang=\"ja\">").Append(Encode(japanese.DisplayText)).Append("</p>");
            Audio(html, japanese, playlist);
        }

        RunningOrderEntry? spoken = entries.FirstOrDefault(e => e.Kind == EntryKind.PairEnglish);
        string? english = spoken?.DisplayText ?? poolEnglish.GetValueOrDefault(pairId);
        if (english is not null)
        {
            html.Append("<p>").Append(Encode(english)).Append("</p>");
        }

        if (spoken is not null)
        {
            Audio(html, spoken, playlist);
        }

        if (entries.Select(e => e.Credit).FirstOrDefault(c => c is not null) is { } credit)
        {
            html.Append("<p data-credit=\"\">").Append(Encode(credit)).Append("</p>");
        }

        html.Append("</div>");
    }

    /// <summary>The credits footer: the news source names, the podcast and story credits, the Tatoeba lines and the voice credit.</summary>
    private static void Credits(StringBuilder html, RunningOrder order)
    {
        html.Append("<footer data-credits=\"\">");
        foreach (string source in order.Entries.Where(e => e.Kind == EntryKind.NewsItem && e.Credit is not null).Select(e => e.Credit!).Distinct(StringComparer.Ordinal))
        {
            html.Append("<p>News: ").Append(Encode(source)).Append("</p>");
        }

        foreach (string podcast in order.Entries.Where(e => e.Kind == EntryKind.Episode && e.Credit is not null).Select(e => e.Credit!).Distinct(StringComparer.Ordinal))
        {
            html.Append("<p>Podcast: ").Append(Encode(podcast)).Append("</p>");
        }

        foreach (string story in order.Entries.Where(e => e.Kind == EntryKind.Story && e.Credit is not null).Select(e => e.Credit!).Distinct(StringComparer.Ordinal))
        {
            html.Append("<p>Story: ").Append(Encode(story)).Append("</p>");
        }

        foreach (string pair in order.Entries.Where(e => RunningOrderUnits.IsPair(e.Kind) && e.Credit is not null).Select(e => e.Credit!).Distinct(StringComparer.Ordinal))
        {
            html.Append("<p>").Append(Encode(pair)).Append("</p>");
        }

        html.Append("<p>").Append(Encode(KokoroCredit)).Append("</p></footer>");
    }

    private static void Heading(StringBuilder html, string programmeId)
    {
        html.Append("<h1 data-programme-id=\"").Append(Encode(programmeId)).Append("\">Programme ").Append(Encode(programmeId));
        if (ProgrammeIds.IsDevelopment(programmeId))
        {
            html.Append(", ").Append(DevelopmentRun);
        }

        html.Append("</h1>");
    }

    /// <summary>An absolute <c>https</c> URL as a link that sends no referrer; any other value as text.</summary>
    private static void Link(StringBuilder html, string value)
    {
        if (SettingParser.TryHttpsUrl(value, out _))
        {
            html.Append("<a href=\"").Append(Encode(value)).Append("\" rel=\"noreferrer\">").Append(Encode(value)).Append("</a>");
        }
        else
        {
            html.Append(Encode(value));
        }
    }

    /// <summary>The audio element of an entry of the playlist, which loads nothing before it is played; nothing for another entry.</summary>
    private static void Audio(StringBuilder html, RunningOrderEntry entry, HashSet<int> playlist)
    {
        if (playlist.Contains(entry.Index))
        {
            html.Append("<audio controls=\"\" preload=\"none\" src=\"").Append(LanPageRoutes.AudioRoute).Append('/').Append(Encode(entry.AudioKey)).Append("\"></audio>");
        }
    }

    // The running-order store refuses a unit without a kind.
    private static UnitKind KindOf(RunningOrderEntry[] unit) => RunningOrderUnits.KindOf(unit)!.Value;

    /// <summary>Encodes a text for markup or for the value of an attribute.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The encoded text.</returns>
    internal static string Encode(string text) => s_encoder.Encode(text);

    private static StringBuilder Start() =>
        new("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\" /><title>" + StationIdentity.Name + "</title></head><body>");

    private static string End(StringBuilder html) => html.Append("</body></html>\n").ToString();
}
