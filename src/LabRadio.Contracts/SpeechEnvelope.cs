// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Contracts;

/// <summary>The request and reply envelope of the speech agent (JSON in one text part).</summary>
/// <param name="Op">The operation; <c>speak</c> in M0.</param>
/// <param name="Version">The envelope version; 1.</param>
/// <param name="IdempotencyKey">The call key (1-128 characters of <c>[A-Za-z0-9._:-]</c>); null in a reply to a request whose key was invalid.</param>
/// <param name="Payload">The request payload; request only.</param>
/// <param name="Result">The success result; reply only, exclusive with <paramref name="Error"/>.</param>
/// <param name="Error">The typed error; reply only, exclusive with <paramref name="Result"/>.</param>
public sealed record SpeechEnvelope(
    string Op,
    int Version,
    string? IdempotencyKey,
    SpeakPayload? Payload = null,
    SpeakResult? Result = null,
    SpeechError? Error = null)
{
    /// <summary>The only operation of M0.</summary>
    public const string SpeakOp = "speak";

    /// <summary>The name of the speech agent, as its agent card gives it.</summary>
    public const string AgentName = "labradio.speech";

    /// <summary>The route path of the speech agent.</summary>
    public const string AgentPath = "/speech";

    /// <summary>The path prefix of an audio download; the audio id follows it. The client uses it without the leading slash.</summary>
    public const string AudioRoutePrefix = "/audio/";

    /// <summary>The route of an audio download; <c>{id}</c> is the audio id.</summary>
    public const string AudioRoute = AudioRoutePrefix + "{id}";

    /// <summary>The A2A message metadata key of the operation.</summary>
    public const string OpMetadataKey = "op";

    /// <summary>The A2A message metadata key of the envelope version.</summary>
    public const string VersionMetadataKey = "version";

    /// <summary>The only envelope version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>Creates a <c>speak</c> request.</summary>
    /// <param name="idempotencyKey">The call key.</param>
    /// <param name="text">The text to read.</param>
    /// <returns>The request envelope.</returns>
    public static SpeechEnvelope Request(string idempotencyKey, string text) =>
        new(SpeakOp, CurrentVersion, idempotencyKey, Payload: new SpeakPayload(text));

    /// <summary>Creates a success reply; <paramref name="seconds"/> is rounded to three decimals and must stay above 0.</summary>
    /// <param name="idempotencyKey">The echoed call key.</param>
    /// <param name="id">The audio key: 64 lower-case hexadecimal characters.</param>
    /// <param name="seconds">The audio duration.</param>
    /// <returns>The reply envelope.</returns>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not 64 lower-case hexadecimal characters.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is not above 0 after rounding.</exception>
    public static SpeechEnvelope Success(string? idempotencyKey, string id, double seconds)
    {
        if (!SpeechEnvelopeCodec.IsValidId(id))
        {
            throw new ArgumentException("The id must be 64 lower-case hexadecimal characters.", nameof(id));
        }

        double rounded = Math.Round(seconds, 3, MidpointRounding.AwayFromZero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rounded, nameof(seconds));
        return new SpeechEnvelope(SpeakOp, CurrentVersion, idempotencyKey, Result: new SpeakResult(id, rounded));
    }

    /// <summary>Creates a typed error reply with the fixed message of the code.</summary>
    /// <param name="idempotencyKey">The echoed call key, or null when it was missing or invalid.</param>
    /// <param name="code">The error code.</param>
    /// <param name="detail">The field name, word or value that caused the error, if any.</param>
    /// <returns>The reply envelope.</returns>
    public static SpeechEnvelope Failure(string? idempotencyKey, SpeechErrorCode code, string? detail = null) =>
        new(SpeakOp, CurrentVersion, idempotencyKey, Error: new SpeechError(code, MessageFor(code), detail));

    private static string MessageFor(SpeechErrorCode code) => code switch
    {
        SpeechErrorCode.InvalidEnvelope => "The envelope is invalid.",
        SpeechErrorCode.UnsupportedOp => "The operation is not supported.",
        SpeechErrorCode.UnsupportedVersion => "The envelope version is not supported.",
        SpeechErrorCode.InvalidText => "The text is empty or too long.",
        SpeechErrorCode.NoPhonemes => "No phonemes for a word.",
        SpeechErrorCode.VerifyFailed => "The synthesised audio failed its check.",
        SpeechErrorCode.SynthesisFailed => "The engine returned no samples.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code.ToString()),
    };
}
