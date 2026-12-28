// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Director.Host.Gate;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Replay;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.Logging.Abstractions;

namespace LabRadio.Tests.Gate;

/// <summary>
/// The evaluation set of the translation gate: invented headlines with the recorded answers of two models. Each must get its expected
/// verdict from the gate of the product; no model runs.
/// </summary>
public sealed class HeadlineEvaluationTests : IDisposable
{
    private const string CheckName = "verdict";
    private const string PromptHash = "test-prompt";
    private const string ModelFile = "test-model.gguf";

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-headlines-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each headline gets its expected verdict: the first text, the second text, or a drop with its rule.</summary>
    [Fact]
    public async Task EvaluateAsync_RecordedAnswers_GivesTheExpectedVerdictsAsync()
    {
        // Arrange
        HeadlineCase[] cases = LoadCases();
        Dictionary<string, HeadlineCase> byHeadline = cases.ToDictionary(c => c.Headline);
        using ReplayChatClient client = new(await this.RecordFirstAnswersAsync(cases), PromptHash, ModelFile);
        ChatClientAgent agent = new(client);
        List<AgentResponse> responses = [];
        foreach (HeadlineCase item in cases)
        {
            responses.Add(await agent.RunAsync(item.Headline, cancellationToken: TestContext.Current.CancellationToken));
        }

        LocalEvaluator evaluator = new(FunctionEvaluator.Create(CheckName, item =>
        {
            string verdict = Verdict(item.Query, item.Response, byHeadline[item.Query].Second);
            return new EvalCheckResult(verdict == item.ExpectedOutput, verdict, CheckName);
        }));

        // Act
        AgentEvaluationResults results = await agent.EvaluateAsync(
            responses, cases.Select(c => c.Headline), evaluator, expectedOutput: cases.Select(c => c.Expected), cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            cases.Select(c => (c.Headline, c.Expected)),
            results.Items.Select((r, i) => (results.InputItems![i].Query, r.Get<BooleanMetric>(CheckName).Reason!)));
        Assert.Equal(39, results.Passed);
        Assert.Equal(39, results.Total);
    }

    /// <summary>The set has at least two headlines for each check and each number form, and one for each word that fails as a number although the headline has its meaning.</summary>
    [Fact]
    public void LoadCases_Headlines_CoverEachCheckAndNumberForm()
    {
        // Arrange
        Dictionary<string, int> expected = new()
        {
            ["empty"] = 2,
            ["japanese_text"] = 3,
            ["digits"] = 2,
            ["full_width_digits"] = 2,
            ["kanji_numerals"] = 2,
            ["man"] = 2,
            ["oku"] = 2,
            ["cho"] = 2,
            ["clock_time"] = 2,
            ["two_digit_year"] = 2,
            ["number"] = 4,
            ["half"] = 1,
            ["dozens"] = 1,
            ["noon"] = 1,
            ["first"] = 1,
            ["name"] = 5,
            ["longer_row"] = 3,
            ["institution"] = 2,
        };

        // Act
        Dictionary<string, int> covered = LoadCases().CountBy(c => c.Covers).ToDictionary();

        // Assert
        Assert.Equal(expected, covered);
    }

    private static HeadlineCase[] LoadCases() => JsonSerializer.Deserialize<HeadlineCase[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "headlines", "headlines.json")), RecordJson.Options)!;

    /// <summary>What the gate of the product does with the two texts, in the words of the set.</summary>
    private static string Verdict(string headline, string first, string second)
    {
        (string? text, GateCheck check) = new TranslationGate(TestGate.Data).Choose("item-1", headline, first, second);
        return text is null ? $"drop:{RecordJson.NameOf(check.Rule!.Value)}" : text == first ? "first" : "second";
    }

    private async Task<ReplayCorpus> RecordFirstAnswersAsync(IEnumerable<HeadlineCase> cases)
    {
        ReplayCorpus corpus = new(this._stateRoot, NullLogger<ReplayCorpus>.Instance);
        foreach (HeadlineCase item in cases)
        {
            string key = ReplayCorpus.Key(PromptHash, item.Headline, ModelFile);
            await corpus.AppendAsync(
                new ReplayRecord(key, PromptHash, item.Headline, item.First, null, "stop", ModelFile, DateTimeOffset.UnixEpoch), TestContext.Current.CancellationToken).ConfigureAwait(false);
        }

        return corpus;
    }

    /// <summary>One headline of the set.</summary>
    /// <param name="Covers">The check or the number form that it is for.</param>
    /// <param name="Headline">The Japanese headline, unique in the set.</param>
    /// <param name="First">The answer of the first model.</param>
    /// <param name="Second">The answer of the second model, never equal to the first.</param>
    /// <param name="Expected">The expected verdict: <c>first</c>, <c>second</c> or <c>drop:</c> with the rule.</param>
    private sealed record HeadlineCase(string Covers, string Headline, string First, string Second, string Expected);
}
