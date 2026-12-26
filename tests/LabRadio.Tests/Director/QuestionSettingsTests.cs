// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host.Configuration;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the settings of the questions to the operator.</summary>
public sealed class QuestionSettingsTests
{
    /// <summary>The lowest and the highest value of both ranges are accepted and read.</summary>
    /// <param name="lifetime">The lifetime.</param>
    /// <param name="lifetimeSeconds">The expected lifetime in seconds.</param>
    /// <param name="sweepInterval">The sweep interval.</param>
    /// <param name="sweepSeconds">The expected sweep interval in seconds.</param>
    [Theory]
    [InlineData("00:00:10", 10, "00:00:01", 1)]
    [InlineData("01:00:00", 60 * 60, "00:01:00", 60)]
    public void Populate_LimitValues_AreRead(string lifetime, int lifetimeSeconds, string sweepInterval, int sweepSeconds)
    {
        // Arrange
        Dictionary<string, string?> values = new()
        {
            ["LabRadio:Question:Lifetime"] = lifetime,
            ["LabRadio:Question:SweepInterval"] = sweepInterval,
        };
        QuestionSettings settings = new();

        // Act
        List<string> failures = settings.Populate(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

        // Assert
        Assert.Empty(failures);
        Assert.Equal(TimeSpan.FromSeconds(lifetimeSeconds), settings.Lifetime);
        Assert.Equal(TimeSpan.FromSeconds(sweepSeconds), settings.SweepInterval);
    }
}
