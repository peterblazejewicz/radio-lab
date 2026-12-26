// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;

namespace LabRadio.Tests.Contracts;

/// <summary>Tests for speech envelope codec.</summary>
public sealed class SpeechEnvelopeCodecTests
{
    private const string CallKey = "call-1";
    private const string Key = "k";
    private const string OtherKey = "k1";
    private const string KeyField = "idempotency_key";
    private const string PayloadField = "payload";
    private const string PayloadTextField = "payload.text";
    private const string EnvelopeField = "envelope";
    private const string OpField = "op";
    private const string VersionField = "version";
    private const string SpeakOp = "speak";
    private const string SingOp = "sing";
    private const string Id = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>Request round trips in snake case.</summary>
    [Fact]
    public void Request_RoundTrips_UsesSnakeCase()
    {
        // Arrange
        SpeechEnvelope request = SpeechEnvelope.Request(CallKey, "Hello there.");

        // Act
        string json = SpeechEnvelopeCodec.Serialize(request);

        // Assert
        Assert.Contains("\"idempotency_key\":\"call-1\"", json);
        Assert.Contains("\"payload\":{\"text\":\"Hello there.\"}", json);
        Assert.DoesNotContain("\"result\"", json);
        Assert.DoesNotContain("\"error\"", json);
        Assert.True(SpeechEnvelopeCodec.TryParseRequest(json, out SpeechEnvelope? parsed, out _));
        Assert.Equal(request, parsed);
    }

    /// <summary>Success round trips and rounds seconds to three decimals.</summary>
    [Fact]
    public void Success_RoundTrips_RoundsSecondsToThreeDecimals()
    {
        // Arrange
        SpeechEnvelope reply = SpeechEnvelope.Success(CallKey, Id, 3.4217);

        // Act
        string json = SpeechEnvelopeCodec.Serialize(reply);

        // Assert
        Assert.Contains("\"seconds\":3.422", json);
        Assert.DoesNotContain("\"error\"", json);
        Assert.DoesNotContain("\"payload\"", json);
        Assert.True(SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>Failure round trips with a snake case code.</summary>
    [Fact]
    public void Failure_RoundTrips_UsesSnakeCaseCode()
    {
        // Arrange
        SpeechEnvelope reply = SpeechEnvelope.Failure(CallKey, SpeechErrorCode.NoPhonemes, "word");

        // Act
        string json = SpeechEnvelopeCodec.Serialize(reply);

        // Assert
        Assert.Contains("\"code\":\"no_phonemes\"", json);
        Assert.DoesNotContain("\"result\"", json);
        Assert.True(SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>Failure without a valid key writes a null key.</summary>
    [Fact]
    public void Failure_WithoutValidKey_WritesNullKey()
    {
        // Arrange
        SpeechEnvelope failure = SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, KeyField);

        // Act
        string json = SpeechEnvelopeCodec.Serialize(failure);

        // Assert
        Assert.Contains("\"idempotency_key\":null", json);
    }

    /// <summary>Success refuses seconds that are not positive after rounding.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(0.0004)]
    public void Success_NonPositiveSecondsAfterRounding_Throws(double seconds)
    {
        // Arrange
        void Act() => SpeechEnvelope.Success(Key, Id, seconds);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(Act);
    }

    /// <summary>Success refuses an id that is not 64 lower case hex.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData("0123456789abcdef")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Success_IdNot64LowerCaseHex_Throws(string id)
    {
        // Arrange
        void Act() => SpeechEnvelope.Success(Key, id, 1.0);

        // Act & Assert
        Assert.Throws<ArgumentException>(Act);
    }

    /// <summary>Unknown fields are ignored.</summary>
    [Fact]
    public void TryParseRequest_UnknownFields_AreIgnored()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"extra\":[1],\"payload\":{\"text\":\"Hi.\",\"more\":true}}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out SpeechEnvelope? parsed, out _);

        // Assert
        Assert.True(accepted);
        Assert.Equal("Hi.", parsed!.Payload!.Text);
    }

    /// <summary>Malformed request gives invalid envelope naming the field.</summary>
    [Theory]
    [InlineData("not json", EnvelopeField)]
    [InlineData("[]", EnvelopeField)]
    [InlineData("{\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", OpField)]
    [InlineData("{\"op\":5,\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", OpField)]
    [InlineData("{\"op\":\"speak\",\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", VersionField)]
    [InlineData("{\"op\":\"speak\",\"version\":\"1\",\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", VersionField)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"payload\":{\"text\":\"a\"}}", KeyField)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\"}", PayloadField)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{}}", PayloadTextField)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":3}}", PayloadTextField)]
    public void TryParseRequest_MalformedRequest_ReturnsInvalidEnvelopeNamingField(string json, string field)
    {
        // Arrange & Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(field, error.Error.Detail);
        Assert.Equal(SpeakOp, error.Op);
        Assert.Equal(1, error.Version);
    }

    /// <summary>Unsupported op echoes the valid key and names the op.</summary>
    [Fact]
    public void TryParseRequest_UnsupportedOp_EchoesValidKeyAndNamesOp()
    {
        // Arrange
        const string Json = "{\"op\":\"sing\",\"version\":1,\"idempotency_key\":\"k1\",\"payload\":{\"text\":\"a\"}}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.UnsupportedOp, error!.Error!.Code);
        Assert.Equal(SingOp, error.Error.Detail);
        Assert.Equal(OtherKey, error.IdempotencyKey);
    }

    /// <summary>Unsupported version names the version.</summary>
    [Fact]
    public void TryParseRequest_UnsupportedVersion_NamesVersion()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"k1\",\"payload\":{\"text\":\"a\"}}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.UnsupportedVersion, error!.Error!.Code);
        Assert.Equal("2", error.Error.Detail);
    }

    /// <summary>Key with a bad pattern is refused and not echoed.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("bad/slash")]
    [InlineData("ключ")]
    public void TryParseRequest_KeyWithBadPattern_IsRefusedAndNotEchoed(string key)
    {
        // Arrange
        string json = JsonSerializer.Serialize(new { op = SpeakOp, version = 1, idempotency_key = key, payload = new { text = "a" } });

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(KeyField, error.Error.Detail);
        Assert.Null(error.IdempotencyKey);
        if (key.Length > 0)
        {
            Assert.DoesNotContain(key, SpeechEnvelopeCodec.Serialize(error), StringComparison.Ordinal);
        }
    }

    /// <summary>A trailing line feed makes a key or an id invalid (the pattern ends at the end of the text, not before a final line feed).</summary>
    [Fact]
    public void IsValid_TrailingLineFeed_MakesKeyOrIdInvalid()
    {
        // Arrange
        const string KeyWithLineFeed = "call-1\n";
        const string IdWithLineFeed = Id + "\n";

        // Act
        bool keyValid = SpeechEnvelopeCodec.IsValidIdempotencyKey(KeyWithLineFeed);
        bool idWithLineFeedValid = SpeechEnvelopeCodec.IsValidId(IdWithLineFeed);
        bool idValid = SpeechEnvelopeCodec.IsValidId(Id);

        // Assert
        Assert.False(keyValid);
        Assert.False(idWithLineFeedValid);
        Assert.True(idValid);
    }

    /// <summary>A request whose key ends in a line feed is refused and the key is not echoed.</summary>
    [Fact]
    public void TryParseRequest_KeyWithTrailingLineFeed_IsRefusedAndNotEchoed()
    {
        // Arrange
        string json = JsonSerializer.Serialize(new { op = SpeakOp, version = 1, idempotency_key = "call-1\n", payload = new { text = "a" } });

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(KeyField, error.Error.Detail);
        Assert.Null(error.IdempotencyKey);
    }

    /// <summary>A lone surrogate in a string field gives invalid envelope naming the field, not an exception.</summary>
    [Theory]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a \\ud800 b\"}}", PayloadTextField, Key)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\\udc00\",\"payload\":{\"text\":\"a\"}}", KeyField, null)]
    [InlineData("{\"op\":\"\\ud800\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", OpField, null)]
    public void TryParseRequest_LoneSurrogate_ReturnsInvalidEnvelopeNamingField(string json, string field, string? echoedKey)
    {
        // Arrange & Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(field, error.Error.Detail);
        Assert.Equal(echoedKey, error.IdempotencyKey);
    }

    /// <summary>An escaped lone surrogate in a property name gives invalid envelope, not an exception.</summary>
    [Fact]
    public void TryParseRequest_EscapedLoneSurrogateInName_ReturnsInvalidEnvelope()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"},\"\\ud800\":1}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, EnvelopeField), error);
    }

    /// <summary>An unescaped lone surrogate in the text of a request gives invalid envelope, not an exception.</summary>
    [Fact]
    public void TryParseRequest_UnescapedLoneSurrogate_ReturnsInvalidEnvelope()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"},\"x\":\"\ud800\"}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, EnvelopeField), error);
    }

    /// <summary>Another op without <c>payload.text</c> gives unsupported op: op and version are checked before the payload.</summary>
    [Theory]
    [InlineData("{\"op\":\"sing\",\"version\":1,\"idempotency_key\":\"k1\"}")]
    [InlineData("{\"op\":\"sing\",\"version\":1,\"idempotency_key\":\"k1\",\"payload\":{}}")]
    public void TryParseRequest_AnotherOpWithoutPayloadText_ReturnsUnsupportedOp(string json)
    {
        // Arrange & Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.UnsupportedOp, error!.Error!.Code);
        Assert.Equal(SingOp, error.Error.Detail);
        Assert.Equal(OtherKey, error.IdempotencyKey);
    }

    /// <summary>Another version without a payload gives unsupported version.</summary>
    [Fact]
    public void TryParseRequest_AnotherVersionWithoutPayload_ReturnsUnsupportedVersion()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"k1\"}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.UnsupportedVersion, error!.Error!.Code);
    }

    /// <summary>A missing payload with a valid key echoes the key: the key is validated before the payload.</summary>
    [Theory]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k1\"}", PayloadField)]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k1\",\"payload\":{}}", PayloadTextField)]
    public void TryParseRequest_MissingPayloadWithValidKey_EchoesKey(string json, string field)
    {
        // Arrange & Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(field, error.Error.Detail);
        Assert.Equal(OtherKey, error.IdempotencyKey);
    }

    /// <summary>A missing payload with an invalid key names the key, not the payload, and echoes nothing.</summary>
    [Fact]
    public void TryParseRequest_MissingPayloadWithInvalidKey_NamesKey()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"bad key\"}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error);

        // Assert
        Assert.False(accepted);
        Assert.Equal(KeyField, error!.Error!.Detail);
        Assert.Null(error.IdempotencyKey);
    }

    /// <summary>Key length limit is 128.</summary>
    [Fact]
    public void IsValidIdempotencyKey_LengthLimit_Is128()
    {
        // Arrange
        string atLimit = new('a', 128);
        string overLimit = new('a', 129);

        // Act
        bool atLimitValid = SpeechEnvelopeCodec.IsValidIdempotencyKey(atLimit);
        bool overLimitValid = SpeechEnvelopeCodec.IsValidIdempotencyKey(overLimit);
        bool allowedCharactersValid = SpeechEnvelopeCodec.IsValidIdempotencyKey("Az09._:-");
        bool nullValid = SpeechEnvelopeCodec.IsValidIdempotencyKey(null);

        // Assert
        Assert.True(atLimitValid);
        Assert.False(overLimitValid);
        Assert.True(allowedCharactersValid);
        Assert.False(nullValid);
    }

    /// <summary>Invalid reply is refused.</summary>
    [Theory]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\"}")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"result\":{\"id\":\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\",\"seconds\":1.5},\"error\":{\"code\":\"no_phonemes\",\"message\":\"m\"}}")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"result\":{\"id\":\"short\",\"seconds\":1.5}}")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"result\":{\"id\":\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\",\"seconds\":0}}")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"error\":{\"code\":\"bogus\",\"message\":\"m\"}}")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"error\":{\"code\":3,\"message\":\"m\"}}")]
    [InlineData("{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"k\",\"error\":{\"code\":\"no_phonemes\",\"message\":\"m\"}}")]
    [InlineData("not json")]
    public void TryParseReply_InvalidReply_IsRefused(string json)
    {
        // Arrange & Act
        bool accepted = SpeechEnvelopeCodec.TryParseReply(json, out _);

        // Assert
        Assert.False(accepted);
    }

    /// <summary>A reply whose error has no code is refused; the code has no default.</summary>
    [Fact]
    public void TryParseReply_ErrorWithoutCode_IsRefused()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"error\":{\"message\":\"m\"}}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseReply(Json, out _);

        // Assert
        Assert.False(accepted);
    }

    /// <summary>An unescaped lone surrogate in the text of a reply gives a refusal, not an exception.</summary>
    [Fact]
    public void TryParseReply_UnescapedLoneSurrogate_IsRefused()
    {
        // Arrange
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"error\":{\"code\":\"no_phonemes\",\"message\":\"\ud800\"}}";

        // Act
        bool accepted = SpeechEnvelopeCodec.TryParseReply(Json, out _);

        // Assert
        Assert.False(accepted);
    }

    /// <summary>Every error code has a snake case name and round trips.</summary>
    [Fact]
    public void Serialize_EveryErrorCode_HasSnakeCaseNameAndRoundTrips()
    {
        // Arrange
        SpeechErrorCode[] codes = Enum.GetValues<SpeechErrorCode>();

        // Act & Assert
        foreach (SpeechErrorCode code in codes)
        {
            string json = SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Failure(Key, code));

            Assert.True(SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? parsed));
            Assert.Equal(code, parsed!.Error!.Code);
            Assert.Matches("\"code\":\"[a-z]+(_[a-z]+)*\"", json);
        }

        Assert.Equal(7, codes.Length);
    }
}
