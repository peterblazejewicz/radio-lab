// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace LabRadio.Contracts;

/// <summary>Reads, validates and writes the envelope of <c>write</c> and <c>translate</c>; used by both sides of the A2A hop.</summary>
public static class WriteEnvelopeCodec
{
    // The JSON names of the payload fields; an invalid one is reported by its path from the envelope root.
    private const string TitleField = "title";
    private const string AllowRecordedField = "allow_recorded";

    /// <summary>Writes the envelope as snake_case JSON; null result, error and payload are omitted, a null key is written.</summary>
    /// <param name="envelope">The envelope.</param>
    /// <returns>The JSON text.</returns>
    public static string Serialize(WriteEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.Serialize(envelope, EnvelopeHeader.Options);
    }

    /// <summary>Parses and validates a request, the title included. On failure, <paramref name="errorReply"/> is the typed error reply to send.</summary>
    /// <param name="json">The envelope JSON.</param>
    /// <param name="supportedOps">The operations of the agent.</param>
    /// <param name="request">The request when valid.</param>
    /// <param name="errorReply">The error reply when invalid; it echoes the key only when the key itself is valid, and an operation that the agent does not have becomes <c>write</c>.</param>
    /// <returns>True when the request is valid.</returns>
    public static bool TryParseRequest(
        string json,
        IReadOnlyCollection<string> supportedOps,
        [NotNullWhen(true)] out WriteEnvelope? request,
        [NotNullWhen(false)] out WriteEnvelope? errorReply)
    {
        request = null;
        errorReply = null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (!EnvelopeHeader.TryRead(doc.RootElement, supportedOps, WriteEnvelope.CurrentVersion, out string? op, out string? key, out JsonElement payload, out EnvelopeFailure? failure))
            {
                WriteErrorCode code = failure.Kind switch
                {
                    EnvelopeFailureKind.UnsupportedOp => WriteErrorCode.UnsupportedOp,
                    EnvelopeFailureKind.UnsupportedVersion => WriteErrorCode.UnsupportedVersion,
                    _ => WriteErrorCode.InvalidEnvelope,
                };
                errorReply = WriteEnvelope.Failure(op ?? WriteEnvelope.WriteOp, failure.IdempotencyKey, code, failure.Detail);
                return false;
            }

            if (!EnvelopeHeader.TryString(payload, TitleField, out string? title))
            {
                errorReply = WriteEnvelope.Failure(op, key, WriteErrorCode.InvalidEnvelope, EnvelopeHeader.PayloadField + "." + TitleField);
                return false;
            }

            if (!payload.TryGetProperty(AllowRecordedField, out JsonElement allowRecorded)
                || allowRecorded.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errorReply = WriteEnvelope.Failure(op, key, WriteErrorCode.InvalidEnvelope, EnvelopeHeader.PayloadField + "." + AllowRecordedField);
                return false;
            }

            if (string.IsNullOrWhiteSpace(title) || title.Length > WritePayload.MaxTitleLength)
            {
                errorReply = WriteEnvelope.Failure(op, key, WriteErrorCode.InvalidTitle);
                return false;
            }

            request = WriteEnvelope.Request(op, key, title, allowRecorded.GetBoolean());
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            // A lone surrogate is no JsonException: one in the text itself gives an ArgumentException, an escaped one in a property
            // name gives an InvalidOperationException when a property is looked up.
            errorReply = WriteEnvelope.Failure(WriteEnvelope.WriteOp, null, WriteErrorCode.InvalidEnvelope, EnvelopeHeader.EnvelopeField);
            return false;
        }
    }

    /// <summary>
    /// Parses and validates a reply: a known operation, exactly one of result and error, a valid or null key, a text, a valid prompt hash, a model
    /// file name without a path, a known source, a known error code.
    /// </summary>
    /// <param name="json">The envelope JSON.</param>
    /// <param name="reply">The reply when valid.</param>
    /// <returns>True when the reply is valid.</returns>
    public static bool TryParseReply(string json, [NotNullWhen(true)] out WriteEnvelope? reply)
    {
        reply = null;
        try
        {
            WriteEnvelope? envelope = JsonSerializer.Deserialize<WriteEnvelope>(json, EnvelopeHeader.Options);
            if (envelope is not { Op: WriteEnvelope.WriteOp or WriteEnvelope.TranslateOp, Version: WriteEnvelope.CurrentVersion }
                || (envelope.Result is null) == (envelope.Error is null)
                || (envelope.IdempotencyKey is not null && !EnvelopeHeader.IsValidIdempotencyKey(envelope.IdempotencyKey))
                || (envelope.Result is not null && !IsValidResult(envelope.Result))
                || (envelope.Error is not null && string.IsNullOrEmpty(envelope.Error.Message)))
            {
                return false;
            }

            reply = envelope;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // A lone surrogate in the text itself gives an ArgumentException.
            return false;
        }
    }

    private static bool IsValidResult(WriteResult result) =>
        result.Text is not null
        && SpeechEnvelopeCodec.IsValidId(result.PromptSha256)
        && WriteResult.IsModelFileName(result.ModelFile);
}
