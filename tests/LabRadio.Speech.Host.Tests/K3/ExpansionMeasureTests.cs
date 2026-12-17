// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.K3;

/// <summary>The expansion measure with the real front end (explicit).</summary>
public sealed class ExpansionMeasureTests
{
    private const string ReportJsonFile = "report.json";
    private const string ReportMarkdownFile = "report.md";
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    /// <summary>
    /// Expands and phonemises each item, phonemises each expected form as written, and writes per-class counts and
    /// misread items to <c>&lt;state root&gt;/k3/&lt;fixture name&gt;/</c>.
    /// </summary>
    /// <param name="fileName">The fixture file under <c>tests/fixtures/k3/</c>.</param>
    [Theory(Explicit = true)]
    [InlineData("expansion.json")]
    [InlineData("expansion-heldout.json")]
    public void Measure_ExpansionFixture_WritesReport(string fileName)
    {
        // Arrange
        string? stateRoot = Environment.GetEnvironmentVariable("LabRadio__StateRoot");
        Assert.False(string.IsNullOrWhiteSpace(stateRoot), "LabRadio__StateRoot is not set; the report cannot be written.");

        PiperFrontEnd.Initialize(TestAssets.EspeakDataDir);
        ExpansionFixture fixture = ExpansionFixture.Load(ExpansionFixture.DefaultPath(fileName));

        // Act
        var classes = fixture.Classes.Select(c => new
        {
            c.Class,
            Results = c.Items.Select(i =>
            {
                string spoken = SpokenForm.Expand(i.Sentence, out _);
                ExpansionResult r = ExpansionComparison.Compare(
                    PiperFrontEnd.Phonemize(spoken),
                    [.. i.Expected.Select(PiperFrontEnd.Phonemize)]);
                return new { i.Sentence, Spoken = spoken, Result = r };
            }).ToArray(),
        }).ToArray();

        var report = classes.Select(c => new
        {
            c.Class,
            Expanded = c.Results.Count(r => r.Result.Expanded),
            Total = c.Results.Length,
            Misread = c.Results.Where(r => !r.Result.Expanded).Select(r => new
            {
                r.Sentence,
                r.Spoken,
                ItemPhonemes = r.Result.ItemPhonemes,
                ClosestExpected = r.Result.Closest,
                r.Result.Distance,
            }).ToArray(),
        }).ToArray();

        StringBuilder md = new($"# K3 expansion measure: {fileName}\n\nEach item passes through the written-form expansion before G2P; expected forms are phonemised as written.\nDistance: Levenshtein over phoneme codepoints; punctuation, stress and length marks removed.\n\n| Class | Expanded |\n|---|---|\n");
        foreach (var c in report)
        {
            md.Append($"| {c.Class} | {c.Expanded} of {c.Total} |\n");
        }

        foreach (var m in report.SelectMany(c => c.Misread.Select(x => (c.Class, x))))
        {
            md.Append($"\n## Misread ({m.Class}): {m.x.Sentence}\n\n- spoken: {m.x.Spoken}\n- item: `{m.x.ItemPhonemes}`\n- closest expected: `{m.x.ClosestExpected}` (distance {m.x.Distance})\n");
        }

        string dir = Path.Combine(stateRoot!, "k3", Path.GetFileNameWithoutExtension(fileName));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ReportJsonFile), JsonSerializer.Serialize(report, s_json));
        File.WriteAllText(Path.Combine(dir, ReportMarkdownFile), md.ToString());

        // Assert
        Assert.True(File.Exists(Path.Combine(dir, ReportJsonFile)));
        Assert.True(File.Exists(Path.Combine(dir, ReportMarkdownFile)));
    }
}
