// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Xml.Linq;
using LabRadio.Contracts;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Programme;
using LabRadio.Director.Host.Station;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.LanPage;

/// <summary>Tests for the state of the page with no current programme, and for the current programme at the day's edges.</summary>
public sealed class PageStateTests
{
    private static readonly DateTimeOffset s_slot = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);

    /// <summary>No running order and no as-run record: before the first programme.</summary>
    [Fact]
    public async Task Page_EmptyStateRoot_IsBeforeTheFirstProgrammeAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(new FakeTimeProvider(s_slot));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Contains("<main data-state=\"before_first_programme\">", page.ToString(), StringComparison.Ordinal);
        Assert.Equal("before_first_programme", LanPageRig.State(page));
        Assert.Empty(LanPageRig.With(page, "data-unit"));
    }

    /// <summary>The day's programme with a programme-level record is a skipped day with its reason.</summary>
    [Fact]
    public async Task Page_ProgrammeLevelRecord_IsASkippedDayWithItsReasonAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(s_slot + TimeSpan.FromHours(2)),
            root => StationRig.RecordsAsync(root, StationRig.ProgrammeSkip("2026-12-15", s_slot, AsRunReason.MissedSlot, s_slot)));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("skipped_day", LanPageRig.State(page));
        Assert.Equal("missed_slot", Assert.Single(LanPageRig.With(page, "data-skip-reason")).Value);
    }

    /// <summary>A skipped programme whose running order was written still shows the skipped day.</summary>
    [Fact]
    public async Task Page_SkippedProgrammeWithARunningOrder_IsASkippedDayAsync()
    {
        // Arrange
        using DirectorTestHost host = await StationRig.StartAsync(
            new FakeTimeProvider(s_slot + TimeSpan.FromHours(2)),
            async root =>
            {
                await StateSeed.RunningOrderAsync(root, LanPageRig.Programme()).ConfigureAwait(false);
                await StationRig.RecordsAsync(root, StationRig.ProgrammeSkip("2026-12-15", s_slot, AsRunReason.HardOut, s_slot + TimeSpan.FromHours(1))).ConfigureAwait(false);
            });

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("skipped_day", LanPageRig.State(page));
        Assert.Equal("hard_out", Assert.Single(LanPageRig.With(page, "data-skip-reason")).Value);
        Assert.Empty(LanPageRig.With(page, "data-unit"));
    }

    /// <summary>Before the day's preparation starts: the next programme with its slot time.</summary>
    [Fact]
    public async Task Page_PreparationNotStarted_IsTheNextProgrammeWithItsSlotAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("next_programme", LanPageRig.State(page));
        Assert.Equal("2026-12-15 07:00", Assert.Single(LanPageRig.With(page, "data-slot")).Value);
    }

    /// <summary>While the day's preparation holds the gate: in preparation with its slot time.</summary>
    [Fact]
    public async Task Page_PreparationRuns_IsInPreparationWithItsSlotAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        ProgrammeGate gate = host.Services.GetRequiredService<ProgrammeGate>();
        await Eventually.HoldsAsync(gate.TryTake);
        gate.Hold(LanPageRig.ProgrammeId, ProgrammePhase.Preparing);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("in_preparation", LanPageRig.State(page));
        Assert.Equal("2026-12-15 07:00", Assert.Single(LanPageRig.With(page, "data-slot")).Value);
    }

    /// <summary>The slot is shown in the local time of the programme in winter and in summer time, and the page names no zone.</summary>
    /// <param name="now">Now, in UTC, one hour before the slot at 07:00 local time.</param>
    /// <param name="expected">The expected start.</param>
    [Theory]
    [InlineData("2026-12-15T11:00:00Z", "2026-12-15 07:00")]
    [InlineData("2026-07-15T10:00:00Z", "2026-07-15 07:00")]
    public async Task Page_ZoneWithSummerTime_ShowsTheSlotInLocalTimeAsync(string now, string expected)
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(
            new FakeTimeProvider(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)),
            values => values[ProgrammeSettings.TimeZoneKey] = "America/New_York");

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("next_programme", LanPageRig.State(page));
        Assert.Equal(expected, Assert.Single(LanPageRig.With(page, "data-slot")).Value);
        Assert.DoesNotContain("UTC", page.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A programme with omitted segments is the current programme.</summary>
    [Fact]
    public async Task Page_ProgrammeWithOmittedSegments_IsCurrentAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync();
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(), LanPageRig.Summary(LanPageRig.ProgrammeId, news: SegmentStatus.Omitted, podcast: SegmentStatus.Omitted));

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Equal(LanPageRig.ProgrammeId, Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
    }

    /// <summary>
    /// A programme whose last entry has only its <c>started</c> record stays the current programme. The state is written after the host
    /// has started, so playout does not take the programme and end that entry. The page shows no end, so the phase is read from its resolver.
    /// </summary>
    [Fact]
    public async Task Page_LastEntryOnlyStarted_IsTheCurrentProgrammeAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(new FakeTimeProvider(s_slot + TimeSpan.FromMinutes(30)));
        RunningOrder order = LanPageRig.Programme();
        await LanPageRig.WriteAsync(host, order);
        AsRunEntry[] played = [.. order.Entries.Select(e => StationRig.Played(order, e.Index, s_slot))];
        await StationRig.RecordsAsync(host.StateRoot, [.. played[..^1], played[^1] with { Event = AsRunEvent.Started, Outcome = null }]);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);
        CurrentProgramme current = await host.Services.GetRequiredService<CurrentProgrammeResolver>().ResolveAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Equal("2026-12-15", Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
        Assert.Equal(StatusPhase.WaitingToAir, current.Phase);
    }

    /// <summary>A programme still on air after 00:00 UTC is the current programme, not the new day's state.</summary>
    [Fact]
    public async Task Page_OnAirAfterMidnight_IsTheCurrentProgrammeAsync()
    {
        // Arrange
        using DirectorTestHost host = await LanPageRig.StartAsync(new FakeTimeProvider(new DateTimeOffset(2026, 12, 16, 0, 30, 0, TimeSpan.Zero)));
        await LanPageRig.WriteAsync(host, LanPageRig.Programme(startAt: new DateTimeOffset(2026, 12, 15, 23, 50, 0, TimeSpan.Zero)));
        ProgrammeGate gate = host.Services.GetRequiredService<ProgrammeGate>();
        await Eventually.HoldsAsync(gate.TryTake);
        gate.Hold(LanPageRig.ProgrammeId, ProgrammePhase.Airing);

        // Act
        XDocument page = await LanPageRig.PageAsync(host);

        // Assert
        Assert.Equal("current", LanPageRig.State(page));
        Assert.Equal(LanPageRig.ProgrammeId, Assert.Single(LanPageRig.With(page, "data-programme-id")).Attribute("data-programme-id")!.Value);
    }
}
