// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;

namespace LabRadio.Tests.Deploy;

/// <summary>Format of the tracked asset manifests under <c>deploy/</c>.</summary>
public sealed class AssetManifestFormatTests
{
    private const string AssetsField = "assets";
    private const string UrlField = "url";
    private const string Sha256Field = "sha256";
    private const string TargetField = "target";
    private const string FilesField = "files";
    private const string TreeField = "tree";
    private const string FromField = "from";
    private const string SpeechManifest = "assets.json";
    private const string ReadingsManifest = "readings-assets.json";

    private static readonly string[] s_assetFields = ["name", UrlField, Sha256Field, "format", TargetField];

    /// <summary>The manifest parses: version 1, each asset with its fields and either files or a tree.</summary>
    [Theory]
    [InlineData(SpeechManifest)]
    [InlineData(ReadingsManifest)]
    public void Manifest_Parses_HasVersionAndAssetFields(string manifest)
    {
        // Arrange & Act
        using JsonDocument doc = JsonDocument.Parse(Text(manifest));
        JsonElement root = doc.RootElement;
        JsonElement[] assets = [.. root.GetProperty(AssetsField).EnumerateArray()];

        // Assert
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.NotEmpty(assets);
        Assert.All(assets, asset =>
        {
            foreach (string name in s_assetFields)
            {
                Assert.Equal(JsonValueKind.String, asset.GetProperty(name).ValueKind);
            }

            Assert.True(asset.TryGetProperty(FilesField, out _) ^ asset.TryGetProperty(TreeField, out _), "an asset has either files or a tree");
        });
    }

    /// <summary>Every SHA-256 value is 64 lower-case hexadecimal characters.</summary>
    [Theory]
    [InlineData(SpeechManifest, 7)]
    [InlineData(ReadingsManifest, 6)]
    public void Manifest_EverySha256_Is64LowerCaseHex(string manifest, int least)
    {
        // Arrange
        using JsonDocument doc = JsonDocument.Parse(Text(manifest));
        List<string> hashes = [];

        // Act
        Collect(doc.RootElement, hashes);

        // Assert
        Assert.True(hashes.Count >= least, $"found {hashes.Count} sha256 values");
        Assert.All(hashes, h => Assert.Matches("^[0-9a-f]{64}$", h));
    }

    /// <summary>No placeholder value is left.</summary>
    [Theory]
    [InlineData(SpeechManifest)]
    [InlineData(ReadingsManifest)]
    public void Manifest_Text_HasNoPlaceholderValue(string manifest)
    {
        // Arrange & Act
        string text = Text(manifest);

        // Assert
        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.DoesNotContain("pinned at implement", text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Every URL is https on a public host name (not an address, not a local name).</summary>
    [Theory]
    [InlineData(SpeechManifest)]
    [InlineData(ReadingsManifest)]
    public void Manifest_EveryUrl_IsHttpsOnPublicHost(string manifest)
    {
        // Arrange & Act
        using JsonDocument doc = JsonDocument.Parse(Text(manifest));

        // Assert
        Assert.All(doc.RootElement.GetProperty(AssetsField).EnumerateArray(), asset =>
        {
            Uri url = new(asset.GetProperty(UrlField).GetString()!);
            Assert.Equal(Uri.UriSchemeHttps, url.Scheme);
            Assert.False(IPAddress.TryParse(url.Host, out _), url.Host);
            Assert.Contains('.', url.Host);
            Assert.False(url.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || url.Host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) || url.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase), url.Host);
        });
    }

    /// <summary>No lab value: no absolute path, no user folder; extracted paths are relative to the archive.</summary>
    [Theory]
    [InlineData(SpeechManifest)]
    [InlineData(ReadingsManifest)]
    public void Manifest_Text_HasNoLabValue(string manifest)
    {
        // Arrange & Act
        string text = Text(manifest);
        using JsonDocument doc = JsonDocument.Parse(text);

        // Assert
        Assert.DoesNotMatch(@"(?<![A-Za-z])[A-Za-z]:[\\/]|\\\\|/home/|/Users/|~/", text);
        foreach (JsonElement asset in doc.RootElement.GetProperty(AssetsField).EnumerateArray())
        {
            string target = asset.GetProperty(TargetField).GetString()!;
            Assert.Matches("^[A-Za-z0-9._-]+$", target);
            IEnumerable<string> froms = asset.TryGetProperty(FilesField, out JsonElement files)
                ? files.EnumerateArray().Select(f => f.GetProperty(FromField).GetString()!)
                : [asset.GetProperty(TreeField).GetProperty(FromField).GetString()!];
            Assert.All(froms, from => Assert.False(from.StartsWith('/') || from.Contains("..", StringComparison.Ordinal), from));
        }
    }

    private static string Text(string manifest) => File.ReadAllText(Path.Combine(FindRepositoryRoot(), "deploy", manifest));

    private static void Collect(JsonElement element, List<string> hashes)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.Name == Sha256Field)
                {
                    hashes.Add(property.Value.GetString() ?? string.Empty);
                }
                else
                {
                    Collect(property.Value, hashes);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                Collect(item, hashes);
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LabRadio.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LabRadio.slnx not found above the test output folder.");
    }
}
