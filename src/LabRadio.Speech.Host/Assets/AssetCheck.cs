// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using System.Text;
using LabRadio.ServiceDefaults.Hosting;

namespace LabRadio.Speech.Host.Assets;

/// <summary>The start-up hash check of the model files and the <c>espeak-ng-data</c> tree (FR-013).</summary>
internal static class AssetCheck
{
    /// <summary>Checks every model file and the data tree against the manifest; a failure names the file, never a path.</summary>
    /// <param name="manifest">The pinned hashes.</param>
    /// <param name="modelDir">The model folder.</param>
    /// <param name="espeakDataDir">The <c>espeak-ng-data</c> folder.</param>
    /// <exception cref="StartupCheckException">A file is missing or its hash differs.</exception>
    public static void Verify(AssetManifest manifest, string modelDir, string espeakDataDir)
    {
        foreach ((string name, string sha256) in manifest.ModelFiles)
        {
            string path = Path.Combine(modelDir, name);
            if (!File.Exists(path))
            {
                throw new StartupCheckException($"Asset check failed: model file {name} is missing.");
            }

            if (!string.Equals(FileHash(path), sha256, StringComparison.Ordinal))
            {
                throw new StartupCheckException($"Asset check failed: model file {name} does not match its pinned SHA-256.");
            }
        }

        if (!Directory.Exists(espeakDataDir) || !string.Equals(TreeHash(espeakDataDir), manifest.EspeakTreeSha256, StringComparison.Ordinal))
        {
            throw new StartupCheckException("Asset check failed: the espeak-ng-data tree does not match its pinned SHA-256.");
        }
    }

    /// <summary>
    /// The tree hash of contracts/asset-manifest.md: SHA-256 over the lines
    /// <c>&lt;relative path with '/'&gt;\t&lt;file sha256&gt;\n</c>, sorted by path (ordinal).
    /// </summary>
    /// <param name="folder">The tree root.</param>
    /// <returns>The lower-case hexadecimal tree hash.</returns>
    public static string TreeHash(string folder)
    {
        StringBuilder lines = new();
        IEnumerable<string> paths = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Order(StringComparer.Ordinal);
        foreach (string relative in paths)
        {
            lines.Append(relative).Append('\t').Append(FileHash(Path.Combine(folder, relative))).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToString())));
    }

    private static string FileHash(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
