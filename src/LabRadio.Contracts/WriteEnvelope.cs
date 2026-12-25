// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>The request and reply envelope of the writer agent (JSON in one text part).</summary>
/// <param name="Op">The operation; <c>write</c>.</param>
/// <param name="Version">The envelope version; 1.</param>
/// <param name="IdempotencyKey">The call key (1-128 characters of <c>[A-Za-z0-9._:-]</c>); null in a reply to a request whose key was invalid.</param>
/// <param name="Payload">The request payload; request only.</param>
/// <param name="Result">The success result; reply only, exclusive with <paramref name="Error"/>.</param>
/// <param name="Error">The typed error; reply only, exclusive with <paramref name="Result"/>.</param>
public sealed record WriteEnvelope(
    string Op,
    int Version,
    string? IdempotencyKey,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WritePayload? Payload = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WriteResult? Result = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WriteError? Error = null)
{
    /// <summary>The only operation of the writer agent.</summary>
    public const string WriteOp = "write";

    /// <summary>The name of the writer agent, as its agent card gives it.</summary>
    public const string AgentName = "labradio.writer";

    /// <summary>The route path of the writer agent.</summary>
    public const string AgentPath = "/writer";

    /// <summary>The only envelope version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Creates a <c>write</c> request.</summary>
    /// <param name="idempotencyKey">The call key.</param>
    /// <param name="title">The title of the news item.</param>
    /// <param name="allowRecorded">Whether a recorded reply may answer in place of the model.</param>
    /// <returns>The request envelope.</returns>
    public static WriteEnvelope Request(string idempotencyKey, string title, bool allowRecorded) =>
        new(WriteOp, CurrentVersion, idempotencyKey, Payload: new WritePayload(title, allowRecorded));

    /// <summary>Creates a success reply.</summary>
    /// <param name="idempotencyKey">The echoed call key.</param>
    /// <param name="result">The result.</param>
    /// <returns>The reply envelope.</returns>
    public static WriteEnvelope Success(string? idempotencyKey, WriteResult result) =>
        new(WriteOp, CurrentVersion, idempotencyKey, Result: result);

    /// <summary>Creates a typed error reply with the fixed message of the code.</summary>
    /// <param name="idempotencyKey">The echoed call key, or null when it was missing or invalid.</param>
    /// <param name="code">The error code.</param>
    /// <param name="detail">The field name, or the operation or version that is not supported, if any.</param>
    /// <returns>The reply envelope.</returns>
    public static WriteEnvelope Failure(string? idempotencyKey, WriteErrorCode code, string? detail = null) =>
        new(WriteOp, CurrentVersion, idempotencyKey, Error: new WriteError(code, MessageFor(code), detail));

    private static string MessageFor(WriteErrorCode code) => code switch
    {
        WriteErrorCode.InvalidEnvelope => EnvelopeHeader.InvalidEnvelopeMessage,
        WriteErrorCode.UnsupportedOp => EnvelopeHeader.UnsupportedOpMessage,
        WriteErrorCode.UnsupportedVersion => EnvelopeHeader.UnsupportedVersionMessage,
        WriteErrorCode.InvalidTitle => "The title is empty or too long.",
        WriteErrorCode.ModelUnreachable => "The model server gave no answer.",
        WriteErrorCode.ModelTimeout => "The model server did not answer in time.",
        WriteErrorCode.ModelError => "The model server gave an error or an unreadable reply.",
        WriteErrorCode.Reasoning => "The reply held reasoning.",
        WriteErrorCode.ReplayMiss => "The corpus has no record for the request.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code.ToString()),
    };
}
