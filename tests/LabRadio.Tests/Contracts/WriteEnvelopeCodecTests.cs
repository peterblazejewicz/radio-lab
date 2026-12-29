// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;

namespace LabRadio.Tests.Contracts;

/// <summary>Tests for the write envelope codec and the health body of the writer host.</summary>
public sealed class WriteEnvelopeCodecTests
{
    private const string WriteOp = "write";
    private const string TranslateOp = "translate";
    private const string Key = "write:1";
    private const string KeyField = "idempotency_key";
    private const string EnvelopeField = "envelope";
    private const string OpField = "op";
    private const string VersionField = "version";
    private const string PayloadField = "payload";
    private const string TitleField = "payload.title";
    private const string AllowRecordedField = "payload.allow_recorded";
    private const string Title = "An invented title";
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string RequestJson = "{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"An invented title\",\"allow_recorded\":false}}";
    private const string ResultJson = "{\"text\":\"An invented text.\",\"prompt_sha256\":\"" + Hash + "\",\"model_file\":\"writer.gguf\",\"source\":\"model\",\"recorded\":true}";
    private const string ErrorJson = "{\"code\":\"model_timeout\",\"message\":\"The model server did not answer in time.\"}";

    private static readonly string[] s_bothOps = [WriteOp, TranslateOp];

    /// <summary>The agent name, the routes, the operations, the version and the title limit have their contract values.</summary>
    [Fact]
    public void Constants_Contract_HaveTheWireValues()
    {
        // Arrange & Act
        (string Name, string Path, string Health, string Write, string Translate, int Version, int Limit) actual =
            (WriteEnvelope.AgentName, WriteEnvelope.AgentPath, WriterHealthReply.Route, WriteEnvelope.WriteOp, WriteEnvelope.TranslateOp, WriteEnvelope.CurrentVersion, WritePayload.MaxTitleLength);

        // Assert
        Assert.Equal(("labradio.writer", "/writer", "/health", "write", "translate", 1, 1000), actual);
    }

    /// <summary>A request is written in the exact wire form and reads back equal.</summary>
    [Theory]
    [InlineData(WriteOp, false, RequestJson)]
    [InlineData(TranslateOp, false, "{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"An invented title\",\"allow_recorded\":false}}")]
    [InlineData(WriteOp, true, "{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"An invented title\",\"allow_recorded\":true}}")]
    public void Request_RoundTrips_HasTheWireForm(string op, bool allowRecorded, string expected)
    {
        // Arrange
        WriteEnvelope request = WriteEnvelope.Request(op, Key, Title, allowRecorded);

        // Act
        string json = WriteEnvelopeCodec.Serialize(request);

        // Assert
        Assert.Equal(expected, json);
        Assert.True(WriteEnvelopeCodec.TryParseRequest(json, s_bothOps, out WriteEnvelope? parsed, out WriteEnvelope? error));
        Assert.Equal(request, parsed);
        Assert.Null(error);
    }

    /// <summary>A success reply is written in the exact wire form and reads back equal; its text can be empty.</summary>
    [Theory]
    [InlineData(WriteOp, "An invented text.", WriteSource.Model, true, "\"source\":\"model\",\"recorded\":true")]
    [InlineData(WriteOp, "An invented text.", WriteSource.Model, false, "\"source\":\"model\",\"recorded\":false")]
    [InlineData(WriteOp, "", WriteSource.Corpus, true, "\"source\":\"corpus\",\"recorded\":true")]
    [InlineData(TranslateOp, "An invented text.", WriteSource.Model, true, "\"source\":\"model\",\"recorded\":true")]
    [InlineData(TranslateOp, "", WriteSource.Model, true, "\"source\":\"model\",\"recorded\":true")]
    public void Success_RoundTrips_HasTheWireForm(string op, string text, WriteSource source, bool recorded, string expectedEnd)
    {
        // Arrange
        WriteEnvelope reply = WriteEnvelope.Success(op, Key, new WriteResult(text, Hash, "writer.gguf", source, recorded));

        // Act
        string json = WriteEnvelopeCodec.Serialize(reply);

        // Assert
        Assert.Equal(
            "{\"op\":\"" + op + "\",\"version\":1,\"idempotency_key\":\"write:1\",\"result\":{\"text\":\"" + text + "\",\"prompt_sha256\":\"" + Hash + "\",\"model_file\":\"writer.gguf\"," + expectedEnd + "}}",
            json);
        Assert.True(WriteEnvelopeCodec.TryParseReply(json, out WriteEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>Each error code is written with its name and its fixed message, and reads back equal.</summary>
    [Theory]
    [InlineData(WriteErrorCode.InvalidEnvelope, "invalid_envelope", "The envelope is invalid.")]
    [InlineData(WriteErrorCode.UnsupportedOp, "unsupported_op", "The operation is not supported.")]
    [InlineData(WriteErrorCode.UnsupportedVersion, "unsupported_version", "The envelope version is not supported.")]
    [InlineData(WriteErrorCode.InvalidTitle, "invalid_title", "The title is empty or too long.")]
    [InlineData(WriteErrorCode.ModelUnreachable, "model_unreachable", "The model server gave no answer.")]
    [InlineData(WriteErrorCode.ModelTimeout, "model_timeout", "The model server did not answer in time.")]
    [InlineData(WriteErrorCode.ModelError, "model_error", "The model server gave an error or an unreadable reply.")]
    [InlineData(WriteErrorCode.Reasoning, "reasoning", "The reply held reasoning.")]
    [InlineData(WriteErrorCode.ReplayMiss, "replay_miss", "The corpus has no record for the request.")]
    public void Failure_EachCode_HasItsNameAndMessage(WriteErrorCode code, string name, string message)
    {
        // Arrange
        WriteEnvelope reply = WriteEnvelope.Failure(WriteOp, Key, code);

        // Act
        string json = WriteEnvelopeCodec.Serialize(reply);

        // Assert
        Assert.Equal("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"error\":{\"code\":\"" + name + "\",\"message\":\"" + message + "\"}}", json);
        Assert.True(WriteEnvelopeCodec.TryParseReply(json, out WriteEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>The list of error codes is closed: nine codes.</summary>
    [Fact]
    public void ErrorCodes_ClosedList_HasNineCodes()
    {
        // Arrange & Act
        WriteErrorCode[] codes = Enum.GetValues<WriteErrorCode>();

        // Assert
        Assert.Equal(9, codes.Length);
    }

    /// <summary>A failure without a valid key writes a null key, and its detail is written; the reply reads back equal.</summary>
    [Fact]
    public void Failure_NullKeyAndDetail_WritesBoth()
    {
        // Arrange
        WriteEnvelope reply = WriteEnvelope.Failure(WriteOp, null, WriteErrorCode.InvalidEnvelope, KeyField);

        // Act
        string json = WriteEnvelopeCodec.Serialize(reply);

        // Assert
        Assert.Equal("{\"op\":\"write\",\"version\":1,\"idempotency_key\":null,\"error\":{\"code\":\"invalid_envelope\",\"message\":\"The envelope is invalid.\",\"detail\":\"idempotency_key\"}}", json);
        Assert.True(WriteEnvelopeCodec.TryParseReply(json, out WriteEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>Unknown fields of a request are ignored.</summary>
    [Fact]
    public void TryParseRequest_UnknownFields_AreIgnored()
    {
        // Arrange
        const string Json = "{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"extra\":[1],\"payload\":{\"title\":\"An invented title\",\"allow_recorded\":true,\"more\":{}}}";

        // Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(Json, s_bothOps, out WriteEnvelope? parsed, out _);

        // Assert
        Assert.True(accepted);
        Assert.Equal(new WritePayload(Title, AllowRecorded: true), parsed!.Payload);
    }

    /// <summary>
    /// The checks run in a fixed order: the shape of operation, version and key, then the operation, the version, the key and the
    /// payload. Each request but the last breaks its own check and every later one that it can break.
    /// </summary>
    [Theory]
    [InlineData("not json", WriteErrorCode.InvalidEnvelope, EnvelopeField, null)]
    [InlineData("[]", WriteErrorCode.InvalidEnvelope, EnvelopeField, null)]
    [InlineData("{\"op\":5,\"version\":\"2\"}", WriteErrorCode.InvalidEnvelope, OpField, null)]
    [InlineData("{\"op\":\"speak\",\"version\":\"2\"}", WriteErrorCode.InvalidEnvelope, VersionField, null)]
    [InlineData("{\"op\":\"speak\",\"version\":1.5,\"idempotency_key\":\"write:1\"}", WriteErrorCode.InvalidEnvelope, VersionField, null)]
    [InlineData("{\"op\":\"speak\",\"version\":2}", WriteErrorCode.InvalidEnvelope, KeyField, null)]
    [InlineData("{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"bad key\"}", WriteErrorCode.UnsupportedOp, "speak", null)]
    [InlineData("{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"write:1\"}", WriteErrorCode.UnsupportedOp, "speak", Key)]
    [InlineData("{\"op\":\"write\",\"version\":2,\"idempotency_key\":\"bad key\"}", WriteErrorCode.UnsupportedVersion, "2", null)]
    [InlineData("{\"op\":\"write\",\"version\":2,\"idempotency_key\":\"write:1\"}", WriteErrorCode.UnsupportedVersion, "2", Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"bad key\"}", WriteErrorCode.InvalidEnvelope, KeyField, null)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\"}", WriteErrorCode.InvalidEnvelope, PayloadField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":[]}", WriteErrorCode.InvalidEnvelope, PayloadField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{}}", WriteErrorCode.InvalidEnvelope, TitleField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":3}}", WriteErrorCode.InvalidEnvelope, TitleField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"\"}}", WriteErrorCode.InvalidEnvelope, AllowRecordedField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"\",\"allow_recorded\":\"true\"}}", WriteErrorCode.InvalidEnvelope, AllowRecordedField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"\",\"allow_recorded\":null}}", WriteErrorCode.InvalidEnvelope, AllowRecordedField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"\",\"allow_recorded\":true}}", WriteErrorCode.InvalidTitle, null, Key)]
    public void TryParseRequest_InvalidRequest_ReportsTheFirstFailedCheck(string json, WriteErrorCode code, string? detail, string? echoedKey)
    {
        // Arrange & Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(json, s_bothOps, out WriteEnvelope? request, out WriteEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Null(request);
        Assert.Equal(WriteEnvelope.Failure(WriteOp, echoedKey, code, detail), error);
        Assert.Equal(("write", 1), (error!.Op, error.Version));
    }

    /// <summary>An operation that the agent does not have is refused under <c>write</c>, the operation that every version of the agent and its callers know.</summary>
    [Theory]
    [InlineData(WriteOp, TranslateOp)]
    [InlineData(TranslateOp, WriteOp)]
    public void TryParseRequest_OpOfAnotherAgent_IsRefusedUnderWrite(string supportedOp, string sentOp)
    {
        // Arrange
        string json = RequestJson.Replace("\"op\":\"write\"", "\"op\":\"" + sentOp + "\"", StringComparison.Ordinal);

        // Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(json, [supportedOp], out WriteEnvelope? request, out WriteEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Null(request);
        Assert.Equal(
            "{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"error\":{\"code\":\"unsupported_op\",\"message\":\"The operation is not supported.\",\"detail\":\"" + sentOp + "\"}}",
            WriteEnvelopeCodec.Serialize(error!));
    }

    /// <summary>Every other refusal of a <c>translate</c> request repeats its operation.</summary>
    [Theory]
    [InlineData("{\"op\":\"translate\"}", WriteErrorCode.InvalidEnvelope, VersionField, null)]
    [InlineData("{\"op\":\"translate\",\"version\":1}", WriteErrorCode.InvalidEnvelope, KeyField, null)]
    [InlineData("{\"op\":\"translate\",\"version\":2,\"idempotency_key\":\"write:1\"}", WriteErrorCode.UnsupportedVersion, "2", Key)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"bad key\"}", WriteErrorCode.InvalidEnvelope, KeyField, null)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\"}", WriteErrorCode.InvalidEnvelope, PayloadField, Key)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{}}", WriteErrorCode.InvalidEnvelope, TitleField, Key)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"a\"}}", WriteErrorCode.InvalidEnvelope, AllowRecordedField, Key)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"\",\"allow_recorded\":true}}", WriteErrorCode.InvalidTitle, null, Key)]
    public void TryParseRequest_InvalidTranslateRequest_RepeatsTheOperation(string json, WriteErrorCode code, string? detail, string? echoedKey)
    {
        // Arrange & Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(json, s_bothOps, out _, out WriteEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(WriteEnvelope.Failure(TranslateOp, echoedKey, code, detail), error);
        Assert.Equal("translate", error!.Op);
    }

    /// <summary>A key has 1 to 128 characters of the allowed set; another key is refused and not echoed.</summary>
    [Theory]
    [InlineData("Az09._:-", 1, true)]
    [InlineData("a", 128, true)]
    [InlineData("a", 129, false)]
    [InlineData("", 1, false)]
    [InlineData("bad/slash", 1, false)]
    [InlineData("write:1\n", 1, false)]
    public void TryParseRequest_KeyForm_AcceptsOnlyAValidKey(string part, int count, bool valid)
    {
        // Arrange
        string key = string.Concat(Enumerable.Repeat(part, count));
        string json = JsonSerializer.Serialize(new { op = "write", version = 1, idempotency_key = key, payload = new { title = Title, allow_recorded = false } });

        // Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(json, s_bothOps, out WriteEnvelope? request, out WriteEnvelope? error);

        // Assert
        Assert.Equal(valid, accepted);
        Assert.Equal(valid ? key : null, request?.IdempotencyKey);
        Assert.Equal(valid ? null : WriteEnvelope.Failure(WriteOp, null, WriteErrorCode.InvalidEnvelope, KeyField), error);
    }

    /// <summary>A title that is empty, only white space or longer than 1000 UTF-16 code units is refused; one of 1000 is accepted.</summary>
    [Theory]
    [InlineData("", 1, false)]
    [InlineData(" \t\n\u3000", 1, false)]
    [InlineData("a", 1000, true)]
    [InlineData("a", 1001, false)]
    [InlineData("\U0001F4FB", 500, true)]
    [InlineData("\U0001F4FB", 501, false)]
    public void TryParseRequest_TitleLength_IsCheckedInCodeUnits(string part, int count, bool valid)
    {
        // Arrange
        string title = string.Concat(Enumerable.Repeat(part, count));
        string json = WriteEnvelopeCodec.Serialize(WriteEnvelope.Request(WriteOp, Key, title, allowRecorded: false));

        // Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(json, s_bothOps, out WriteEnvelope? request, out WriteEnvelope? error);

        // Assert
        Assert.Equal(valid, accepted);
        Assert.Equal(valid ? title : null, request?.Payload?.Title);
        Assert.Equal(valid ? null : WriteEnvelope.Failure(WriteOp, Key, WriteErrorCode.InvalidTitle), error);
    }

    /// <summary>A lone surrogate, escaped or not, in a value or a name, gives a typed error and no exception.</summary>
    [Theory]
    [InlineData("{\"op\":\"\\ud800\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"a\",\"allow_recorded\":false}}", OpField, null)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"k\\udc00\",\"payload\":{\"title\":\"a\",\"allow_recorded\":false}}", KeyField, null)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"a \\ud800 b\",\"allow_recorded\":false}}", TitleField, Key)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"payload\":{\"title\":\"a\",\"allow_recorded\":false},\"\\ud800\":1}", EnvelopeField, null)]
    public void TryParseRequest_LoneSurrogate_ReturnsInvalidEnvelope(string json, string field, string? echoedKey)
    {
        // Arrange & Act
        bool accepted = WriteEnvelopeCodec.TryParseRequest(json, s_bothOps, out _, out WriteEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(WriteEnvelope.Failure(WriteOp, echoedKey, WriteErrorCode.InvalidEnvelope, field), error);
    }

    /// <summary>A lone surrogate in the JSON text itself, which no UTF-8 body can hold, gives a refusal and no exception.</summary>
    [Fact]
    public void TryParse_UnescapedLoneSurrogate_IsRefused()
    {
        // Arrange
        string request = RequestJson.Replace(Title, "a \ud800 b", StringComparison.Ordinal);
        string reply = Reply("\"result\":" + ResultJson.Replace("An invented text.", "a \ud800 b", StringComparison.Ordinal));

        // Act
        bool requestAccepted = WriteEnvelopeCodec.TryParseRequest(request, s_bothOps, out _, out WriteEnvelope? error);
        bool replyAccepted = WriteEnvelopeCodec.TryParseReply(reply, out _);

        // Assert
        Assert.False(requestAccepted);
        Assert.Equal(WriteEnvelope.Failure(WriteOp, null, WriteErrorCode.InvalidEnvelope, EnvelopeField), error);
        Assert.False(replyAccepted);
    }

    /// <summary>A reply needs one of the two operations, the version, a valid or null key and exactly one of result and error.</summary>
    [Theory]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"result\":" + ResultJson + "}", true)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"error\":" + ErrorJson + "}", true)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":null,\"error\":" + ErrorJson + "}", true)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"extra\":1,\"result\":" + ResultJson + "}", true)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\"}", false)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"result\":" + ResultJson + ",\"error\":" + ErrorJson + "}", false)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\",\"result\":" + ResultJson + "}", true)]
    [InlineData("{\"op\":\"translate\",\"version\":1,\"idempotency_key\":\"write:1\",\"error\":" + ErrorJson + "}", true)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"write:1\",\"result\":" + ResultJson + "}", false)]
    [InlineData("{\"op\":\"write\",\"version\":2,\"idempotency_key\":\"write:1\",\"result\":" + ResultJson + "}", false)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"bad key\",\"result\":" + ResultJson + "}", false)]
    [InlineData("{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\",\"\\ud800\":1,\"result\":" + ResultJson + "}", false)]
    [InlineData("null", false)]
    [InlineData("not json", false)]
    public void TryParseReply_EnvelopeParts_AcceptsOnlyAValidReply(string json, bool valid)
    {
        // Arrange & Act
        bool accepted = WriteEnvelopeCodec.TryParseReply(json, out WriteEnvelope? reply);

        // Assert
        Assert.Equal(valid, accepted);
        Assert.Equal(valid, reply is not null);
    }

    /// <summary>A result with a missing or wrong field is refused.</summary>
    [Theory]
    [InlineData("\"text\":\"An invented text.\",", "")]
    [InlineData("\"text\":\"An invented text.\"", "\"text\":null")]
    [InlineData("An invented text.", "a \\ud800 b")]
    [InlineData("\"prompt_sha256\":\"" + Hash + "\",", "")]
    [InlineData(Hash, "0123456789abcdef")]
    [InlineData(Hash, "0123456789ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("\"model_file\":\"writer.gguf\",", "")]
    [InlineData("writer.gguf", "")]
    [InlineData("writer.gguf", "models/writer.gguf")]
    [InlineData("writer.gguf", "models\\\\writer.gguf")]
    [InlineData("\"source\":\"model\",", "")]
    [InlineData("\"source\":\"model\"", "\"source\":\"cache\"")]
    [InlineData("\"source\":\"model\"", "\"source\":0")]
    [InlineData(",\"recorded\":true", "")]
    [InlineData("\"recorded\":true", "\"recorded\":\"true\"")]
    public void TryParseReply_InvalidResult_IsRefused(string part, string replacement)
    {
        // Arrange
        string result = ResultJson.Replace(part, replacement, StringComparison.Ordinal);

        // Act
        bool accepted = WriteEnvelopeCodec.TryParseReply(Reply("\"result\":" + result), out _);

        // Assert
        Assert.NotEqual(ResultJson, result);
        Assert.False(accepted);
    }

    /// <summary>An error with a missing or unknown code, or without a message, is refused.</summary>
    [Theory]
    [InlineData("{\"message\":\"m\"}")]
    [InlineData("{\"code\":\"no_phonemes\",\"message\":\"m\"}")]
    [InlineData("{\"code\":3,\"message\":\"m\"}")]
    [InlineData("{\"code\":\"model_error\"}")]
    [InlineData("{\"code\":\"model_error\",\"message\":\"\"}")]
    public void TryParseReply_InvalidError_IsRefused(string error)
    {
        // Arrange & Act
        bool accepted = WriteEnvelopeCodec.TryParseReply(Reply("\"error\":" + error), out _);

        // Assert
        Assert.False(accepted);
    }

    /// <summary>Each state of the health body has its wire value and reads back equal.</summary>
    [Theory]
    [InlineData(WriterModelState.Ready, "{\"model_server\":\"ready\"}")]
    [InlineData(WriterModelState.Unreachable, "{\"model_server\":\"unreachable\"}")]
    [InlineData(WriterModelState.NotUsed, "{\"model_server\":\"not_used\"}")]
    public void WriterHealthReply_EachState_HasItsWireValue(WriterModelState state, string expected)
    {
        // Arrange
        WriterHealthReply reply = new(state);

        // Act
        string json = JsonSerializer.Serialize(reply, RecordJson.Options);

        // Assert
        Assert.Equal(expected, json);
        Assert.Equal(reply, JsonSerializer.Deserialize<WriterHealthReply>(json, RecordJson.Options));
    }

    /// <summary>A health body without the state, or with another value, does not read; it never counts as ready.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"model_server\":\"unknown\"}")]
    [InlineData("{\"model_server\":0}")]
    public void WriterHealthReply_NoKnownState_DoesNotRead(string json)
    {
        // Arrange
        void Act() => JsonSerializer.Deserialize<WriterHealthReply>(json, RecordJson.Options);

        // Act & Assert
        Assert.Throws<JsonException>(Act);
    }

    private static string Reply(string part) => "{\"op\":\"write\",\"version\":1,\"idempotency_key\":\"write:1\"," + part + "}";
}
