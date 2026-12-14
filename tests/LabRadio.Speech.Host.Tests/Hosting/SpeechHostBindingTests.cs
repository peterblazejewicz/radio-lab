// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Tests.Support;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>
/// Start-up tests of the real speech host (FR-012, FR-013, SC-010). A failed check ends the program with exit code 78
/// and one error line (contracts/configuration.md "Start-up exit"); the test factory sees a host that never serves.
/// </summary>
public sealed class SpeechHostBindingTests
{
    private const string StackFrame = "   at ";
    private const string BindAddressKey = "LabRadio:BindAddress";
    private const string HardLimitKey = "LabRadio:Synthesis:HardLimit";

    /// <summary>A non-loopback bind address stops the host before it serves, with one error line that names only the key.</summary>
    [Theory]
    [InlineData("192.0.2.10")]
    [InlineData("0.0.0.0")]
    public void Start_NonLoopbackBindAddress_StopsTheHost(string address)
    {
        // Arrange
        using SpeechHostFactory factory = new(settings => settings[BindAddressKey] = address);

        // Act
        Assert.ThrowsAny<Exception>(() => factory.CreateClient().Dispose());

        // Assert
        string line = Assert.Single(factory.Errors);
        Assert.Contains(BindAddressKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(address, line, StringComparison.Ordinal);
        Assert.DoesNotContain(StackFrame, line, StringComparison.Ordinal);
        Assert.Equal(0, factory.Synthesiser.Calls);
    }

    /// <summary>A missing speech setting stops the host before it serves, with one error line that names the key.</summary>
    [Fact]
    public void Start_MissingSpeechSetting_StopsTheHost()
    {
        // Arrange
        using SpeechHostFactory factory = new(settings => settings.Remove(HardLimitKey));

        // Act
        Assert.ThrowsAny<Exception>(() => factory.CreateClient().Dispose());

        // Assert
        string line = Assert.Single(factory.Errors);
        Assert.Contains(HardLimitKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(StackFrame, line, StringComparison.Ordinal);
    }

    /// <summary>A model file changed by one byte stops start-up with one error line that names the file, before the model or the front end loads (FR-013).</summary>
    [Fact]
    public void Start_ModelFileChangedByOneByte_StopsBeforeModelLoads()
    {
        // Arrange
        using SpeechHostFactory factory = new(realAssetCheck: true);
        string model = Path.Combine(factory.ModelDir, "model.onnx");
        byte[] bytes = File.ReadAllBytes(model);
        bytes[0] ^= 0x01;
        File.WriteAllBytes(model, bytes);

        // Act
        Assert.ThrowsAny<Exception>(() => factory.CreateClient().Dispose());

        // Assert
        string line = Assert.Single(factory.Errors);
        Assert.Contains("model.onnx", line, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.ModelDir, line, StringComparison.Ordinal);
        Assert.DoesNotContain(StackFrame, line, StringComparison.Ordinal);
        Assert.False(factory.SynthesiserResolved);
    }

    /// <summary>The same asset set unchanged passes the real check and the host serves (control case of the test above).</summary>
    [Fact]
    public void Start_MatchingAssetSet_PassesTheRealCheck()
    {
        // Arrange
        using SpeechHostFactory factory = new(realAssetCheck: true);

        // Act
        factory.CreateClient().Dispose();

        // Assert
        Assert.True(factory.SynthesiserResolved);
        Assert.Empty(factory.Errors);
    }
}
