// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using LabRadio.Speech.Host.Assets;

namespace LabRadio.Speech.Host.Storage;

/// <summary>
/// The synthesis profile (data-model.md "Synthesis profile"). Its hash changes when an asset, the front end, the voice
/// or the speed changes, so stored audio of another profile is never returned.
/// </summary>
/// <param name="ModelSha256">SHA-256 of <c>model.onnx</c>.</param>
/// <param name="VoicesSha256">SHA-256 of <c>voices.bin</c>.</param>
/// <param name="TokensSha256">SHA-256 of <c>tokens.txt</c>.</param>
/// <param name="EspeakTreeSha256">The <c>espeak-ng-data</c> tree hash.</param>
/// <param name="FrontEndVersion">The front-end package version.</param>
/// <param name="Sid">The voice id.</param>
/// <param name="Speed">The speed.</param>
internal sealed record SynthesisProfile(
    string ModelSha256,
    string VoicesSha256,
    string TokensSha256,
    string EspeakTreeSha256,
    string FrontEndVersion,
    int Sid,
    double Speed)
{
    private static readonly JsonSerializerOptions s_canonical = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    /// <summary>
    /// Gets the profile hash: lower-case hexadecimal SHA-256 over the canonical JSON (fields in declaration order,
    /// snake_case names, no white space).
    /// </summary>
    [JsonIgnore]
    public string Hash => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this, s_canonical)));

    /// <summary>Builds the profile from the verified manifest hashes and the configured voice.</summary>
    /// <param name="manifest">The asset manifest whose files passed the start-up check.</param>
    /// <param name="frontEndVersion">The front-end version.</param>
    /// <param name="sid">The voice id.</param>
    /// <param name="speed">The speed.</param>
    public static SynthesisProfile From(AssetManifest manifest, string frontEndVersion, int sid, double speed) => new(
        manifest.ModelFiles[AssetManifest.ModelFile],
        manifest.ModelFiles[AssetManifest.VoicesFile],
        manifest.ModelFiles[AssetManifest.TokensFile],
        manifest.EspeakTreeSha256,
        frontEndVersion,
        sid,
        speed);
}
