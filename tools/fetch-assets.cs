// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0
#:package SharpZipLib
// The version comes from Directory.Packages.props (central package management applies to file-based apps).

// Usage: dotnet run tools/fetch-assets.cs -- --manifest deploy/assets.json --dest <asset-root> [--cache <dir>]
// Downloads each asset, checks the archive SHA-256, extracts only the listed files and tree into a
// staging folder, checks every file hash and the tree hash, then moves staging into <dest>.
// Any mismatch: exit 1, staging deleted, nothing placed in <dest>.

using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ICSharpCode.SharpZipLib.BZip2;

string? Arg(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

string? manifestPath = Arg("--manifest");
string? destArg = Arg("--dest");
if (manifestPath is null || destArg is null)
{
    Console.Error.WriteLine("usage: fetch-assets --manifest <file> --dest <asset-root> [--cache <dir>]");
    return 2;
}

string dest = Path.GetFullPath(destArg);
string cache = Path.GetFullPath(Arg("--cache") ?? Path.Combine(dest, "cache"));
string staging = Path.Combine(dest, ".staging-" + Guid.NewGuid().ToString("N"));
var manifest = ReadManifest(File.ReadAllText(manifestPath));
Directory.CreateDirectory(cache);
Directory.CreateDirectory(staging);

var errors = new List<string>();
try
{
    using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
    foreach (var asset in manifest.Assets)
    {
        string archive = Path.Combine(cache, asset.Name + "." + asset.Format.Replace('.', '_'));
        if (File.Exists(archive))
        {
            Console.WriteLine($"[{asset.Name}] cached archive reused");
        }
        else
        {
            Console.WriteLine($"[{asset.Name}] downloading {asset.Url}");
            string part = archive + ".part";
            using (var response = http.Send(new HttpRequestMessage(HttpMethod.Get, asset.Url), HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                using var src = response.Content.ReadAsStream();
                using var dst = File.Create(part);
                src.CopyTo(dst);
            }
            File.Move(part, archive, overwrite: true);
        }

        string archiveHash = HashFile(archive);
        Console.WriteLine($"[{asset.Name}] archive sha256 {archiveHash}");
        if (!Same(archiveHash, asset.Sha256))
        {
            errors.Add($"{asset.Name}: archive sha256 mismatch, expected {asset.Sha256}, computed {archiveHash}");
            File.Delete(archive); // discard it, so the next run downloads again instead of reusing it
            continue; // never extract an unverified archive
        }

        string root = Path.Combine(staging, asset.Target);
        Directory.CreateDirectory(root);
        var wanted = new List<(string From, string Prefix)>();

        // Map archive entry name -> relative output path.
        Func<string, string?> map;
        if (asset.Files is { Count: > 0 })
        {
            var byFrom = asset.Files.ToDictionary(f => f.From, f => Path.GetFileName(f.From), StringComparer.Ordinal);
            map = name => byFrom.TryGetValue(name, out var n) ? n : null;
        }
        else if (asset.Tree is { } tree)
        {
            string prefix = tree.From.EndsWith('/') ? tree.From : tree.From + "/";
            map = name => name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length ? name[prefix.Length..] : null;
        }
        else
        {
            throw new InvalidOperationException($"{asset.Name}: neither files nor tree");
        }

        var extracted = new HashSet<string>(StringComparer.Ordinal);
        void Save(string entryName, Stream data)
        {
            string? rel = map(entryName);
            if (rel is null)
            {
                return;
            }

            if (rel.Split('/').Any(p => p is ".." or ""))
            {
                throw new InvalidOperationException($"unsafe path {entryName}");
            }

            string path = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"unsafe path {entryName}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var o = File.Create(path))
            {
                data.CopyTo(o);
            }

            extracted.Add(rel);
        }

        switch (asset.Format)
        {
            case "tar.bz2" or "tar.gz":
                using (Stream unpacked = asset.Format == "tar.gz"
                    ? new GZipStream(File.OpenRead(archive), CompressionMode.Decompress)
                    : new BZip2InputStream(File.OpenRead(archive)))
                using (var tar = new TarReader(unpacked))
                {
                    while (tar.GetNextEntry(copyData: false) is { } e)
                    {
                        if (e.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile && e.DataStream is { } ds)
                        {
                            Save(e.Name.TrimStart('.', '/'), ds);
                        }
                    }
                }
                break;
            case "zip":
                using (var zip = ZipFile.OpenRead(archive))
                {
                    foreach (var e in zip.Entries)
                    {
                        if (e.Name.Length > 0)
                        {
                            using var s = e.Open();
                            Save(e.FullName, s);
                        }
                    }
                }
                break;
            default:
                throw new InvalidOperationException($"{asset.Name}: unsupported format {asset.Format}");
        }

        if (asset.Files is { } files)
        {
            foreach (var f in files)
            {
                string rel = Path.GetFileName(f.From);
                if (!extracted.Contains(rel)) { errors.Add($"{asset.Name}: {f.From} not found in archive"); continue; }
                string h = HashFile(Path.Combine(root, rel));
                Console.WriteLine($"[{asset.Name}] {f.From} sha256 {h}");
                if (!Same(h, f.Sha256))
                {
                    errors.Add($"{asset.Name}: {f.From} sha256 mismatch, expected {f.Sha256}, computed {h}");
                }
            }
        }

        if (asset.Tree is { } t)
        {
            if (extracted.Count == 0) { errors.Add($"{asset.Name}: no file under {t.From}"); continue; }
            var sb = new StringBuilder();
            foreach (var rel in extracted.Order(StringComparer.Ordinal))
            {
                sb.Append(rel).Append('\t').Append(HashFile(Path.Combine(root, rel))).Append('\n');
            }

            string th = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
            Console.WriteLine($"[{asset.Name}] tree {t.From} ({extracted.Count} files) sha256 {th}");
            if (!Same(th, t.Sha256))
            {
                errors.Add($"{asset.Name}: tree {t.From} sha256 mismatch, expected {t.Sha256}, computed {th}");
            }
        }
    }

    if (errors.Count == 0)
    {
        foreach (var asset in manifest.Assets)
        {
            string from = Path.Combine(staging, asset.Target);
            string to = Path.Combine(dest, asset.Target);
            if (Directory.Exists(to))
            {
                Directory.Delete(to, recursive: true);
            }

            Directory.Move(from, to);
        }
    }
}
finally
{
    Directory.Delete(staging, recursive: true);
}

if (errors.Count > 0)
{
    foreach (var e in errors)
    {
        Console.Error.WriteLine("FAIL " + e);
    }

    Console.Error.WriteLine("nothing extracted to " + dest);
    return 1;
}
Console.WriteLine("OK all assets verified and placed");
return 0;

static string HashFile(string path)
{
    using var s = File.OpenRead(path);
    return Convert.ToHexStringLower(SHA256.HashData(s));
}

static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

static Manifest ReadManifest(string json)
{
    using var doc = JsonDocument.Parse(json);
    var root = doc.RootElement;
    if (root.GetProperty("version").GetInt32() != 1)
    {
        throw new InvalidOperationException("unsupported manifest version");
    }

    var assets = new List<Asset>();
    foreach (var a in root.GetProperty("assets").EnumerateArray())
    {
        List<AssetFile>? files = a.TryGetProperty("files", out var fs)
            ? fs.EnumerateArray().Select(f => new AssetFile(f.GetProperty("from").GetString()!, f.GetProperty("sha256").GetString()!)).ToList()
            : null;
        AssetTree? tree = a.TryGetProperty("tree", out var t)
            ? new AssetTree(t.GetProperty("from").GetString()!, t.GetProperty("sha256").GetString()!)
            : null;
        assets.Add(new Asset(a.GetProperty("name").GetString()!, a.GetProperty("url").GetString()!, a.GetProperty("sha256").GetString()!,
            a.GetProperty("format").GetString()!, a.GetProperty("target").GetString()!, files, tree));
    }
    return new Manifest(assets);
}

internal sealed record Manifest(List<Asset> Assets);
internal sealed record Asset(string Name, string Url, string Sha256, string Format, string Target, List<AssetFile>? Files, AssetTree? Tree);
internal sealed record AssetFile(string From, string Sha256);
internal sealed record AssetTree(string From, string Sha256);
