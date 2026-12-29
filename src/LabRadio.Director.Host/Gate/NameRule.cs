// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// The names rule of the restatement gate. A candidate is a capitalised output part that is not on
/// the stop list, sentence-initial parts included; it passes when its normal form is a source form, with alias expansion.
/// A part whose form is a word of the feed's source name or of its domain fails in any case, even when the source has it.
/// </summary>
internal sealed class NameRule
{
    private const char Dot = '.';
    private readonly GateData _data;
    private readonly HashSet<string> _sourceNameForms;

    /// <summary>Initializes a new instance of the <see cref="NameRule"/> class.</summary>
    /// <param name="data">The stop list and the alias table.</param>
    /// <param name="sourceName">The feed's source name.</param>
    /// <param name="feedHost">The feed host, from the feed URL.</param>
    public NameRule(GateData data, string sourceName, string feedHost)
    {
        this._data = data;
        string host = feedHost.ToLowerInvariant();
        string firstLabel = host.Split(Dot)[0];
        this._sourceNameForms = [.. TextNormaliser.Parts(sourceName).Select(p => p.Form)
            .Append(host.Replace(Dot.ToString(), string.Empty, StringComparison.Ordinal))
            .Append(firstLabel)
            .Where(f => f.Length > 0 && !data.StopWords.Contains(f))];
    }

    /// <summary>Whether a part is a name candidate: capitalised and not on the stop list.</summary>
    /// <param name="part">The part.</param>
    /// <returns>True for a candidate.</returns>
    public bool IsCandidate(WordPart part) => IsCandidate(this._data, part);

    /// <summary>Whether a part is a name candidate, for a check that has no source name: capitalised and not on the stop list.</summary>
    /// <param name="data">The stop list.</param>
    /// <param name="part">The part.</param>
    /// <returns>True for a candidate.</returns>
    public static bool IsCandidate(GateData data, WordPart part) => part.Capitalised && !data.StopWords.Contains(part.Form);

    /// <summary>Returns the first output part that fails, or null.</summary>
    /// <param name="output">The parts of the brief text.</param>
    /// <param name="sourceTexts">The source texts.</param>
    /// <returns>The first failing part, or null.</returns>
    public WordPart? FirstFailure(IReadOnlyList<WordPart> output, IReadOnlyList<string> sourceTexts)
    {
        HashSet<string> source = this.SourceForms(sourceTexts);
        return output.FirstOrDefault(p => this._sourceNameForms.Contains(p.Form) || (this.IsCandidate(p) && !source.Contains(p.Form)));
    }

    /// <summary>All normal forms of the source texts, plus every word of each alias row that a source text uses.</summary>
    private HashSet<string> SourceForms(IReadOnlyList<string> sourceTexts)
    {
        HashSet<string> forms = new(StringComparer.Ordinal);
        foreach (string text in sourceTexts)
        {
            IReadOnlyList<WordPart> parts = TextNormaliser.Parts(text);
            forms.UnionWith(parts.Select(p => p.Form));
            foreach (IReadOnlyList<IReadOnlyList<WordPart>> row in this._data.AliasRows)
            {
                if (row.Any(form => ContainsRun(parts, form)))
                {
                    forms.UnionWith(row.SelectMany(form => form).Select(p => p.Form));
                }
            }
        }

        return forms;
    }

    /// <summary>Whether the parts hold the form as a run whose first part is capitalised (so the pronoun "us" is not "US").</summary>
    /// <param name="parts">The parts of a text.</param>
    /// <param name="form">The parts of the form.</param>
    /// <returns>True when the form is there.</returns>
    internal static bool ContainsRun(IReadOnlyList<WordPart> parts, IReadOnlyList<WordPart> form)
    {
        for (int i = 0; i + form.Count <= parts.Count; i++)
        {
            if (!parts[i].Capitalised)
            {
                continue;
            }

            int k = 0;
            while (k < form.Count && parts[i + k].Form == form[k].Form)
            {
                k++;
            }

            if (k == form.Count)
            {
                return true;
            }
        }

        return false;
    }
}
