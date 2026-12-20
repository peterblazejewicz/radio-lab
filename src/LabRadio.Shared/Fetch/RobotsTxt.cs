// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;

namespace LabRadio.Shared.Fetch;

/// <summary>
/// A robots.txt parser after RFC 9309: groups of consecutive <c>user-agent</c> lines; the groups for the product
/// token (case-insensitive) win, else the <c>*</c> groups, each set combined; the longest matching <c>allow</c> or <c>disallow</c>
/// pattern wins and <c>allow</c> wins a tie; <c>*</c> matches any sequence and a final <c>$</c> anchors the end. A group that names
/// the token wins even with no rules. Any rule line, also one with an empty pattern, and any <c>crawl-delay</c> line end the run of
/// <c>user-agent</c> lines. The non-standard <c>crawl-delay</c> of the chosen groups is read as a non-negative number of seconds. A leading
/// byte order mark, comments, unknown lines, rules outside a group and empty patterns are ignored.
/// </summary>
public sealed class RobotsTxt
{
    private const string AnyAgent = "*";
    private const string UserAgentKey = "user-agent";
    private const string AllowKey = "allow";
    private const string DisallowKey = "disallow";
    private const string CrawlDelayKey = "crawl-delay";
    private const char Comment = '#';
    private const char Separator = ':';
    private const char Wildcard = '*';
    private const char EndAnchor = '$';
    private const char ByteOrderMark = '\uFEFF';

    private readonly List<Group> _groups;

    private RobotsTxt(List<Group> groups) => this._groups = groups;

    /// <summary>Parses a robots.txt body.</summary>
    /// <param name="text">The body text.</param>
    /// <returns>The rules.</returns>
    public static RobotsTxt Parse(string text)
    {
        if (text.StartsWith(ByteOrderMark))
        {
            text = text[1..];
        }

        List<Group> groups = [];
        Group? current = null;
        foreach (string raw in text.Split('\n'))
        {
            int comment = raw.IndexOf(Comment, StringComparison.Ordinal);
            string line = (comment >= 0 ? raw[..comment] : raw).Trim();
            int separator = line.IndexOf(Separator, StringComparison.Ordinal);
            if (separator <= 0)
            {
                continue;
            }

            string key = line[..separator].Trim().ToLowerInvariant();
            string value = line[(separator + 1)..].Trim();
            if (key == UserAgentKey)
            {
                if (current?.HasRuleLines != false)
                {
                    current = new Group([], []);
                    groups.Add(current);
                }

                current.Agents.Add(ProductToken(value));
            }
            else if (key is AllowKey or DisallowKey && current is not null)
            {
                current.HasRuleLines = true;
                if (value.Length > 0)
                {
                    current.Rules.Add(new Rule(key == AllowKey, value));
                }
            }
            else if (key == CrawlDelayKey && current is not null)
            {
                current.HasRuleLines = true;
                if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds))
                {
                    current.HasInvalidCrawlDelay = true;
                }
                else if (current.CrawlDelay is null)
                {
                    current.CrawlDelay = seconds < TimeSpan.MaxValue.TotalSeconds ? TimeSpan.FromSeconds(seconds) : TimeSpan.MaxValue;
                }
            }
        }

        return new RobotsTxt(groups);
    }

    /// <summary>Whether a path may be fetched by a crawler with the product token.</summary>
    /// <param name="productToken">The product token, for example <c>LabRadio</c>.</param>
    /// <param name="pathAndQuery">The path and query of the URL.</param>
    /// <returns>True when no rule disallows it.</returns>
    public bool IsAllowed(string productToken, string pathAndQuery)
    {
        List<Rule> rules = this.NamesAgent(productToken) ? this.RulesFor(productToken) : this.RulesFor(AnyAgent);

        Rule? best = null;
        foreach (Rule rule in rules.Where(r => Matches(r.Pattern, pathAndQuery)))
        {
            if (best is null || rule.Pattern.Length > best.Pattern.Length || (rule.Pattern.Length == best.Pattern.Length && rule.Allow))
            {
                best = rule;
            }
        }

        return best?.Allow ?? true;
    }

    /// <summary>The crawl delay of the groups that apply to a crawler with the product token: the first valid value of those groups.</summary>
    /// <param name="productToken">The product token, for example <c>LabRadio</c>.</param>
    /// <returns>The delay, or null when the chosen groups give none or only invalid values.</returns>
    public TimeSpan? CrawlDelay(string productToken)
    {
        string agent = this.NamesAgent(productToken) ? productToken : AnyAgent;
        return this._groups.Where(g => g.Agents.Contains(agent, StringComparer.OrdinalIgnoreCase)).Select(g => g.CrawlDelay).FirstOrDefault(d => d is not null);
    }

    /// <summary>Whether a group that applies to a crawler with the product token has a crawl delay that is not a non-negative number.</summary>
    /// <param name="productToken">The product token, for example <c>LabRadio</c>.</param>
    /// <returns>True when such a value was ignored.</returns>
    public bool HasInvalidCrawlDelay(string productToken)
    {
        string agent = this.NamesAgent(productToken) ? productToken : AnyAgent;
        return this._groups.Exists(g => g.HasInvalidCrawlDelay && g.Agents.Contains(agent, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The product token of a <c>user-agent</c> value: its leading letters, underscores and hyphens, or <c>*</c>.</summary>
    private static string ProductToken(string value)
    {
        int end = 0;
        while (end < value.Length && (char.IsAsciiLetter(value[end]) || value[end] is '_' or '-'))
        {
            end++;
        }

        return end == 0 && value.StartsWith(Wildcard) ? AnyAgent : value[..end];
    }

    /// <summary>Whether a pattern matches the path from its start: <c>*</c> matches any sequence, a final <c>$</c> anchors the end.</summary>
    private static bool Matches(string pattern, string path)
    {
        bool anchored = pattern[^1] == EndAnchor;
        string body = anchored ? pattern[..^1] : pattern;
        int p = 0;
        int s = 0;
        int star = -1;
        int resume = 0;
        while (true)
        {
            if (p == body.Length && (!anchored || s == path.Length))
            {
                return true;
            }

            if (p < body.Length && body[p] == Wildcard)
            {
                star = p++;
                resume = s;
            }
            else if (p < body.Length && s < path.Length && body[p] == path[s])
            {
                p++;
                s++;
            }
            else if (star >= 0 && resume < path.Length)
            {
                p = star + 1;
                s = ++resume;
            }
            else
            {
                return false;
            }
        }
    }

    private bool NamesAgent(string agent) => this._groups.Exists(g => g.Agents.Contains(agent, StringComparer.OrdinalIgnoreCase));

    private List<Rule> RulesFor(string agent) =>
        [.. this._groups.Where(g => g.Agents.Contains(agent, StringComparer.OrdinalIgnoreCase)).SelectMany(g => g.Rules)];

    private sealed record Group(List<string> Agents, List<Rule> Rules)
    {
        /// <summary>Gets or sets a value indicating whether an allow or disallow line followed the user-agent lines.</summary>
        public bool HasRuleLines { get; set; }

        /// <summary>Gets or sets the first valid crawl delay of the group, or null.</summary>
        public TimeSpan? CrawlDelay { get; set; }

        /// <summary>Gets or sets a value indicating whether a crawl delay of the group is not a non-negative number.</summary>
        public bool HasInvalidCrawlDelay { get; set; }
    }

    private sealed record Rule(bool Allow, string Pattern);
}
