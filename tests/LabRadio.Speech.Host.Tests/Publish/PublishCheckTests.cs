// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;

namespace LabRadio.Speech.Host.Tests.Publish;

/// <summary>Publish check of the speech host (FR-024, research.md R13).</summary>
public sealed class PublishCheckTests : IDisposable
{
    private readonly string _output = Directory.CreateTempSubdirectory("labradio-publish-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._output, recursive: true);

    /// <summary>
    /// A self-contained linux-arm64 publish holds the host assembly and at least one native library, and no
    /// <c>espeak-ng-data</c> path (the data is deployed from the verified asset folder).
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
        Assert.DoesNotContain(files, f => f.Contains("espeak-ng-data", StringComparison.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Path.Combine(publish, "espeak-ng-data")));
        Assert.Contains(files, f => Path.GetFileName(f) == "LabRadio.Speech.Host.dll");
        Assert.Contains(files, f => f.EndsWith(".so", StringComparison.Ordinal));
    }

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
