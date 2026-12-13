// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0
#:project ../src/LabRadio.Contracts
#:property PublishAot=false
#:package A2A
#:package Microsoft.Agents.AI
#:package Microsoft.Agents.AI.A2A
// Package versions come from Directory.Packages.props (central package management applies to file-based apps).

// Usage: dotnet run tools/k3-run.cs -- --speech <base-url> --input <dir> --fixtures <dir> --out <dir>
// The control token comes from the environment variable LabRadio__ControlToken (never an argument).
//
// K3 runner (spec SC-006): an A2A client of the speech agent, as any other client. It sends every input
// brief and every edge-case item through `speak`, and writes counts, typed errors, seconds and speaking
// rate to --out as report.json and report.md.
// Input: <input>/briefs.jsonl, one JSON object per line: {"id": "...", "text": "..."}.
// Fixtures: <fixtures>/edge-cases.json ({"items": [{"id", "kind", "text"}]}).
// A "two-sentence" item is one that splits into exactly two non-empty sentences at whitespace that follows
// '.', '!' or '?' (regex (?<=[.!?])\s+). The 20 longest by characters are taken from all inputs.

using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using A2A;
using LabRadio.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.A2A;
using Microsoft.Extensions.AI;

string? Arg(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

const string Usage = "usage: k3-run --speech <base-url> --input <dir> --fixtures <dir> --out <dir>  (token in env LabRadio__ControlToken)";
if (args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine(Usage);
    return 0;
}

string? speechArg = Arg("--speech");
string? inputArg = Arg("--input");
string? fixturesArg = Arg("--fixtures");
string? outArg = Arg("--out");
if (speechArg is null || inputArg is null || fixturesArg is null || outArg is null || !Uri.TryCreate(speechArg, UriKind.Absolute, out Uri? speechBase))
{
    Console.Error.WriteLine(Usage);
    return 2;
}

string? controlToken = Environment.GetEnvironmentVariable("LabRadio__ControlToken");
if (string.IsNullOrWhiteSpace(controlToken))
{
    Console.Error.WriteLine("LabRadio__ControlToken is missing: refusing to run.");
    return 2;
}

string briefsPath = Path.Combine(inputArg, "briefs.jsonl");
string edgePath = Path.Combine(fixturesArg, "edge-cases.json");
if (!File.Exists(briefsPath) || !File.Exists(edgePath))
{
    Console.Error.WriteLine("input file missing: briefs.jsonl in --input and edge-cases.json in --fixtures are required.");
    return 2;
}

var items = new List<Item>();
foreach (string line in File.ReadLines(briefsPath).Where(l => !string.IsNullOrWhiteSpace(l)))
{
    using JsonDocument doc = JsonDocument.Parse(line);
    items.Add(new Item(doc.RootElement.GetProperty("id").GetString()!, "brief", doc.RootElement.GetProperty("text").GetString()!));
}

using (JsonDocument edge = JsonDocument.Parse(File.ReadAllText(edgePath)))
{
    foreach (JsonElement e in edge.RootElement.GetProperty("items").EnumerateArray())
    {
        items.Add(new Item(e.GetProperty("id").GetString()!, e.GetProperty("kind").GetString()!, e.GetProperty("text").GetString()!));
    }
}

var expansionPatterns = new (string Class, Regex Pattern)[]
{
    ("month_day", new Regex(@"\b(Jan|Feb|Mar|Apr|Aug|Sept|Oct|Nov|Dec)\.\s+\d{1,2}\b", RegexOptions.None, TimeSpan.FromSeconds(1))),
    ("dollars", new Regex(@"[$€£]\s?\d", RegexOptions.None, TimeSpan.FromSeconds(1))),
    ("yen", new Regex(@"¥\s?\d|\b\d[\d,.]*\s+yen\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))),
    ("percent", new Regex(@"\d\s?%|\bpercent\b", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))),
    ("ordinal", new Regex(@"\b\d+(st|nd|rd|th)\b", RegexOptions.None, TimeSpan.FromSeconds(1))),
    ("clock_time", new Regex(@"\b\d{1,2}(:\d{2})?\s?(a\.m\.|p\.m\.)", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1))),
    ("decimal_year", new Regex(@"\b\d+\.\d+\b|\b(19|20)\d{2}\b", RegexOptions.None, TimeSpan.FromSeconds(1))),
};

Regex sentenceSplit = new(@"(?<=[.!?])\s+", RegexOptions.None, TimeSpan.FromSeconds(1));
int SentenceCount(string text) => sentenceSplit.Split(text.Trim()).Count(s => s.Length > 0);

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", controlToken);
AIAgent agent = new A2AAgent(new A2AHttpJsonClient(new Uri(speechBase, SpeechEnvelope.AgentPath), http));

var results = new List<Result>();
foreach (Item item in items)
{
    results.Add(await SpeakAsync(item).ConfigureAwait(false));
}

async Task<Result> SpeakAsync(Item item)
{
    int words = item.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    SpeechEnvelope request = SpeechEnvelope.Request("k3-" + item.Id, item.Text);
    var options = new AgentRunOptions
    {
        AdditionalProperties = new AdditionalPropertiesDictionary
        {
            [SpeechEnvelope.OpMetadataKey] = SpeechEnvelope.SpeakOp,
            [SpeechEnvelope.VersionMetadataKey] = SpeechEnvelope.CurrentVersion,
        },
    };

    try
    {
        ChatMessage message = new(ChatRole.User, [new TextContent(SpeechEnvelopeCodec.Serialize(request))]);
        AgentSession session = await agent.CreateSessionAsync().ConfigureAwait(false);
        AgentResponse response = await agent.RunAsync([message], session, options).ConfigureAwait(false);
        string replyText = string.Concat(response.Messages.SelectMany(m => m.Contents).OfType<TextContent>().Select(t => t.Text));
        if (!SpeechEnvelopeCodec.TryParseReply(replyText, out SpeechEnvelope? reply))
        {
            return new Result(item, words, null, null, "unparsable_reply", null);
        }

        if (reply.Result is { } ok)
        {
            return new Result(item, words, ok.Id, ok.Seconds, null, null);
        }

        return new Result(item, words, null, null, reply.Error is { } error ? JsonNamingPolicy.SnakeCaseLower.ConvertName(error.Code.ToString()) : null, reply.Error?.Detail);
    }
    catch (Exception ex) when (ex is A2AException or HttpRequestException or TaskCanceledException or InvalidOperationException)
    {
        return new Result(item, words, null, null, "call_failed", ex.GetType().Name);
    }
}

Result[] ok = results.Where(r => r.Id is not null).ToArray();
Result[] failed = results.Where(r => r.Id is null).ToArray();
double totalSeconds = ok.Sum(r => r.Seconds!.Value);
int totalWords = ok.Sum(r => r.Words);
double? wpm = totalSeconds > 0 ? totalWords / totalSeconds * 60 : null;

Result[] twoSentence = results.Where(r => SentenceCount(r.Item.Text) == 2).ToArray();
Result[] longestTwo = twoSentence.OrderByDescending(r => r.Item.Text.Length).Take(20).ToArray();
Result[] names = results.Where(r => r.Item.Kind == "name").ToArray();
Result[] briefs = results.Where(r => r.Item.Kind == "brief").ToArray();

var perClass = expansionPatterns.ToDictionary(p => p.Class, p => briefs.Count(r => p.Pattern.IsMatch(r.Item.Text)));
Result[] noPhonemes = failed.Where(r => r.Code == "no_phonemes").ToArray();

var report = new
{
    items_total = results.Count,
    briefs_total = briefs.Length,
    edge_items_total = results.Count - briefs.Length,
    items_ok = ok.Length,
    no_phonemes = new { count = noPhonemes.Length, items = noPhonemes.Select(r => new { r.Item.Id, word = r.Detail }) },
    other_errors = new { count = failed.Length - noPhonemes.Length, items = failed.Except(noPhonemes).Select(r => new { r.Item.Id, code = r.Code, detail = r.Detail }) },
    two_sentence_rule = "exactly two non-empty segments of Regex.Split(text.Trim(), @\"(?<=[.!?])\\s+\")",
    two_sentence_candidates = twoSentence.Length,
    longest_two_sentence = new
    {
        selected = longestTwo.Length,
        synthesised_whole = longestTwo.Count(r => r.Id is not null),
        items = longestTwo.Select(r => new { r.Item.Id, r.Item.Kind, chars = r.Item.Text.Length, ok = r.Id is not null, code = r.Code }),
    },
    names = names.Select(r => new { r.Item.Id, r.Item.Text, audio_id = r.Id, seconds = r.Seconds, code = r.Code }),
    speaking_rate = new { words = totalWords, seconds = totalSeconds, words_per_minute = wpm },
    briefs_per_expansion_class = perClass,
    items = results.Select(r => new { r.Item.Id, r.Item.Kind, words = r.Words, chars = r.Item.Text.Length, ok = r.Id is not null, audio_id = r.Id, seconds = r.Seconds, code = r.Code, detail = r.Detail }),
};

Directory.CreateDirectory(outArg);
File.WriteAllText(Path.Combine(outArg, "report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

var md = new StringBuilder();
CultureInfo inv = CultureInfo.InvariantCulture;
md.AppendLine("# K3 run");
md.AppendLine();
md.AppendLine($"- Items: {results.Count} ({briefs.Length} briefs, {results.Count - briefs.Length} edge cases); synthesised: {ok.Length}");
md.AppendLine($"- Items with no_phonemes: {noPhonemes.Length}" + (noPhonemes.Length > 0 ? " (words: " + string.Join(", ", noPhonemes.Select(r => $"{r.Item.Id}={r.Detail}")) + ")" : string.Empty));
md.AppendLine($"- Other errors: {failed.Length - noPhonemes.Length}" + string.Concat(failed.Except(noPhonemes).Select(r => $"; {r.Item.Id}: {r.Code} {r.Detail}")));
md.AppendLine($"- Longest two-sentence items synthesised whole: {longestTwo.Count(r => r.Id is not null)} of {longestTwo.Length} selected ({twoSentence.Length} two-sentence items exist; target 20)");
md.AppendLine($"- Speaking rate: {wpm?.ToString("F1", inv) ?? "n/a"} words per minute ({totalWords} words, {totalSeconds.ToString("F1", inv)} s)");
md.AppendLine("- Briefs per expansion class: " + string.Join(", ", perClass.Select(kv => $"{kv.Key} {kv.Value}")));
md.AppendLine();
md.AppendLine("## Name items (listening check)");
md.AppendLine();
md.AppendLine("| Item | Text | Audio id | Result |");
md.AppendLine("|---|---|---|---|");
foreach (Result r in names)
{
    md.AppendLine($"| {r.Item.Id} | {r.Item.Text} | {r.Id ?? "-"} | {(r.Id is not null ? r.Seconds!.Value.ToString("F2", inv) + " s" : r.Code + " " + r.Detail)} |");
}

File.WriteAllText(Path.Combine(outArg, "report.md"), md.ToString());
Console.WriteLine($"k3: {results.Count} items, {ok.Length} ok, {failed.Length} failed; report in {outArg}");
return 0;

internal sealed record Item(string Id, string Kind, string Text);

internal sealed record Result(Item Item, int Words, string? Id, double? Seconds, string? Code, string? Detail);
