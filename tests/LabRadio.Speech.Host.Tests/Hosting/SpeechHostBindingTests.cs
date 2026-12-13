// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Speech.Host.Tests.Support;
using Microsoft.Extensions.Options;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>Start-up tests of the real speech host builder (FR-012, FR-013, SC-010).</summary>
public sealed class SpeechHostBindingTests
{
    /// <summary>A non-loopback bind address stops the host before it serves, and only the key is named.</summary>
    [Theory]
    [InlineData("192.0.2.10")]
    [InlineData("0.0.0.0")]
    public void Start_NonLoopbackBindAddress_StopsTheHost(string address)
    {
        // Arrange
        using SpeechHostFactory factory = new(settings => settings["LabRadio:BindAddress"] = address);

        // Act
        Exception ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient().Dispose());

        // Assert
        OptionsValidationException validation = Assert.IsType<OptionsValidationException>(Unwrap(ex));
        Assert.Contains("LabRadio:BindAddress", validation.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(address, validation.Message, StringComparison.Ordinal);
        Assert.Equal(0, factory.Synthesiser.Calls);
    }

    /// <summary>A missing speech setting stops the host before it serves.</summary>
    [Fact]
    public void Start_MissingSpeechSetting_StopsTheHost()
    {
        // Arrange
        using SpeechHostFactory factory = new(settings => settings.Remove("LabRadio:Synthesis:HardLimit"));

        // Act
        Exception ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient().Dispose());

        // Assert
        Assert.Contains("LabRadio:Synthesis:HardLimit", Unwrap(ex).Message, StringComparison.Ordinal);
    }

    /// <summary>A model file changed by one byte stops start-up naming the file, before the model or the front end loads (FR-013).</summary>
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
        Exception ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient().Dispose());

        // Assert
        InvalidOperationException check = Assert.IsType<InvalidOperationException>(Unwrap(ex));
        Assert.Contains("model.onnx", check.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(factory.ModelDir, check.Message, StringComparison.Ordinal);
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
    }

    private static Exception Unwrap(Exception ex) => ex is AggregateException { InnerException: { } inner } ? Unwrap(inner) : ex;
}
