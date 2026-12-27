// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Deploy;

/// <summary>The tracked system unit of the writer host, beside the user units of the other hosts.</summary>
public sealed class WriterUnitTests
{
    private const string WriterUnit = "labradio-writer.service";

    /// <summary>The network has its address before the host binds the listed one; the model server is started first when it can.</summary>
    private const string SoftUnits = "network-online.target <model-server-unit>";

    /// <summary>The folder of the tracked units.</summary>
    internal static readonly string Units = Path.Combine(FindRepositoryRoot(), "deploy", "systemd");

    private static readonly string[] s_restartKeys = ["Restart", "RestartSec", "RestartPreventExitStatus"];

    /// <summary>The unit restarts by the same rules as every other host unit.</summary>
    [Fact]
    public void Unit_RestartRules_EqualThoseOfTheOtherUnits()
    {
        // Arrange
        string[] others = [.. Directory.GetFiles(Units, "*.service").Where(path => Path.GetFileName(path) != WriterUnit)];
        ILookup<string, string> writer = Read(Path.Combine(Units, WriterUnit));

        // Act & Assert
        Assert.NotEmpty(others);
        Assert.All(others, other =>
        {
            ILookup<string, string> unit = Read(other);
            foreach (string key in s_restartKeys)
            {
                Assert.Equal(Assert.Single(unit[key]), Assert.Single(writer[key]));
            }
        });
    }

    /// <summary>
    /// A dynamic user runs the host, its state root is the state directory, and the unit follows the network and
    /// the model server without requiring them.
    /// </summary>
    [Fact]
    public void Unit_SystemService_HasDynamicUserStateDirectoryAndSoftOrder()
    {
        // Arrange & Act
        ILookup<string, string> unit = Read(Path.Combine(Units, WriterUnit));

        // Assert
        Assert.Equal("yes", Assert.Single(unit["DynamicUser"]));
        Assert.Equal("labradio-writer", Assert.Single(unit["StateDirectory"]));
        Assert.Equal("LabRadio__StateRoot=%S/labradio-writer", Assert.Single(unit["Environment"]));
        Assert.Equal("<env-file>", Assert.Single(unit["EnvironmentFile"]));
        Assert.Equal(SoftUnits, Assert.Single(unit["After"]));
        Assert.Equal(SoftUnits, Assert.Single(unit["Wants"]));
        Assert.Empty(unit["Requires"]);
        Assert.Empty(unit["Requisite"]);
        Assert.Empty(unit["BindsTo"]);
        Assert.Equal("multi-user.target", Assert.Single(unit["WantedBy"]));
    }

    /// <summary>No account, no address, no port and no path of a machine stands in the unit.</summary>
    [Fact]
    public void Unit_Text_HasNoAccountAddressOrMachinePath()
    {
        // Arrange
        ILookup<string, string> unit = Read(Path.Combine(Units, WriterUnit));

        // Act
        string values = string.Join('\n', unit.SelectMany(entries => entries));

        // Assert
        Assert.Empty(unit["User"]);
        Assert.Empty(unit["Group"]);
        Assert.Empty(unit["SupplementaryGroups"]);
        Assert.DoesNotMatch(@"\d{1,3}(\.\d{1,3}){3}|::|localhost|:\d", values);
        Assert.All(
            unit["ExecStart"].Concat(unit["WorkingDirectory"]),
            path => Assert.StartsWith("<install-root>/", path, StringComparison.Ordinal));
    }

    /// <summary>Reads the keys of a unit, each with its values.</summary>
    /// <param name="path">The unit file.</param>
    /// <returns>The values by key.</returns>
    internal static ILookup<string, string> Read(string path) => File.ReadAllLines(path)
        .Where(line => !line.StartsWith('#') && line.Contains('='))
        .Select(line => line.Split('=', 2))
        .ToLookup(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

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
