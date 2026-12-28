// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LabRadio.Contracts;

/// <summary>What the envelopes of all operations share: the field names, the JSON options, the key pattern and the checks before the payload.</summary>
internal static partial class EnvelopeHeader
{
    /// <summary>The JSON name of the idempotency key. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string IdempotencyKeyField = "idempotency_key";

    /// <summary>The JSON name of the operation. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string OpField = "op";

    /// <summary>The JSON name of the version. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string VersionField = "version";

    /// <summary>The JSON name of the payload. It must match the name the snake-case naming policy derives from the property.</summary>
    public const string PayloadField = "payload";

    /// <summary>The detail of an envelope that is not a JSON object.</summary>
    public const string EnvelopeField = "envelope";

    /// <summary>The message of an invalid envelope.</summary>
    public const string InvalidEnvelopeMessage = "The envelope is invalid.";

    /// <summary>The message of another operation.</summary>
    public const string UnsupportedOpMessage = "The operation is not supported.";

    /// <summary>The message of another envelope version.</summary>
    public const string UnsupportedVersionMessage = "The envelope version is not supported.";

    /// <summary>The JSON options of every envelope: snake_case names and snake_case string enums.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    /// <summary>Checks an idempotency key: 1-128 characters of <c>[A-Za-z0-9._:-]</c>.</summary>
    /// <param name="key">The key.</param>
    /// <returns>True when the key is valid.</returns>
    public static bool IsValidIdempotencyKey([NotNullWhen(true)] string? key) => key is not null && KeyPattern().IsMatch(key);

    /// <summary>
    /// Checks a request up to its payload, in this order: the shape of operation, version and key; the operation; the version; the
    /// key; the payload is an object. The key is checked before the payload, so that a payload error echoes a valid key.
    /// </summary>
    /// <param name="root">The root of the envelope JSON.</param>
    /// <param name="supportedOps">The operations of the agent.</param>
    /// <param name="supportedVersion">The envelope version of the agent.</param>
    /// <param name="op">The operation when the agent has it, also when a later check fails; else null.</param>
    /// <param name="key">The valid key.</param>
    /// <param name="payload">The payload object.</param>
    /// <param name="failure">The first failed check.</param>
    /// <returns>True when every check passes.</returns>
    public static bool TryRead(
        JsonElement root,
        IReadOnlyCollection<string> supportedOps,
        int supportedVersion,
        [NotNullWhen(true)] out string? op,
        [NotNullWhen(true)] out string? key,
        out JsonElement payload,
        [NotNullWhen(false)] out EnvelopeFailure? failure)
    {
        key = null;
        payload = default;
        failure = null;
        string? sentOp = null;
        if (root.ValueKind != JsonValueKind.Object)
        {
            failure = new EnvelopeFailure(EnvelopeFailureKind.Invalid, EnvelopeField, null);
        }
        else if (!TryString(root, OpField, out sentOp))
        {
            failure = new EnvelopeFailure(EnvelopeFailureKind.Invalid, OpField, null);
        }
        else if (!root.TryGetProperty(VersionField, out JsonElement versionElement)
            || versionElement.ValueKind != JsonValueKind.Number
            || !versionElement.TryGetInt32(out int version))
        {
            failure = new EnvelopeFailure(EnvelopeFailureKind.Invalid, VersionField, null);
        }
        else if (!TryString(root, IdempotencyKeyField, out string? sentKey))
        {
            failure = new EnvelopeFailure(EnvelopeFailureKind.Invalid, IdempotencyKeyField, null);
        }
        else
        {
            key = IsValidIdempotencyKey(sentKey) ? sentKey : null;
            if (!supportedOps.Contains(sentOp))
            {
                failure = new EnvelopeFailure(EnvelopeFailureKind.UnsupportedOp, sentOp, key);
            }
            else if (version != supportedVersion)
            {
                failure = new EnvelopeFailure(EnvelopeFailureKind.UnsupportedVersion, version.ToString(CultureInfo.InvariantCulture), key);
            }
            else if (key is null)
            {
                failure = new EnvelopeFailure(EnvelopeFailureKind.Invalid, IdempotencyKeyField, null);
            }
            else if (!root.TryGetProperty(PayloadField, out payload) || payload.ValueKind != JsonValueKind.Object)
            {
                failure = new EnvelopeFailure(EnvelopeFailureKind.Invalid, PayloadField, key);
            }
        }

        op = supportedOps.FirstOrDefault(supported => supported == sentOp);
        return failure is null;
    }

    /// <summary>Reads a string property; a missing property, another type or invalid UTF-16 (a lone surrogate) gives false.</summary>
    /// <param name="element">The object.</param>
    /// <param name="name">The property name.</param>
    /// <param name="value">The value.</param>
    /// <returns>True when the property is a readable string.</returns>
    public static bool TryString(JsonElement element, string name, [NotNullWhen(true)] out string? value)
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
}

/// <summary>The first failed check of a request, for the codec to turn into the typed error of its operation.</summary>
/// <param name="Kind">The kind of failure.</param>
/// <param name="Detail">The field name, or the operation or version that is not supported.</param>
/// <param name="IdempotencyKey">The key to echo; null when it was missing or invalid.</param>
internal sealed record EnvelopeFailure(EnvelopeFailureKind Kind, string Detail, string? IdempotencyKey);

/// <summary>The kinds of failure that every operation has.</summary>
internal enum EnvelopeFailureKind
{
    /// <summary>A missing or mistyped field, or a bad key.</summary>
    Invalid,

    /// <summary>Another operation.</summary>
    UnsupportedOp,

    /// <summary>Another envelope version.</summary>
    UnsupportedVersion,
}
