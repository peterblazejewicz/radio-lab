// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using LabRadio.Contracts;

namespace LabRadio.Tests.Contracts;

/// <summary>Tests for speech envelope codec.</summary>
public sealed class SpeechEnvelopeCodecTests
{
    private const string Id = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    /// <summary>Request round trips in snake case.</summary>
    [Fact]
    public void Request_round_trips_in_snake_case()
    {
        SpeechEnvelope request = SpeechEnvelope.Request("call-1", "Hello there.");

        string json = SpeechEnvelopeCodec.Serialize(request);

        Assert.Contains("\"idempotency_key\":\"call-1\"", json);
        Assert.Contains("\"payload\":{\"text\":\"Hello there.\"}", json);
        Assert.DoesNotContain("\"result\"", json);
        Assert.DoesNotContain("\"error\"", json);
        Assert.True(SpeechEnvelopeCodec.TryParseRequest(json, out SpeechEnvelope? parsed, out _));
        Assert.Equal(request, parsed);
    }

    /// <summary>Success round trips and rounds seconds to three decimals.</summary>
    [Fact]
    public void Success_round_trips_and_rounds_seconds_to_three_decimals()
    {
        SpeechEnvelope reply = SpeechEnvelope.Success("call-1", Id, 3.4217);

        string json = SpeechEnvelopeCodec.Serialize(reply);

        Assert.Contains("\"seconds\":3.422", json);
        Assert.DoesNotContain("\"error\"", json);
        Assert.DoesNotContain("\"payload\"", json);
        Assert.True(SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>Failure round trips with a snake case code.</summary>
    [Fact]
    public void Failure_round_trips_with_a_snake_case_code()
    {
        SpeechEnvelope reply = SpeechEnvelope.Failure("call-1", SpeechErrorCode.NoPhonemes, "word");

        string json = SpeechEnvelopeCodec.Serialize(reply);

        Assert.Contains("\"code\":\"no_phonemes\"", json);
        Assert.DoesNotContain("\"result\"", json);
        Assert.True(SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? parsed));
        Assert.Equal(reply, parsed);
    }

    /// <summary>Failure without a valid key writes a null key.</summary>
    [Fact]
    public void Failure_without_a_valid_key_writes_a_null_key()
    {
        string json = SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, "idempotency_key"));

        Assert.Contains("\"idempotency_key\":null", json);
    }

    /// <summary>Success refuses seconds that are not positive after rounding.</summary>
    [Theory]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(0.0004)]
    public void Success_refuses_seconds_that_are_not_positive_after_rounding(double seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SpeechEnvelope.Success("k", Id, seconds));

    /// <summary>Success refuses an id that is not 64 lower case hex.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData("0123456789abcdef")]
    [InlineData("g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void Success_refuses_an_id_that_is_not_64_lower_case_hex(string id) =>
        Assert.Throws<ArgumentException>(() => SpeechEnvelope.Success("k", id, 1.0));

    /// <summary>Unknown fields are ignored.</summary>
    [Fact]
    public void Unknown_fields_are_ignored()
    {
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"extra\":[1],\"payload\":{\"text\":\"Hi.\",\"more\":true}}";

        Assert.True(SpeechEnvelopeCodec.TryParseRequest(Json, out SpeechEnvelope? parsed, out _));
        Assert.Equal("Hi.", parsed!.Payload!.Text);
    }

    /// <summary>Malformed request gives invalid envelope naming the field.</summary>
    [Theory]
    [InlineData("not json", "envelope")]
    [InlineData("[]", "envelope")]
    [InlineData("{\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", "op")]
    [InlineData("{\"op\":5,\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", "op")]
    [InlineData("{\"op\":\"speak\",\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", "version")]
    [InlineData("{\"op\":\"speak\",\"version\":\"1\",\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", "version")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"payload\":{\"text\":\"a\"}}", "idempotency_key")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\"}", "payload")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{}}", "payload.text")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":3}}", "payload.text")]
    public void Malformed_request_gives_invalid_envelope_naming_the_field(string json, string field)
    {
        Assert.False(SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(field, error.Error.Detail);
        Assert.Equal("speak", error.Op);
        Assert.Equal(1, error.Version);
    }

    /// <summary>Unsupported op echoes the valid key and names the op.</summary>
    [Fact]
    public void Unsupported_op_echoes_the_valid_key_and_names_the_op()
    {
        const string Json = "{\"op\":\"sing\",\"version\":1,\"idempotency_key\":\"k1\",\"payload\":{\"text\":\"a\"}}";

        Assert.False(SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.UnsupportedOp, error!.Error!.Code);
        Assert.Equal("sing", error.Error.Detail);
        Assert.Equal("k1", error.IdempotencyKey);
    }

    /// <summary>Unsupported version names the version.</summary>
    [Fact]
    public void Unsupported_version_names_the_version()
    {
        const string Json = "{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"k1\",\"payload\":{\"text\":\"a\"}}";

        Assert.False(SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.UnsupportedVersion, error!.Error!.Code);
        Assert.Equal("2", error.Error.Detail);
    }

    /// <summary>Key with a bad pattern is refused and not echoed.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("bad/slash")]
    [InlineData("ключ")]
    public void Key_with_a_bad_pattern_is_refused_and_not_echoed(string key)
    {
        string json = JsonSerializer.Serialize(new { op = "speak", version = 1, idempotency_key = key, payload = new { text = "a" } });

        Assert.False(SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal("idempotency_key", error.Error.Detail);
        Assert.Null(error.IdempotencyKey);
        if (key.Length > 0)
        {
            Assert.DoesNotContain(key, SpeechEnvelopeCodec.Serialize(error), StringComparison.Ordinal);
        }
    }

    /// <summary>A trailing line feed makes a key or an id invalid (the pattern ends at the end of the text, not before a final line feed).</summary>
    [Fact]
    public void Trailing_line_feed_makes_a_key_or_an_id_invalid()
    {
        Assert.False(SpeechEnvelopeCodec.IsValidIdempotencyKey("call-1\n"));
        Assert.False(SpeechEnvelopeCodec.IsValidId(Id + "\n"));
        Assert.True(SpeechEnvelopeCodec.IsValidId(Id));
    }

    /// <summary>A request whose key ends in a line feed is refused and the key is not echoed.</summary>
    [Fact]
    public void Key_with_a_trailing_line_feed_is_refused_and_not_echoed()
    {
        string json = JsonSerializer.Serialize(new { op = "speak", version = 1, idempotency_key = "call-1\n", payload = new { text = "a" } });

        Assert.False(SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal("idempotency_key", error.Error.Detail);
        Assert.Null(error.IdempotencyKey);
    }

    /// <summary>A lone surrogate in a string field gives invalid envelope naming the field, not an exception.</summary>
    [Theory]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a \\ud800 b\"}}", "payload.text", "k")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\\udc00\",\"payload\":{\"text\":\"a\"}}", "idempotency_key", null)]
    [InlineData("{\"op\":\"\\ud800\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"a\"}}", "op", null)]
    public void Lone_surrogate_gives_invalid_envelope_naming_the_field(string json, string field, string? echoedKey)
    {
        Assert.False(SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(field, error.Error.Detail);
        Assert.Equal(echoedKey, error.IdempotencyKey);
    }

    /// <summary>Another op without <c>payload.text</c> gives unsupported op: op and version are checked before the payload.</summary>
    [Theory]
    [InlineData("{\"op\":\"sing\",\"version\":1,\"idempotency_key\":\"k1\"}")]
    [InlineData("{\"op\":\"sing\",\"version\":1,\"idempotency_key\":\"k1\",\"payload\":{}}")]
    public void Another_op_without_payload_text_gives_unsupported_op(string json)
    {
        Assert.False(SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.UnsupportedOp, error!.Error!.Code);
        Assert.Equal("sing", error.Error.Detail);
        Assert.Equal("k1", error.IdempotencyKey);
    }

    /// <summary>Another version without a payload gives unsupported version.</summary>
    [Fact]
    public void Another_version_without_a_payload_gives_unsupported_version()
    {
        const string Json = "{\"op\":\"speak\",\"version\":2,\"idempotency_key\":\"k1\"}";

        Assert.False(SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.UnsupportedVersion, error!.Error!.Code);
    }

    /// <summary>A missing payload with a valid key echoes the key: the key is validated before the payload.</summary>
    [Theory]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k1\"}", "payload")]
    [InlineData("{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k1\",\"payload\":{}}", "payload.text")]
    public void Missing_payload_with_a_valid_key_echoes_the_key(string json, string field)
    {
        Assert.False(SpeechEnvelopeCodec.TryParseRequest(json, out _, out SpeechEnvelope? error));

        Assert.Equal(SpeechErrorCode.InvalidEnvelope, error!.Error!.Code);
        Assert.Equal(field, error.Error.Detail);
        Assert.Equal("k1", error.IdempotencyKey);
    }

    /// <summary>A missing payload with an invalid key names the key, not the payload, and echoes nothing.</summary>
    [Fact]
    public void Missing_payload_with_an_invalid_key_names_the_key()
    {
        const string Json = "{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"bad key\"}";

        Assert.False(SpeechEnvelopeCodec.TryParseRequest(Json, out _, out SpeechEnvelope? error));

        Assert.Equal("idempotency_key", error!.Error!.Detail);
        Assert.Null(error.IdempotencyKey);
    }

    /// <summary>Key length limit is 128.</summary>
    [Fact]
    public void Key_length_limit_is_128()
    {
        Assert.True(SpeechEnvelopeCodec.IsValidIdempotencyKey(new string('a', 128)));
        Assert.False(SpeechEnvelopeCodec.IsValidIdempotencyKey(new string('a', 129)));
        Assert.True(SpeechEnvelopeCodec.IsValidIdempotencyKey("Az09._:-"));
        Assert.False(SpeechEnvelopeCodec.IsValidIdempotencyKey(null));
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
    public void Invalid_reply_is_refused(string json) =>
        Assert.False(SpeechEnvelopeCodec.TryParseReply(json, out _));

    /// <summary>Every error code has a snake case name and round trips.</summary>
    [Fact]
    public void Every_error_code_has_a_snake_case_name_and_round_trips()
    {
        foreach (SpeechErrorCode code in Enum.GetValues<SpeechErrorCode>())
        {
            string json = SpeechEnvelopeCodec.Serialize(SpeechEnvelope.Failure("k", code));

            Assert.True(SpeechEnvelopeCodec.TryParseReply(json, out SpeechEnvelope? parsed));
            Assert.Equal(code, parsed!.Error!.Code);
            Assert.Matches("\"code\":\"[a-z]+(_[a-z]+)*\"", json);
        }

        Assert.Equal(7, Enum.GetValues<SpeechErrorCode>().Length);
    }
}
