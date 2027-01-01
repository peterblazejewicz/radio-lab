// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using LabRadio.Contracts;
using LabRadio.Director.Host.LanPage;
using LabRadio.Shared.Hosting;
using LabRadio.Shared.Personas;

namespace LabRadio.Director.Host.Newsroom;

/// <summary>
/// Writes the page of the newsroom: each persona with its card, and empty places that the script of the page fills with the states. The markup
/// is made as that of the page of the programme: every text is encoded, nothing is inline, and it is also well-formed XML.
/// </summary>
internal static class NewsroomPage
{
    /// <summary>What a place shows until the script has the first states.</summary>
    private const string Unknown = "unknown";

    /// <summary>The terms of the cards that a reader cannot know, with their meaning. Every source that a card cites is here by its short name.</summary>
    private static readonly (string Term, string Meaning)[] s_notes =
    [
        (RecordJson.NameOf(LimitMark.Period), "The limit is a rule of a newsroom of the 1940s. Its source follows, with the printed page."),
        (RecordJson.NameOf(LimitMark.Project), "The limit is a decision of this project."),
        ("S", "Singleton, London Calling the World (1943)."),
        ("HB42", "BBC Handbook 1942."),
        ("YB45", "BBC Year Book 1945."),
        (RecordJson.NameOf(PersonaKind.Llm), "A language model does the work."),
        (RecordJson.NameOf(PersonaKind.Tool), "A tool with a model of its own does the work, not a language model."),
        (RecordJson.NameOf(PersonaKind.Mechanical), "Code alone does the work."),
        ("Count", "What the persona has passed on since the last preparation began. The two personas of the broadcast count from the start of the block on air, and the one that lays out the day from the start of the broadcast day. The persona that reads the feeds keeps its count until it reads them again."),
        ("Block", "The planned start of the block that the persona works for, or last worked for. Work for no block shows none."),
    ];

    /// <summary>The page.</summary>
    /// <param name="cards">The cards of the personas.</param>
    /// <param name="zone">The time zone of the programme, in which the script writes the start times.</param>
    /// <returns>The HTML.</returns>
    public static string Render(PersonaCards cards, TimeZoneInfo zone)
    {
        StringBuilder html = new(
            $"""
            <!DOCTYPE html>
            <html lang="en"><head><meta charset="utf-8" /><meta name="viewport" content="width=device-width" /><title>Newsroom, {StationIdentity.Name}</title>
            <link rel="stylesheet" href="{NewsroomRoutes.StyleRoute}" /><script type="module" src="{NewsroomRoutes.DisplayRoute}"></script></head>
            <body><nav><a href="{LanPageRoutes.PageRoute}">Programme</a> <a href="#notes">Notes on the cards</a></nav>
            <main id="newsroom" data-time-zone="{PageRenderer.Encode(zone.Id)}"><h1>Newsroom</h1><p id="connection" role="status">Connecting.</p>

            """);
        foreach (PersonaCard card in cards.Cards)
        {
            Persona(html, card);
        }

        html.Append("<section id=\"notes\"><h2>Notes on the cards</h2><dl>");
        foreach ((string term, string meaning) in s_notes)
        {
            html.Append("<dt>").Append(term).Append("</dt><dd>").Append(meaning).Append("</dd>");
        }

        return html.Append("</dl></section></main></body></html>\n").ToString();
    }

    private static void Persona(StringBuilder html, PersonaCard card)
    {
        string id = RecordJson.NameOf(card.Id);
        string name = PageRenderer.Encode(card.Name);
        html.Append(
            $"""
            <section data-persona="{id}"><h2>{name}</h2>
            <p>State: <strong id="{id}-state">{Unknown}</strong><span data-old="" hidden=""> (old)</span>. Started: <span id="{id}-started">{Unknown}</span>. Count: <span id="{id}-count">{Unknown}</span>.<span id="{id}-block"></span></p>
            <details><summary>Card: {name}</summary><p>{PageRenderer.Encode(card.Responsibility)}</p><p>Kind: {RecordJson.NameOf(card.Kind)}</p>
            <h3>Skills</h3><ul>
            """);
        foreach (PersonaSkill skill in card.Skills)
        {
            html.Append("<li>").Append(PageRenderer.Encode(skill.Name)).Append(": ").Append(PageRenderer.Encode(skill.Description)).Append("</li>");
        }

        html.Append("</ul><h3>Limits</h3><ul>");
        foreach (PersonaLimit limit in card.Limits)
        {
            html.Append("<li>").Append(PageRenderer.Encode(limit.Text)).Append(" [").Append(RecordJson.NameOf(limit.Mark));
            if (limit.Source is not null)
            {
                html.Append(", ").Append(PageRenderer.Encode(limit.Source));
            }

            html.Append(']').Append(limit.Enforced ? string.Empty : " <strong>No code enforces this limit.</strong>").Append("</li>");
        }

        html.Append("</ul></details></section>\n");
    }
}
