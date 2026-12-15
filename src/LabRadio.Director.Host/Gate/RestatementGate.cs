// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Director.Host.Gate;

/// <summary>The gate's verdict on one brief, before the programme, the feed and the time are stamped.</summary>
/// <param name="ItemId">The item id of the brief.</param>
/// <param name="Verdict">Pass or drop.</param>
/// <param name="Rule">The first failing rule; null on a pass.</param>
/// <param name="Token">The failing span, name part or shared run; null on a pass.</param>
/// <param name="OverlapScore">The longest shared run in words; 0 when not computed (<c>empty</c>).</param>
internal sealed record GateCheck(string ItemId, GateVerdict Verdict, GateRule? Rule, string? Token, int OverlapScore)
{
    /// <summary>Makes the contract record of this check (data-model.md <c>GateResult</c>).</summary>
    /// <param name="programmeId">The programme id.</param>
    /// <param name="feedId">The feed id.</param>
    /// <param name="at">The time of the check.</param>
    /// <returns>The gate result.</returns>
    public GateResult ToResult(string programmeId, string feedId, DateTimeOffset at) =>
        new(this.ItemId, this.Verdict, this.Rule, this.Token, this.OverlapScore, programmeId, feedId, at);
}

/// <summary>
/// The restatement gate (FR-014 to FR-016, research.md R10): a code check on the writer's text against its source texts.
/// Rules run in the order empty, number, name, overlap; the first failure is the result. A failing brief is dropped, never rewritten.
/// </summary>
internal sealed class RestatementGate
{
    private readonly NameRule _names;
    private readonly OverlapRule _overlap;

    /// <summary>Initializes a new instance of the <see cref="RestatementGate"/> class.</summary>
    /// <param name="data">The stop list and the alias table.</param>
    /// <param name="sourceName">The feed's source name.</param>
    /// <param name="feedHost">The feed host, from <c>Feed:Url</c>.</param>
    public RestatementGate(GateData data, string sourceName, string feedHost)
    {
        ArgumentNullException.ThrowIfNull(data);
        this._names = new NameRule(data, sourceName, feedHost);
        this._overlap = new OverlapRule(this._names);
    }

    /// <summary>Checks one brief.</summary>
    /// <param name="brief">The brief, its item id stamped by the host.</param>
    /// <param name="sourceTexts">The source texts (the item title in M1).</param>
    /// <returns>The check.</returns>
    public GateCheck Check(Brief brief, IReadOnlyList<string> sourceTexts)
    {
        ArgumentNullException.ThrowIfNull(brief);
        ArgumentNullException.ThrowIfNull(sourceTexts);
        if (string.IsNullOrWhiteSpace(brief.Text))
        {
            return new GateCheck(brief.ItemId, GateVerdict.Drop, GateRule.Empty, string.Empty, 0);
        }

        IReadOnlyList<WordPart> parts = TextNormaliser.Parts(brief.Text);
        (int score, string run) = this._overlap.LongestRun(parts, sourceTexts);
        if (NumberRule.FirstFailure(brief.Text, sourceTexts) is { } number)
        {
            return new GateCheck(brief.ItemId, GateVerdict.Drop, GateRule.Number, number.Span, score);
        }

        if (this._names.FirstFailure(parts, sourceTexts) is { } name)
        {
            return new GateCheck(brief.ItemId, GateVerdict.Drop, GateRule.Name, name.Original, score);
        }

        return score >= OverlapRule.RunLimit
            ? new GateCheck(brief.ItemId, GateVerdict.Drop, GateRule.Overlap, run, score)
            : new GateCheck(brief.ItemId, GateVerdict.Pass, null, null, score);
    }
}
