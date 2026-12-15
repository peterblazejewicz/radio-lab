// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Playout;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Speech;
using LabRadio.Director.Host.Workflow;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Programme;

/// <summary>Tests for the speech readiness check at the start of preparation (FR-047, SC-019: speech host not ready; research.md R19).</summary>
public sealed class SpeechReadinessTests
{
    /// <summary>The agent card route, called with the control token, answers 200: ready.</summary>
    [Fact]
    public async Task IsReadyAsync_CardRouteAnswers200_GivesReadyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        SpeechReadiness readiness = rig.Services.GetRequiredService<SpeechReadiness>();

        // Act
        bool ready = await readiness.IsReadyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.True(ready);
        Assert.Equal(1, rig.Speech.CardRequests);
    }

    /// <summary>A card route that fails gives not ready.</summary>
    [Fact]
    public async Task IsReadyAsync_CardRouteFails_GivesNotReadyAsync()
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.CardFails = true;
        SpeechReadiness readiness = rig.Services.GetRequiredService<SpeechReadiness>();

        // Act
        bool ready = await readiness.IsReadyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(ready);
        Assert.Equal(1, rig.Speech.CardRequests);
    }

    /// <summary>A speech host that does not listen gives not ready, not an exception.</summary>
    [Fact]
    public async Task IsReadyAsync_SpeechHostDown_GivesNotReadyAsync()
    {
        // Arrange
        using DirectorTestHost host = await DirectorTestHost.StartAsync(FakeSpeechServer.ClosedPortUrl(), new FakeAudioPlayer());
        SpeechReadiness readiness = host.Services.GetRequiredService<SpeechReadiness>();

        // Act
        bool ready = await readiness.IsReadyAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.False(ready);
    }

    /// <summary>
    /// A speech host not ready at preparation gives the speech-down fallbacks: no <c>speak</c> and no writer call; with a last good
    /// bulletin the news is its fallback and the ident and the sign-off come from the phrase index; without one the news is omitted
    /// and the programme is skipped <c>news_omitted</c>.
    /// </summary>
    /// <param name="withBulletin">Whether a fresh last good bulletin is stored.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareScheduledAsync_SpeechNotReady_TakesTheSpeechDownFallbacksAsync(bool withBulletin)
    {
        // Arrange
        using ProgrammeRig rig = await ProgrammeRig.StartAsync();
        rig.Speech.CardFails = true;
        string ident = await StateSeed.PhraseAsync(rig.Host.StateRoot, RunningOrderExecutor.Ident);
        string signOff = await StateSeed.PhraseAsync(rig.Host.StateRoot, RunningOrderExecutor.SignOff);
        if (withBulletin)
        {
            await StateSeed.BulletinAsync(rig.Host.StateRoot, ProgrammeRig.Now - TimeSpan.FromHours(1));
        }

        await rig.StoreAsync(ProgrammeRig.Item("a", "Hall opens"));
        await rig.Services.GetRequiredService<ProgrammeGate>().TakeAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // Act
        await rig.Services.GetRequiredService<PreparationRunner>().PrepareScheduledAsync(new DateOnly(2026, 12, 15), TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(1, rig.Speech.CardRequests);
        Assert.Empty(rig.Speech.Calls);
        Assert.Empty(rig.Model.Requests);
        RunningOrder? order = await rig.Services.GetRequiredService<RunningOrderStore>().ReadAsync("2026-12-15", TestContext.Current.CancellationToken);
        if (withBulletin)
        {
            Assert.NotNull(order);
            Assert.Equal([ident, new string('a', 64), new string('b', 64), new string('c', 64), signOff], order.Entries.Select(e => e.AudioKey));
            Assert.Equal(StateSeed.StoredDateLine, order.Entries[1].DisplayText);
            Assert.Empty(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
        }
        else
        {
            Assert.Null(order);
            AsRunEntry record = Assert.Single(rig.Services.GetRequiredService<AsRunReader>().RecordsOf("2026-12-15"));
            Assert.Equal(AsRunReason.NewsOmitted, record.Reason);
        }
    }
}
