// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text;

namespace LabRadio.Speech.Host.Tests.Publish;

/// <summary>Publish check of the speech host.</summary>
public sealed class PublishCheckTests : IDisposable
{
    private const string EspeakDataFolder = "espeak-ng-data";
    private readonly string _output = Directory.CreateTempSubdirectory("labradio-publish-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._output, recursive: true);

    /// <summary>
    /// A self-contained linux-arm64 publish holds the host assembly and at least one native library, and no
    /// <c>espeak-ng-data</c> path (the data is deployed from the verified asset folder). No file holds the
    /// absolute repository root path or NuGet package root path (UTF-8 or UTF-16LE, either slash form), so stack traces
    /// show no build path.
    /// </summary>
    [Fact]
    [Trait("Category", "Publish")]
    public async Task Publish_LinuxArm64_HoldsNativeLibrariesAndNoEspeakDataAsync()
    {
        // Arrange
        string project = Path.Combine(RepositoryRoot(), "src", "LabRadio.Speech.Host", "LabRadio.Speech.Host.csproj");
        string publish = Path.Combine(this._output, "publish");
        ProcessStartInfo start = new("dotnet")
        {
            ArgumentList = { "publish", project, "-c", "Release", "-r", "linux-arm64", "--self-contained", "-o", publish, "--artifacts-path", Path.Combine(this._output, "artifacts"), "-nologo" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        // Act
        using Process process = Process.Start(start)!;
        Task<string> stdout = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
        string log = await stdout.ConfigureAwait(true) + await stderr.ConfigureAwait(true);

        // Assert
        Assert.True(process.ExitCode == 0, log);
        string[] files = Directory.GetFiles(publish, "*", SearchOption.AllDirectories);
        Assert.DoesNotContain(files, f => f.Contains(EspeakDataFolder, StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Path.Combine(publish, EspeakDataFolder)));
        Assert.Contains(files, f => Path.GetFileName(f) == "LabRadio.Speech.Host.dll");
        Assert.Contains(files, f => f.EndsWith(".so", StringComparison.Ordinal));
        byte[][] needles = RootPathNeedles(RepositoryRoot());
        Assert.DoesNotContain(files, f => ContainsAny(File.ReadAllBytes(f), needles));
        byte[][] packageNeedles = RootPathNeedles(NuGetPackageRoot());
        Assert.DoesNotContain(files, f => ContainsAny(File.ReadAllBytes(f), packageNeedles));
        byte[][] repositoryName = NameNeedles(Path.GetFileName(RepositoryRoot()));
        Assert.DoesNotContain(files, f => Path.GetFileName(f).StartsWith("LabRadio.", StringComparison.Ordinal) && ContainsAny(File.ReadAllBytes(f), repositoryName));
    }

    // The repository folder name appears in a Source Link map or repository URL; our own assemblies and .pdb files hold neither.
    private static byte[][] NameNeedles(string name) => [Encoding.UTF8.GetBytes(name), Encoding.Unicode.GetBytes(name)];

    private static bool ContainsAny(byte[] content, byte[][] needles) =>
        needles.Any(needle => content.AsSpan().IndexOf(needle) >= 0);

    private static byte[][] RootPathNeedles(string root)
    {
        List<byte[]> needles = [];
        foreach (string drive in (string[])[root[..1].ToUpperInvariant(), root[..1].ToLowerInvariant()])
        {
            string backslashes = drive + root[1..].Replace('/', '\\');
            foreach (string path in (string[])[backslashes, backslashes.Replace('\\', '/')])
            {
                needles.Add(Encoding.UTF8.GetBytes(path));
                needles.Add(Encoding.Unicode.GetBytes(path));
            }

            // The Source Link map in a .pdb is JSON, so it holds the root with escaped backslashes.
            needles.Add(Encoding.UTF8.GetBytes(backslashes.Replace("\\", "\\\\")));

            // A portable .pdb stores a document name as length-prefixed segments, not as one path string.
            needles.Add([.. (drive + root[1..]).Split('\\', '/').SelectMany(segment => Encoding.UTF8.GetBytes(segment).Prepend((byte)segment.Length))]);
        }

        return [.. needles];
    }

    // The NuGet global packages folder is a local path too (no absolute path in a tracked file): NUGET_PACKAGES, else the user-profile default.
    private static string NuGetPackageRoot() =>
        Path.TrimEndingDirectorySeparator(Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } root
            ? root
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"));

    private static string RepositoryRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LabRadio.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LabRadio.slnx not found above the test output.");
    }
}
