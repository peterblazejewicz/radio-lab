// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LabRadio.Contracts;

/// <summary>Reads, validates and writes the speech envelope; used by both sides of the A2A hop.</summary>
public static partial class SpeechEnvelopeCodec
{
    /// <summary>The JSON name of the idempotency key, also the detail of an invalid key. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string IdempotencyKeyField = "idempotency_key";

    /// <summary>The JSON name of the operation, also the detail of an invalid operation. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string OpField = "op";

    /// <summary>The JSON name of the version, also the detail of an invalid version. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string VersionField = "version";

    /// <summary>The JSON name of the payload, also the detail of an invalid payload. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string PayloadField = "payload";

    /// <summary>The detail of an envelope that is not a JSON object.</summary>
    public const string EnvelopeField = "envelope";

    // The JSON name of the speech text inside the payload; an invalid text is reported by its path from the envelope root.
    private const string TextField = "text";

    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    /// <summary>Writes the envelope as snake_case JSON; null result, error and payload are omitted, a null key is written.</summary>
    /// <param name="envelope">The envelope.</param>
    /// <returns>The JSON text.</returns>
    public static string Serialize(SpeechEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.Serialize(new Wire(envelope.Op, envelope.Version, envelope.IdempotencyKey, envelope.Payload, envelope.Result, envelope.Error), s_options);
    }

    /// <summary>Checks an idempotency key: 1-128 characters of <c>[A-Za-z0-9._:-]</c>.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when the key is valid.</returns>
    public static bool IsValidIdempotencyKey([NotNullWhen(true)] string? key) => key is not null && KeyPattern().IsMatch(key);

    /// <summary>Checks an audio id: 64 lower-case hexadecimal characters.</summary>
    /// <param name="id">The id.</param>
    /// <returns>True when the id is valid.</returns>
    public static bool IsValidId([NotNullWhen(true)] string? id) => id is not null && IdPattern().IsMatch(id);

    /// <summary>Parses and validates a request. On failure, <paramref name="errorReply"/> is the typed error reply to send.</summary>
    /// <param name="json">The envelope JSON.</param>
    /// <param name="request">The request when valid.</param>
    /// <param name="errorReply">The error reply when invalid; it echoes the key only when the key itself is valid.</param>
    /// <returns>True when the request is valid.</returns>
    public static bool TryParseRequest(
        string json,
        [NotNullWhen(true)] out SpeechEnvelope? request,
        [NotNullWhen(false)] out SpeechEnvelope? errorReply)
    {
        request = null;
        errorReply = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errorReply = Invalid(EnvelopeField);
                return false;
            }

            if (!TryString(root, OpField, out string? op))
            {
                errorReply = Invalid(OpField);
                return false;
            }

            if (!root.TryGetProperty(VersionField, out JsonElement versionElement)
                || versionElement.ValueKind != JsonValueKind.Number
                || !versionElement.TryGetInt32(out int version))
            {
                errorReply = Invalid(VersionField);
                return false;
            }

            if (!TryString(root, IdempotencyKeyField, out string? key))
            {
                errorReply = Invalid(IdempotencyKeyField);
                return false;
            }

            // Order: op and version before the payload; the key before the payload, so that a
            // payload error echoes a valid key.
            string? echoKey = IsValidIdempotencyKey(key) ? key : null;
            if (op != SpeechEnvelope.SpeakOp)
            {
                errorReply = SpeechEnvelope.Failure(echoKey, SpeechErrorCode.UnsupportedOp, op);
                return false;
            }

            if (version != SpeechEnvelope.CurrentVersion)
            {
                errorReply = SpeechEnvelope.Failure(echoKey, SpeechErrorCode.UnsupportedVersion, version.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return false;
            }

            if (echoKey is null)
            {
                errorReply = Invalid(IdempotencyKeyField);
                return false;
            }

            if (!root.TryGetProperty(PayloadField, out JsonElement payload) || payload.ValueKind != JsonValueKind.Object)
            {
                errorReply = SpeechEnvelope.Failure(echoKey, SpeechErrorCode.InvalidEnvelope, PayloadField);
                return false;
            }

            if (!TryString(payload, TextField, out string? text))
            {
                errorReply = SpeechEnvelope.Failure(echoKey, SpeechErrorCode.InvalidEnvelope, PayloadField + "." + TextField);
                return false;
            }

            request = SpeechEnvelope.Request(echoKey, text);
            return true;
        }
        catch (JsonException)
        {
            errorReply = Invalid(EnvelopeField);
            return false;
        }
    }

    /// <summary>Parses and validates a reply: exactly one of result and error, a valid id, seconds above 0, a known error code.</summary>
    /// <param name="json">The envelope JSON.</param>
    /// <param name="reply">The reply when valid.</param>
    /// <returns>True when the reply is valid.</returns>
    public static bool TryParseReply(string json, [NotNullWhen(true)] out SpeechEnvelope? reply)
    {
        reply = null;
        try
        {
            Wire? wire = JsonSerializer.Deserialize<Wire>(json, s_options);
            if (wire is not { Op: SpeechEnvelope.SpeakOp, Version: SpeechEnvelope.CurrentVersion }
                || (wire.Result is null) == (wire.Error is null)
                || (wire.IdempotencyKey is not null && !IsValidIdempotencyKey(wire.IdempotencyKey))
                || (wire.Result is not null && (!IsValidId(wire.Result.Id) || !(wire.Result.Seconds > 0)))
                || (wire.Error is not null && string.IsNullOrEmpty(wire.Error.Message)))
            {
                return false;
            }

            reply = new SpeechEnvelope(wire.Op, wire.Version, wire.IdempotencyKey, Result: wire.Result, Error: wire.Error);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static SpeechEnvelope Invalid(string detail) => SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, detail);

    /// <summary>Reads a string property; a missing property, another type or invalid UTF-16 (a lone surrogate) gives false.</summary>
    private static bool TryString(JsonElement element, string name, [NotNullWhen(true)] out string? value)
    {
        value = null;
        if (element.TryGetProperty(name, out JsonElement property) && property.ValueKind == JsonValueKind.String)
        {
            try
            {
                value = property.GetString();
            }
            catch (InvalidOperationException)
            {
                // GetString throws on an escaped lone surrogate; the field is invalid, not the server.
            }
        }

        return value is not null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:-]{1,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"^[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    /// <summary>The wire shape: the envelope with null parts omitted, except the key.</summary>
    private sealed record Wire(
        string Op,
        int Version,
        string? IdempotencyKey,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpeakPayload? Payload,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpeakResult? Result,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SpeechError? Error);
}
