// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using LabRadio.Contracts;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Director.Host.Workflow;

namespace LabRadio.Director.Host.LanPage;

/// <summary>
/// Writes the sign-in form and the page of the current programme as HTML5 with no script and no inline style. Every text goes through
/// the HTML encoder, and only an absolute <c>https</c> URL becomes a link. The markup is also well-formed XML (every element closed,
/// every attribute with a value), and its <c>data-</c> attributes name the parts of the page for a reader that checks them.
/// </summary>
internal static class PageRenderer
{
    /// <summary>The text of a refused sign-in, wrong token and rate limit alike.</summary>
    private const string SignInFailed = "Sign-in failed.";

    /// <summary>The mark of a news fallback.</summary>
    private const string EarlierBulletin = "Earlier bulletin";

    /// <summary>The mark of a development run in the heading.</summary>
    private const string DevelopmentRun = "development run";

    /// <summary>The credit of the synthetic English voice.</summary>
    private const string KokoroCredit = "English voice: Kokoro, a synthetic voice, https://huggingface.co/hexgrad/Kokoro-82M, Apache-2.0";

    private const string IdentKind = "ident";
    private const string NewsKind = "news";
    private const string PairsKind = "pairs";
    private const string PodcastKind = "podcast";
    private const string SignOffKind = "sign_off";
    private const string SlotFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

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
        html.Append("<main><h1>Lab Radio</h1>");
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

    /// <summary>The page: the current programme by unit with its marks and credits, or the state of the day without one.</summary>
    /// <param name="current">The current programme or the day state.</param>
    /// <param name="poolEnglish">The English sentence of each pool pair by pair id, for a pair whose English the running order lacks.</param>
    /// <returns>The HTML.</returns>
    public static string Page(CurrentProgramme current, IReadOnlyDictionary<string, string> poolEnglish)
    {
        StringBuilder html = Start();
        html.Append("<main data-state=\"").Append(JsonNamingPolicy.SnakeCaseLower.ConvertName(current.State.ToString())).Append("\">");
        switch (current.State)
        {
            case ProgrammeDayState.BeforeFirstProgramme:
                html.Append("<h1>Lab Radio</h1><p>No programme has been prepared yet.</p>");
                break;
            case ProgrammeDayState.SkippedDay:
                Heading(html, current.ProgrammeId!);
                html.Append("<p>Today's programme was skipped.</p><p data-skip-reason=\"\">")
                    .Append(current.SkipReason is { } reason ? JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString()) : string.Empty).Append("</p>");
                break;
            case ProgrammeDayState.NextProgramme:
            case ProgrammeDayState.InPreparation:
                Heading(html, current.ProgrammeId!);
                html.Append(current.State == ProgrammeDayState.InPreparation ? "<p>In preparation; it starts at (UTC):</p>" : "<p>Next programme; it starts at (UTC):</p>")
                    .Append("<p data-slot=\"\">").Append(current.StartAt!.Value.UtcDateTime.ToString(SlotFormat, CultureInfo.InvariantCulture)).Append("</p>");
                break;
            default:
                Programme(html, current.Order!, current.Segments, poolEnglish);
                break;
        }

        html.Append("</main>");
        return End(html);
    }

    private static void Programme(StringBuilder html, RunningOrder order, SegmentSummary? summary, IReadOnlyDictionary<string, string> poolEnglish)
    {
        Heading(html, order.ProgrammeId);
        bool fallback = summary?.Segments.Any(s => s.Kind == SegmentKind.News && s.Status == SegmentStatus.Fallback) == true;
        HashSet<int> playlist = [.. Playlist(order).Select(e => e.Index)];
        foreach (IGrouping<int, RunningOrderEntry> unit in Units(order))
        {
            string kind = KindOf(unit);
            html.Append("<section data-unit=\"").Append(unit.Key.ToString(CultureInfo.InvariantCulture)).Append("\" data-kind=\"").Append(kind).Append("\">");
            if (fallback && kind == NewsKind)
            {
                // The mark goes on the first news unit only.
                html.Append("<p data-fallback=\"\">").Append(EarlierBulletin).Append("</p>");
                fallback = false;
            }

            HashSet<string> pairsShown = new(StringComparer.Ordinal);
            foreach (RunningOrderEntry entry in unit)
            {
                if (entry.Kind is EntryKind.PairJapanese or EntryKind.PairEnglish)
                {
                    if (entry.RefIds.Count > 0 && pairsShown.Add(entry.RefIds[0]))
                    {
                        Pair(html, entry.RefIds[0], unit, poolEnglish, playlist);
                    }
                }
                else if (entry.Kind == EntryKind.Episode)
                {
                    html.Append("<p data-room-speaker-only=\"\">On the room speaker only: ").Append(Encode(entry.DisplayText)).Append('.');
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
            string name = JsonNamingPolicy.SnakeCaseLower.ConvertName(omitted.Kind.ToString());
            html.Append("<p data-omitted=\"").Append(name).Append("\">Not in this programme: ").Append(name).Append("</p>");
        }

        Credits(html, order);
    }

    /// <summary>
    /// The entries whose audio the page offers: every entry of every unit, a unit's link included, by unit in index order; the podcast
    /// unit and its link are left out. The audio route serves the keys of these entries only.
    /// </summary>
    /// <param name="order">The running order.</param>
    /// <returns>The entries.</returns>
    public static IEnumerable<RunningOrderEntry> Playlist(RunningOrder order) =>
        Units(order).Where(u => KindOf(u) != PodcastKind).SelectMany(u => u);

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

    /// <summary>The credits footer: the news source names, the podcast credit, the Tatoeba lines and the voice credit.</summary>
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

        foreach (string pair in order.Entries.Where(e => (e.Kind is EntryKind.PairJapanese or EntryKind.PairEnglish) && e.Credit is not null).Select(e => e.Credit!).Distinct(StringComparer.Ordinal))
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
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? url) && url.Scheme == Uri.UriSchemeHttps)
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

    /// <summary>The units of a running order in order, each with its entries in index order.</summary>
    private static IEnumerable<IGrouping<int, RunningOrderEntry>> Units(RunningOrder order) => order.Entries.OrderBy(e => e.Index).GroupBy(e => e.Unit);

    /// <summary>The kind of a unit, from its first entry that is not a link.</summary>
    private static string KindOf(IGrouping<int, RunningOrderEntry> unit) => KindOf(unit.FirstOrDefault(e => e.Kind != EntryKind.Link) ?? unit.First());

    /// <summary>The kind of the unit that an entry starts.</summary>
    private static string KindOf(RunningOrderEntry entry) => entry.Kind switch
    {
        EntryKind.Ident => IdentKind,
        EntryKind.PairJapanese or EntryKind.PairEnglish => PairsKind,
        EntryKind.Episode => PodcastKind,
        EntryKind.SignOff => SignOffKind,
        EntryKind.DateLine or EntryKind.Attribution or EntryKind.NewsItem => NewsKind,
        _ => throw new InvalidOperationException($"A unit cannot start with a {entry.Kind} entry."),
    };

    private static string Encode(string text) => s_encoder.Encode(text);

    private static StringBuilder Start() =>
        new("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\" /><title>Lab Radio</title></head><body>");

    private static string End(StringBuilder html) => html.Append("</body></html>\n").ToString();
}
