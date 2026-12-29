// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using LabRadio.Shared.Personas;
using LabRadio.Speech.Host.Tests.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>
/// Tests for the check of the persona cards at the start of the real speech host. A failed check ends the program with exit
/// code 78 and one error line; the test factory sees that line and a host that never serves.
/// </summary>
public sealed class CardStartupTests
{
    /// <summary>
    /// A faulty persona card, or valid cards whose callable skills are not the one operation of the host, stop start-up before
    /// the front end or the model loads, with one line that names the fault.
    /// </summary>
    /// <param name="file">The card file that is changed.</param>
    /// <param name="text">The text that is replaced in it.</param>
    /// <param name="replacement">The text in its place.</param>
    /// <param name="expected">The line.</param>
    [Theory]
    [InlineData("voice.json", "\"tool\"", "\"human\"", "Start-up check failed: Card voice: kind: is not a known value.")]
    [InlineData("voice.json", "\"speech\"", "\"director\"", "Start-up check failed: Operation speak: no card of the host speech has it as a callable skill.")]
    [InlineData("translation.json", "\"translator\"", "\"speech\"", "Start-up check failed: Callable skill translate: it is no operation of the host speech.")]
    public void Start_FaultyCardOrOtherCallableSkills_StopsBeforeTheModelLoads(string file, string text, string replacement, string expected)
    {
        // Arrange
        PersonaCards cards = PersonaCards.FromFiles(PersonaCards.EmbeddedFiles()
            .Select(f => f.Name == file ? (f.Name, f.Text.Replace(text, replacement, StringComparison.Ordinal)) : f));
        using SpeechHostFactory factory = new();
        using WebApplicationFactory<Program> host = factory.WithWebHostBuilder(web =>
            web.ConfigureTestServices(services => services.AddSingleton(cards)));

        // Act
        Assert.ThrowsAny<Exception>(() => host.CreateClient().Dispose());

        // Assert
        Assert.Equal(expected, Assert.Single(factory.Errors));
        Assert.False(factory.SynthesiserResolved);
    }
}
