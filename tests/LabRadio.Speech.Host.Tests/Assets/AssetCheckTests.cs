// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using System.Text;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Speech.Host.Assets;
using LabRadio.Speech.Host.Storage;

namespace LabRadio.Speech.Host.Tests.Assets;

/// <summary>Tests for the start-up asset check.</summary>
public sealed class AssetCheckTests : IDisposable
{
    private const string ModelFile = "model.onnx";
    private const string VoicesFile = "voices.bin";
    private const string EspeakDataFolder = "espeak-ng-data";
    private static readonly string[] s_modelFiles = [ModelFile, VoicesFile, "tokens.txt", "LICENSE"];

    private readonly string _root = Directory.CreateTempSubdirectory("labradio-assets-").FullName;
    private readonly string _modelDir;
    private readonly string _espeakDir;

    /// <summary>Initializes a new instance of the <see cref="AssetCheckTests"/> class with a small asset set.</summary>
    public AssetCheckTests()
    {
        this._modelDir = Directory.CreateDirectory(Path.Combine(this._root, "model")).FullName;
        this._espeakDir = Directory.CreateDirectory(Path.Combine(this._root, EspeakDataFolder)).FullName;
        foreach (string name in s_modelFiles)
        {
            File.WriteAllText(Path.Combine(this._modelDir, name), "content of " + name);
        }

        Directory.CreateDirectory(Path.Combine(this._espeakDir, "voices", "!v"));
        File.WriteAllText(Path.Combine(this._espeakDir, "en_dict"), "dictionary");
        File.WriteAllText(Path.Combine(this._espeakDir, "phontab"), "phonemes");
        File.WriteAllText(Path.Combine(this._espeakDir, "voices", "!v", "f1"), "variant");
    }

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._root, recursive: true);

    /// <summary>Files that match the manifest pass.</summary>
    [Fact]
    public void Verify_MatchingFiles_Passes()
    {
        // Arrange
        AssetManifest manifest = this.Manifest();

        // Act & Assert
        AssetCheck.Verify(manifest, this._modelDir, this._espeakDir);
    }

    /// <summary>A missing model file stops the check and names the file.</summary>
    [Fact]
    public void Verify_MissingFile_StopsCheckAndNamesIt()
    {
        // Arrange
        AssetManifest manifest = this.Manifest();
        File.Delete(Path.Combine(this._modelDir, VoicesFile));

        // Act
        StartupCheckException ex = Assert.Throws<StartupCheckException>(() => AssetCheck.Verify(manifest, this._modelDir, this._espeakDir));

        // Assert
        Assert.Contains(VoicesFile, ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(this._root, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A model file changed by one byte stops the check and names the file.</summary>
    [Fact]
    public void Verify_ModelFileChangedByOneByte_StopsCheckAndNamesIt()
    {
        // Arrange
        AssetManifest manifest = this.Manifest();
        ChangeOneByte(Path.Combine(this._modelDir, ModelFile));

        // Act
        StartupCheckException ex = Assert.Throws<StartupCheckException>(() => AssetCheck.Verify(manifest, this._modelDir, this._espeakDir));

        // Assert
        Assert.Contains(ModelFile, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A data file changed by one byte stops the check and names the tree.</summary>
    [Fact]
    public void Verify_DataFileChangedByOneByte_StopsCheck()
    {
        // Arrange
        AssetManifest manifest = this.Manifest();
        ChangeOneByte(Path.Combine(this._espeakDir, "voices", "!v", "f1"));

        // Act
        StartupCheckException ex = Assert.Throws<StartupCheckException>(() => AssetCheck.Verify(manifest, this._modelDir, this._espeakDir));

        // Assert
        Assert.Contains(EspeakDataFolder, ex.Message, StringComparison.Ordinal);
    }

    /// <summary>A missing data file stops the check.</summary>
    [Fact]
    public void Verify_MissingDataFile_StopsCheck()
    {
        // Arrange
        AssetManifest manifest = this.Manifest();
        File.Delete(Path.Combine(this._espeakDir, "phontab"));

        // Act & Assert
        Assert.Throws<StartupCheckException>(() => AssetCheck.Verify(manifest, this._modelDir, this._espeakDir));
    }

    /// <summary>The tree hash is the SHA-256 of sorted lines "relative path with '/', tab, file SHA-256, line feed".</summary>
    [Fact]
    public void TreeHash_ManifestContract_IsFollowed()
    {
        // Arrange
        string expected = Sha256Hex(Encoding.UTF8.GetBytes(
            "en_dict\t" + this.FileHash("en_dict") + "\n" +
            "phontab\t" + this.FileHash("phontab") + "\n" +
            "voices/!v/f1\t" + this.FileHash(Path.Combine("voices", "!v", "f1")) + "\n"));


        // Act
        string actual = AssetCheck.TreeHash(this._espeakDir);

        // Assert
        Assert.Equal(expected, actual);
    }

    /// <summary>The synthesis profile takes the model, voices and token hashes from the files of these names.</summary>
    [Fact]
    public void SynthesisProfile_From_TakesEachHashFromItsFile()
    {
        // Arrange
        AssetManifest manifest = this.Manifest();

        // Act
        SynthesisProfile profile = SynthesisProfile.From(manifest, "1.6.1", 0, 1.0);

        // Assert
        Assert.Equal(
            (this.ModelHash("model.onnx"), this.ModelHash("voices.bin"), this.ModelHash("tokens.txt")),
            (profile.ModelSha256, profile.VoicesSha256, profile.TokensSha256));
    }

    /// <summary>The embedded manifest is the tracked one: four model files and a tree hash, all pinned.</summary>
    [Fact]
    public void LoadEmbedded_EmbeddedManifest_HoldsPinnedModelFilesAndTree()
    {
        // Arrange & Act
        AssetManifest manifest = AssetManifest.LoadEmbedded();

        // Assert
        Assert.Equal(s_modelFiles.Order(StringComparer.Ordinal), manifest.ModelFiles.Keys.Order(StringComparer.Ordinal));
        Assert.All(manifest.ModelFiles.Values.Append(manifest.EspeakTreeSha256), h => Assert.Matches("^[0-9a-f]{64}$", h));
    }

    private static void ChangeOneByte(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        bytes[0] ^= 0x01;
        File.WriteAllBytes(path, bytes);
    }

    private static string Sha256Hex(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private string FileHash(string relative) => Sha256Hex(File.ReadAllBytes(Path.Combine(this._espeakDir, relative)));

    private string ModelHash(string name) => Sha256Hex(File.ReadAllBytes(Path.Combine(this._modelDir, name)));

    private AssetManifest Manifest()
    {
        StringBuilder files = new();
        foreach (string name in s_modelFiles)
        {
            string hash = Sha256Hex(File.ReadAllBytes(Path.Combine(this._modelDir, name)));
            files.Append(files.Length == 0 ? string.Empty : ",").Append("{\"from\":\"m/").Append(name).Append("\",\"sha256\":\"").Append(hash).Append("\"}");
        }

        string json = $$"""
            {
              "version": 1,
              "assets": [
                { "name": "m", "url": "https://example.org/m.tar.bz2", "sha256": "{{new string('0', 64)}}", "format": "tar.bz2", "target": "model",
                  "files": [{{files}}] },
                { "name": "e", "url": "https://example.org/e.zip", "sha256": "{{new string('0', 64)}}", "format": "zip", "target": "espeak-ng-data",
                  "tree": { "from": "x/espeak-ng-data/", "sha256": "{{AssetCheck.TreeHash(this._espeakDir)}}" } }
              ]
            }
            """;
        return AssetManifest.Parse(json);
    }
}
