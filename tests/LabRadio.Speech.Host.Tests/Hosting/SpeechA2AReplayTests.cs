// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using LabRadio.Contracts;
using LabRadio.Speech.Host.Tests.Support;
using Microsoft.Extensions.AI;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>
/// Replays recorded <c>speak</c> calls through A2A HTTP+JSON (FR-026): one success and one case per error code,
/// metadata that disagrees with the envelope, and the key-echo rule.
/// </summary>
public sealed class SpeechA2AReplayTests : IDisposable
{
    private const string MetadataField = "metadata";

    private readonly SpeechHostFactory _factory = new();

    /// <summary>Gets the names of the recorded calls.</summary>
    public static TheoryData<string> Recordings { get; } =
        [.. Directory.EnumerateFiles(TestAssets.ReplayDir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).Order(StringComparer.Ordinal)];

    /// <inheritdoc/>
    public void Dispose() => this._factory.Dispose();

    /// <summary>Every error code of contracts/a2a-speak.md has a recording, and there is a success.</summary>
    [Fact]
    public void Recordings_AllRecorded_CoverEveryErrorCodeAndSuccess()
    {
        // Arrange & Act
        List<SpeechEnvelope> replies = [.. Recordings.Select(r => ReadReply(Load(r.Data)))];

        // Assert
        Assert.Contains(replies, r => r.Result is not null);
        Assert.Equal(Enum.GetValues<SpeechErrorCode>(), replies.Where(r => r.Error is not null).Select(r => r.Error!.Code).Distinct().Order());
    }

    /// <summary>The reply to a recorded request equals the recorded reply.</summary>
    [Theory]
    [MemberData(nameof(Recordings))]
    public async Task Speak_RecordedRequest_GivesRecordedReplyAsync(string recording)
    {
        // Arrange
        using JsonDocument doc = Load(recording);
        JsonElement root = doc.RootElement;
        this._factory.Synthesiser.Output = Enum.Parse<FakeOutput>(root.GetProperty("synthesiser").GetString()!, ignoreCase: true);
        JsonElement request = root.GetProperty("request");
        string textPart = request.ValueKind == JsonValueKind.String ? request.GetString()! : request.GetRawText();
        AdditionalPropertiesDictionary? metadata = root.GetProperty(MetadataField).ValueKind == JsonValueKind.Object
            ? new(root.GetProperty(MetadataField).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone()))
            : null;

        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            // Act
            string reply = await SpeechCalls.SendAsync(SpeechCalls.CreateAgent(client), textPart, metadata).ConfigureAwait(true);

            // Assert
            Assert.True(SpeechEnvelopeCodec.TryParseReply(reply, out SpeechEnvelope? actual), reply);
            Assert.Equal(ReadReply(doc), actual);
        }
    }

    private static JsonDocument Load(string recording) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(TestAssets.ReplayDir, recording + ".json")));

    private static SpeechEnvelope ReadReply(JsonDocument doc)
    {
        using (doc)
        {
            Assert.True(SpeechEnvelopeCodec.TryParseReply(doc.RootElement.GetProperty("reply").GetRawText(), out SpeechEnvelope? reply));
            return reply;
        }
    }
}
