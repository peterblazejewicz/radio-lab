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
    /// <summary>The JSON name of the idempotency key, also the detail of an invalid key.</summary>
    public const string IdempotencyKeyField = EnvelopeHeader.IdempotencyKeyField;

    /// <summary>The JSON name of the operation, also the detail of an invalid operation.</summary>
    public const string OpField = EnvelopeHeader.OpField;

    /// <summary>The JSON name of the version, also the detail of an invalid version.</summary>
    public const string VersionField = EnvelopeHeader.VersionField;

    /// <summary>The JSON name of the payload, also the detail of an invalid payload.</summary>
    public const string PayloadField = EnvelopeHeader.PayloadField;

    /// <summary>The detail of an envelope that is not a JSON object.</summary>
    public const string EnvelopeField = EnvelopeHeader.EnvelopeField;

    // The JSON name of the speech text inside the payload; an invalid text is reported by its path from the envelope root.
    private const string TextField = "text";

    /// <summary>Writes the envelope as snake_case JSON; null result, error and payload are omitted, a null key is written.</summary>
    /// <param name="envelope">The envelope.</param>
    /// <returns>The JSON text.</returns>
    public static string Serialize(SpeechEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.Serialize(new Wire(envelope.Op, envelope.Version, envelope.IdempotencyKey, envelope.Payload, envelope.Result, envelope.Error), EnvelopeHeader.Options);
    }

    /// <summary>Checks an idempotency key: 1-128 characters of <c>[A-Za-z0-9._:-]</c>.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when the key is valid.</returns>
    public static bool IsValidIdempotencyKey([NotNullWhen(true)] string? key) => EnvelopeHeader.IsValidIdempotencyKey(key);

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
            if (!EnvelopeHeader.TryRead(doc.RootElement, [SpeechEnvelope.SpeakOp], SpeechEnvelope.CurrentVersion, out _, out string? key, out JsonElement payload, out EnvelopeFailure? failure))
            {
                SpeechErrorCode code = failure.Kind switch
                {
                    EnvelopeFailureKind.UnsupportedOp => SpeechErrorCode.UnsupportedOp,
                    EnvelopeFailureKind.UnsupportedVersion => SpeechErrorCode.UnsupportedVersion,
                    _ => SpeechErrorCode.InvalidEnvelope,
                };
                errorReply = SpeechEnvelope.Failure(failure.IdempotencyKey, code, failure.Detail);
                return false;
            }

            if (!EnvelopeHeader.TryString(payload, TextField, out string? text))
            {
                errorReply = SpeechEnvelope.Failure(key, SpeechErrorCode.InvalidEnvelope, PayloadField + "." + TextField);
                return false;
            }

            request = SpeechEnvelope.Request(key, text);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // A lone surrogate is no JsonException: one in the text itself gives an ArgumentException, an escaped one in a property
            // name gives an InvalidOperationException when a property is looked up.
            errorReply = SpeechEnvelope.Failure(null, SpeechErrorCode.InvalidEnvelope, EnvelopeField);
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
            Wire? wire = JsonSerializer.Deserialize<Wire>(json, EnvelopeHeader.Options);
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
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // A lone surrogate in the text itself gives an ArgumentException.
            return false;
        }
    }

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
