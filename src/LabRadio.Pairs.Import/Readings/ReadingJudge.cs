// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LabRadio.Shared.Storage;

namespace LabRadio.Pairs.Import.Readings;

/// <summary>
/// Asks a local model whether the readings of the analyser are right in their sentence. The model can only take a reading away. A
/// server that is not there is an <see cref="HttpRequestException"/> of both methods.
/// </summary>
internal sealed class ReadingJudge : IDisposable
{
    /// <summary>The reason of a word whose reading the model found wrong.</summary>
    public const string JudgedWrong = "judged_wrong";

    private const string PromptResource = "LabRadio.Pairs.Import.Readings.judge-prompt.txt";
    private const string ModelsPath = "v1/models";
    private const string ChatPath = "v1/chat/completions";
    private const int MaxRequests = 2;
    private const int MaxTokens = 700;

    /// <summary>The form of the answer. The order of its fields is the order in which the model writes them.</summary>
    private static readonly JsonElement s_answerFormat = JsonElement.Parse(
        """
        {"type":"json_schema","json_schema":{"name":"judge","strict":true,"schema":{
          "type":"object",
          "properties":{
            "words":{"type":"array","items":{
              "type":"object",
              "properties":{"word":{"type":"string"},"reading":{"type":"string"},"verdict":{"enum":["right","wrong","none"]},"expected":{"type":"string"}},
              "required":["word","reading","verdict","expected"]}},
            "sentence":{"enum":["right","wrong"]}},
          "required":["words","sentence"]}}}
        """);

    /// <summary>Keeps Japanese text as it is; the default would show the model an escape for each character.</summary>
    private static readonly JsonSerializerOptions s_messageText = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly HttpClient _http;
    private readonly string _model;
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _time;
    private readonly string _prompt;

    /// <summary>Initializes a new instance of the <see cref="ReadingJudge"/> class; it sends nothing.</summary>
    /// <param name="baseUrl">The base URL of the model server.</param>
    /// <param name="model">The name of the model that judges.</param>
    /// <param name="timeout">The limit of one request.</param>
    /// <param name="time">The clock of the limit.</param>
    public ReadingJudge(Uri baseUrl, string model, TimeSpan timeout, TimeProvider time)
    {
        // Neither a redirect nor a proxy of the environment may carry a sentence to another address than the configured one.
        this._http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
        {
            BaseAddress = baseUrl,
            Timeout = Timeout.InfiniteTimeSpan,
        };
        this._model = model;
        this._timeout = timeout;
        this._time = time;
        using StreamReader prompt = new(typeof(ReadingJudge).Assembly.GetManifestResourceStream(PromptResource)!);
        this._prompt = prompt.ReadToEnd();
    }

    /// <summary>The verdicts of the model.</summary>
    private enum Verdict
    {
        /// <summary>The reading is right in the sentence.</summary>
        Right,

        /// <summary>The reading is wrong in the sentence.</summary>
        Wrong,

        /// <summary>The word has no reading.</summary>
        None,
    }

    /// <summary>Gets the SHA-256 of the instruction that the model gets, 64 lower hex.</summary>
    public string PromptSha256 => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(this._prompt)));

    /// <summary>Whether a word is one that the model judges: it has a reading, and the analyser gave it.</summary>
    /// <param name="word">The word.</param>
    /// <returns>True for a word that the model judges.</returns>
    public static bool IsJudged(SentenceWord word) => word.Reading is not null && !word.FromTable;

    /// <summary>Asks the server once whether it has the configured model.</summary>
    /// <param name="cancellationToken">The token of the run.</param>
    /// <returns>False when the server answers and does not report the model.</returns>
    /// <exception cref="HttpRequestException">The server is not there, or gives no list of models in time.</exception>
    public async Task<bool> HasModelAsync(CancellationToken cancellationToken)
    {
        try
        {
            ModelList models = await this.SendAsync<ModelList>(HttpMethod.Get, ModelsPath, null, cancellationToken).ConfigureAwait(false);
            return models.Data.Any(m => m.Id == this._model);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is OperationCanceledException or JsonException)
        {
            throw new HttpRequestException("The model server gave no list of models.", ex);
        }
    }

    /// <summary>Judges the readings of one sentence. Without a word to judge it sends nothing; after an answer that is not valid it asks once more.</summary>
    /// <param name="sentence">The sentence.</param>
    /// <param name="words">The words of the sentence that have a kanji, in order.</param>
    /// <param name="cancellationToken">The token of the run.</param>
    /// <returns>The words, where one that the model rejects has lost its reading, or null when the sentence is not judged.</returns>
    /// <exception cref="HttpRequestException">The server refuses the connection.</exception>
    public async Task<IReadOnlyList<SentenceWord>?> JudgeAsync(string sentence, IReadOnlyList<SentenceWord> words, CancellationToken cancellationToken)
    {
        SentenceWord[] judged = [.. words.Where(IsJudged)];
        if (judged.Length == 0)
        {
            return words;
        }

        string body = this.RequestBody(sentence, words, judged);
        for (int request = 0; request < MaxRequests; request++)
        {
            try
            {
                ChatReply reply = await this.SendAsync<ChatReply>(HttpMethod.Post, ChatPath, body, cancellationToken).ConfigureAwait(false);
                if (reply.Choices.Count == 0)
                {
                    continue;
                }

                Answer answer = Read<Answer>(reply.Choices[0].Message.Content);
                if (answer.Words.Select(w => (w.Word, w.Reading)).SequenceEqual(judged.Select(w => (w.Text, w.Reading!))))
                {
                    SentenceWord[] rejected = [.. judged.Where((word, i) => Rejects(answer.Words[i], word))];
                    return [.. words.Select(w => rejected.Contains(w) ? w with { Reading = null, Reason = JudgedWrong } : w)];
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                && ex is HttpRequestException { HttpRequestError: not HttpRequestError.ConnectionError } or OperationCanceledException or JsonException)
            {
                // No valid answer: an error status, a broken connection, the limit or a text that does not parse.
            }
        }

        return null;
    }

    /// <inheritdoc/>
    public void Dispose() => this._http.Dispose();

    /// <summary>Whether a verdict takes the reading away: a word marked wrong for which the model names the given reading again contradicts itself, so it does not count.</summary>
    private static bool Rejects(JudgedWord verdict, SentenceWord word) =>
        verdict.Verdict == Verdict.Wrong && verdict.Expected.Length > 0 && ReadingAlignment.ToHiragana(verdict.Expected) != word.Reading;

    private static T Read<T>(string json)
        where T : class
    {
        T value = JsonSerializer.Deserialize<T>(json, StateJson.Options) ?? throw new JsonException("The answer is null.");
        StateJson.EnsureComplete(value);
        return value;
    }

    private static string Quote(string text) => JsonSerializer.Serialize(text, s_messageText);

    private string RequestBody(string sentence, IReadOnlyList<SentenceWord> words, SentenceWord[] judged)
    {
        StringBuilder marked = new(sentence);
        foreach (SentenceWord word in words.Reverse().Where(w => w.Reading is not null))
        {
            marked.Insert(word.Start + word.Text.Length, $"[{word.Reading}]");
        }

        // Written by hand for the spaces after ':' and ',': the model was measured with this text.
        string list = string.Join(", ", judged.Select(w => $$"""{"word": {{Quote(w.Text)}}, "reading": {{Quote(w.Reading!)}}}"""));
        string message = $$"""{"sentence": {{Quote(sentence)}}, "marked": {{Quote(marked.ToString())}}, "words": [{{list}}]}""";
        return JsonSerializer.Serialize(new
        {
            model = this._model,
            messages = new[] { new { role = "system", content = this._prompt }, new { role = "user", content = message } },
            temperature = 0,
            seed = 1,
            max_tokens = MaxTokens,
            chat_template_kwargs = new { enable_thinking = false },
            response_format = s_answerFormat,
        });
    }

    /// <summary>Sends one request within the limit and reads the body of a reply with status 200; any other status is an <see cref="HttpRequestException"/>.</summary>
    private async Task<T> SendAsync<T>(HttpMethod method, string path, string? body, CancellationToken cancellationToken)
        where T : class
    {
        using HttpRequestMessage request = new(method, new Uri(path, UriKind.Relative));
        request.Content = body is null ? null : new StringContent(body, Encoding.UTF8, MediaTypeNames.Application.Json);
        using CancellationTokenSource limit = new(this._timeout, this._time);
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        using HttpResponseMessage response = await this._http.SendAsync(request, bounded.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new HttpRequestException($"The model server answered with status {(int)response.StatusCode}.", null, response.StatusCode);
        }

        return Read<T>(Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(bounded.Token).ConfigureAwait(false)));
    }

    private sealed record ModelList(IReadOnlyList<ModelEntry> Data);

    private sealed record ModelEntry(string Id);

    private sealed record ChatReply(IReadOnlyList<ChatChoice> Choices);

    private sealed record ChatChoice(ChatMessage Message);

    private sealed record ChatMessage(string Content);

    private sealed record Answer(IReadOnlyList<JudgedWord> Words);

    private sealed record JudgedWord(string Word, string Reading, Verdict Verdict, string Expected);
}
