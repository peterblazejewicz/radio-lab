// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Director.Host.Gate;

/// <summary>
/// The overlap rule of the restatement gate (FR-016, research.md R10): the longest run of normal forms that the output shares
/// with one source text. Name forms are removed from both sides, so they neither count nor break a run.
/// </summary>
/// <param name="names">The names rule, which decides the name forms.</param>
internal sealed class OverlapRule(NameRule names)
{
    /// <summary>The shortest shared run that fails (policy value).</summary>
    public const int RunLimit = 8;

    /// <summary>Returns the longest shared run and its words.</summary>
    /// <param name="output">The parts of the brief text.</param>
    /// <param name="sourceTexts">The source texts.</param>
    /// <returns>The run length in words and the run text.</returns>
    public (int Length, string Run) LongestRun(IReadOnlyList<WordPart> output, IReadOnlyList<string> sourceTexts)
    {
        List<IReadOnlyList<WordPart>> sources = [.. sourceTexts.Select(TextNormaliser.Parts)];
        HashSet<string> nameForms = [.. output.Concat(sources.SelectMany(s => s)).Where(names.IsCandidate).Select(p => p.Form)];
        string[] words = Filter(output, nameForms);
        int best = 0;
        string run = string.Empty;
        foreach (IReadOnlyList<WordPart> source in sources)
        {
            (int length, int end) = LongestCommonRun(words, Filter(source, nameForms));
            if (length > best)
            {
                best = length;
                run = string.Join(' ', words[(end - length)..end]);
            }
        }

        return (best, run);
    }

    private static string[] Filter(IReadOnlyList<WordPart> parts, HashSet<string> nameForms) =>
        [.. parts.Where(p => !nameForms.Contains(p.Form)).Select(p => p.Form)];

    /// <summary>The longest common contiguous run; returns its length and its end index in <paramref name="a"/>.</summary>
    private static (int Length, int EndInA) LongestCommonRun(string[] a, string[] b)
    {
        int best = 0;
        int end = 0;
        int[] previous = new int[b.Length + 1];
        int[] current = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            for (int j = 1; j <= b.Length; j++)
            {
                current[j] = string.Equals(a[i - 1], b[j - 1], StringComparison.Ordinal) ? previous[j - 1] + 1 : 0;
                if (current[j] > best)
                {
                    best = current[j];
                    end = i;
                }
            }

            (previous, current) = (current, previous);
            Array.Clear(current);
        }

        return (best, end);
    }
}
