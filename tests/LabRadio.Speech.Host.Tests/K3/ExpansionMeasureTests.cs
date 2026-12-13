// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;
using System.Text.Json;
using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.K3;

/// <summary>The K3 expansion measure with the real front end (explicit; quickstart.md section 5).</summary>
public sealed class ExpansionMeasureTests
{
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };

    /// <summary>Phonemises each item and each expected form, and writes per-class counts and misread items to the state root.</summary>
    [Fact(Explicit = true)]
    public void Measure_ExpansionFixture_WritesReport()
    {
        // Arrange
        string? stateRoot = Environment.GetEnvironmentVariable("LabRadio__StateRoot");
        Assert.False(string.IsNullOrWhiteSpace(stateRoot), "LabRadio__StateRoot is not set; the report cannot be written.");

        PiperFrontEnd.Initialize(TestAssets.EspeakDataDir);
        ExpansionFixture fixture = ExpansionFixture.Load(ExpansionFixture.DefaultPath());

        // Act
        var classes = fixture.Classes.Select(c => new
        {
            c.Class,
            Results = c.Items.Select(i =>
            {
                ExpansionResult r = ExpansionComparison.Compare(
                    PiperFrontEnd.Phonemize(i.Sentence),
                    [.. i.Expected.Select(PiperFrontEnd.Phonemize)]);
                return new { i.Sentence, Result = r };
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
                ItemPhonemes = r.Result.ItemPhonemes,
                ClosestExpected = r.Result.Closest,
                r.Result.Distance,
            }).ToArray(),
        }).ToArray();

        StringBuilder md = new("# K3 expansion measure\n\nDistance: Levenshtein over phoneme codepoints; punctuation, stress and length marks removed.\n\n| Class | Expanded |\n|---|---|\n");
        foreach (var c in report)
        {
            md.Append($"| {c.Class} | {c.Expanded} of {c.Total} |\n");
        }

        foreach (var m in report.SelectMany(c => c.Misread.Select(x => (c.Class, x))))
        {
            md.Append($"\n## Misread ({m.Class}): {m.x.Sentence}\n\n- item: `{m.x.ItemPhonemes}`\n- closest expected: `{m.x.ClosestExpected}` (distance {m.x.Distance})\n");
        }

        string dir = Path.Combine(stateRoot!, "k3", "expansion");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(report, s_json));
        File.WriteAllText(Path.Combine(dir, "report.md"), md.ToString());

        // Assert
        Assert.True(File.Exists(Path.Combine(dir, "report.json")));
        Assert.True(File.Exists(Path.Combine(dir, "report.md")));
    }
}
