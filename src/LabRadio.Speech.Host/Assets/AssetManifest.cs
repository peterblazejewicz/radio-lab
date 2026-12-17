// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace LabRadio.Speech.Host.Assets;

/// <summary>
/// The pinned hashes of the asset manifest that the host checks: the files of the
/// <c>model</c> target by file name, and the tree hash of the <c>espeak-ng-data</c> target.
/// </summary>
/// <param name="ModelFiles">SHA-256 per model file name.</param>
/// <param name="EspeakTreeSha256">The tree hash of the <c>espeak-ng-data</c> folder.</param>
internal sealed record AssetManifest(IReadOnlyDictionary<string, string> ModelFiles, string EspeakTreeSha256)
{
    /// <summary>The file name of the Kokoro model.</summary>
    public const string ModelFile = "model.onnx";

    /// <summary>The file name of the voice pack.</summary>
    public const string VoicesFile = "voices.bin";

    /// <summary>The file name of the phoneme token map.</summary>
    public const string TokensFile = "tokens.txt";

    /// <summary>The manifest field that holds a SHA-256 hash.</summary>
    private const string Sha256Field = "sha256";

    /// <summary>Reads the manifest that the build embeds from <c>deploy/assets.json</c>.</summary>
    public static AssetManifest LoadEmbedded()
    {
        using Stream stream = typeof(AssetManifest).Assembly.GetManifestResourceStream("assets.json")
            ?? throw new InvalidOperationException("The embedded asset manifest is missing.");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Parses a manifest; the <c>model</c> target must list files and the <c>espeak-ng-data</c> target a tree.</summary>
    /// <param name="json">The manifest JSON.</param>
    public static AssetManifest Parse(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        Dictionary<string, string> modelFiles = new(StringComparer.Ordinal);
        string? tree = null;
        foreach (JsonElement asset in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            switch (asset.GetProperty("target").GetString())
            {
                case "model":
                    foreach (JsonElement file in asset.GetProperty("files").EnumerateArray())
                    {
                        modelFiles.Add(Path.GetFileName(file.GetProperty("from").GetString()!), file.GetProperty(Sha256Field).GetString()!);
                    }

                    break;
                case "espeak-ng-data":
                    tree = asset.GetProperty("tree").GetProperty(Sha256Field).GetString();
                    break;
            }
        }

        if (modelFiles.Count == 0 || tree is null)
        {
            throw new InvalidOperationException("The asset manifest lacks the model files or the espeak-ng-data tree.");
        }

        return new AssetManifest(modelFiles, tree);
    }
}
