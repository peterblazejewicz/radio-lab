// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.RegularExpressions;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Source;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the start-up check of the timetable.</summary>
public sealed class TimetableSettingsTests : IDisposable
{
    private const string TimetableKey = "LabRadio:Timetable";
    private const string PreparationLeadKey = "LabRadio:Programme:PreparationLead";
    private const string NewsBudgetKey = "LabRadio:Programme:NewsBudget";
    private const string LeadOf20Minutes = PreparationLeadKey + "=00:20:00;" + NewsBudgetKey + "=00:10:00;";
    private const int ConfigExitCode = 78;
    private static readonly Regex s_key = new("LabRadio:Timetable[:A-Za-z0-9]*", RegexOptions.CultureInvariant);
    private static readonly Uri s_speech = new("http://127.0.0.1:18081/");
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-timetable-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Each fault of the timetable stops start-up with exit 78 and one line that names its one key, never the value.</summary>
    /// <param name="namedKey">The key the line must name, without the key of the timetable.</param>
    /// <param name="changes">
    /// The changes to a valid timetable, separated by <c>;</c>: <c>key=value</c>, or a key alone, which goes with every key below it. A key
    /// that starts with <c>:</c> is one of the timetable.
    /// </param>
    [Theory]

    // The first block does not start with the on-air hours.
    [InlineData(":0:Start", ":0:Start=06:01;:3:Repeats=06:01")]
    [InlineData(":0:Start", ":0:Start=05:59;:3:Repeats=05:59")]

    // A start that is not later than the one before.
    [InlineData(":5:Start", ":5:Start=16:00")]
    [InlineData(":5:Start", ":5:Start=15:59")]

    // A start outside the on-air hours.
    [InlineData(":5:Start", ":5:Start=22:00")]
    [InlineData(":5:Start", ":5:Start=23:59")]

    // A start that is no time.
    [InlineData(":1:Start", ":1:Start")]
    [InlineData(":1:Start", ":1:Start=8:00")]
    [InlineData(":1:Start", ":1:Start=24:00")]
    [InlineData(":1:Start", ":1:Start=08:00:00")]
    [InlineData(":1:Start", ":1:Start=eight")]

    // A block shorter than half of the preparation lead.
    [InlineData(":0:Start", LeadOf20Minutes + ":1:Start=06:09;:4:Repeats=06:09")]
    [InlineData(":4:Start", LeadOf20Minutes + ":4:Start=17:51")]
    [InlineData(":5:Start", LeadOf20Minutes + ":5:Start=21:51")]

    // A fifth block with news.
    [InlineData(":5:News", ":5:News=true")]
    [InlineData(":4:News", ":2:News=true")]

    // A show that is not configured, and a feed that is none.
    [InlineData(":1:Shows:0", ":1:Shows:0=other-show")]
    [InlineData(":0:Shows:1", ":0:Shows:1=SHOW-B")]
    [InlineData(":1:Shows:0", ":1:Shows:0=nippon-en")]
    [InlineData(":1:Shows:0", ":1:Shows:0=")]

    // A dated show.
    [InlineData(":1:Shows:0", ":1:Shows:0=radio-podcast-en")]

    // Neither shows nor a block to repeat.
    [InlineData(":1:Shows", ":1:Shows")]
    [InlineData(":4:Shows", ":4:Repeats")]
    [InlineData(":4:Shows", ":4:Repeats=")]

    // Both.
    [InlineData(":1:Shows", ":1:Repeats=06:00")]
    [InlineData(":4:Shows", ":4:Shows:0=show-a")]

    // A repeat in the first half.
    [InlineData(":1:Repeats", ":1:Shows;:1:Repeats=06:00")]

    // A block of the second half that is no repeat.
    [InlineData(":4:Repeats", ":4:Repeats;:4:Shows:0=show-a")]

    // A repeat that names no block of the first half.
    [InlineData(":4:Repeats", ":4:Repeats=08:01")]
    [InlineData(":4:Repeats", ":4:Repeats=14:00")]
    [InlineData(":4:Repeats", ":4:Repeats=8:00")]

    // Two repeats of one block.
    [InlineData(":4:Repeats", ":4:Repeats=06:00")]

    // Neither an empty text nor entries; a text; an empty text beside entries.
    [InlineData("", ":0;:1;:2;:3;:4;:5")]
    [InlineData("", ":0;:1;:2;:3;:4;:5;:=none")]
    [InlineData("", ":=none")]
    [InlineData("", ":=")]

    // The numbers of the lists.
    [InlineData(":00", ":00:Start=07:00")]
    [InlineData(":first", ":first:Start=07:00")]
    [InlineData(":2", ":2")]
    [InlineData(":0", ":0;:3;:4;:5")]
    [InlineData(":0:Shows:00", ":0:Shows:00=show-a")]
    [InlineData(":0:Shows:1", ":0:Shows:1;:0:Shows:2=show-b")]
    [InlineData(":0:Shows:1", ":0:Shows:1=show-a")]

    // The other fields.
    [InlineData(":1:Shows", ":1:Shows=show-b")]
    [InlineData(":1:Show", ":1:Show=show-b")]
    [InlineData(":1:News", ":1:News")]
    [InlineData(":1:News", ":1:News=yes")]
    [InlineData(":1:Pairs", ":1:Pairs")]
    [InlineData(":1:Pairs", ":1:Pairs=1")]
    public async Task Start_EachFault_Exits78AndNamesOnlyItsKeyAsync(string namedKey, string changes)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        Apply(values, changes);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Equal(TimetableKey + namedKey, Assert.Single(s_key.Matches(line)).Value);
        string text = line.Replace(TimetableKey + namedKey, string.Empty, StringComparison.Ordinal);
        Assert.All(
            changes.Split(';').Select(c => c.Split('=')).Where(c => c.Length == 2 && c[1].Length > 1),
            change => Assert.DoesNotContain(change[1], text, StringComparison.Ordinal));
    }

    /// <summary>When the on-air hours are not valid the line names their key and no key of the timetable, which cannot be checked against them.</summary>
    [Fact]
    public async Task Start_OnAirHoursNotValid_Exits78AndNamesNoKeyOfTheTimetableAsync()
    {
        // Arrange
        const string OnAirStartKey = "LabRadio:Programme:OnAirStart";
        Dictionary<string, string?> values = this.Valid();
        values.Remove(OnAirStartKey);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await DirectorTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(OnAirStartKey, line, StringComparison.Ordinal);
        Assert.DoesNotMatch(s_key, line);
    }

    /// <summary>Every field of the valid timetable is read, in the order of the list.</summary>
    [Fact]
    public void Populate_ValidTimetable_ReadsEachEntryInListOrder()
    {
        // Arrange
        TimetableSettings settings = new();

        // Act
        List<string> failures = settings.Populate(Configuration(this.Valid()));

        // Assert
        Assert.Empty(failures);
        Assert.Equal([new(6, 0), new(8, 0), new(10, 0), new(14, 0), new(16, 0), new(18, 0)], settings.Entries.Select(e => e.Start));
        Assert.Equal([true, true, false, true, true, false], settings.Entries.Select(e => e.News));
        Assert.Equal([true, false, true, false, true, false], settings.Entries.Select(e => e.Pairs));
        Assert.Equal([["show-a", "show-b"], ["show-a"], ["show-b"], [], [], []], settings.Entries.Select(e => e.Shows));
        Assert.Equal([null, null, null, new(6, 0), new(8, 0), new TimeOnly(10, 0)], settings.Entries.Select(e => e.Repeats));
    }

    /// <summary>A timetable just inside each limit is valid.</summary>
    /// <param name="changes">The changes to a valid timetable, as in the test of the faults.</param>
    [Theory]

    // A block of exactly half of the preparation lead: the first one, one between two others, the last one.
    [InlineData(LeadOf20Minutes + ":1:Start=06:10;:4:Repeats=06:10")]
    [InlineData(LeadOf20Minutes + ":4:Start=17:50")]
    [InlineData(LeadOf20Minutes + ":5:Start=21:50")]

    // The first half ends one minute before the middle of the on-air hours; the block at the middle is a repeat in the valid timetable.
    [InlineData(":2:Start=13:59;:3:Start=14:10;:5:Repeats=13:59")]

    // Blocks that no other one repeats, and one block for the whole day.
    [InlineData(":4;:5")]
    [InlineData(":1;:2;:3;:4;:5")]

    // The case of a field does not matter, as for every key.
    [InlineData(":1:Pairs;:1:PAIRS=false")]
    public void Populate_ValuesJustInsideTheLimits_AreValid(string changes)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        Apply(values, changes);

        // Act
        List<string> failures = new TimetableSettings().Populate(Configuration(values));

        // Assert
        Assert.Empty(failures);
    }

    /// <summary>More than ten blocks are read in the order of their numbers, not in that of their text.</summary>
    [Fact]
    public void Populate_TwelveBlocks_AreReadInTheOrderOfTheNumbers()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        for (int index = 0; index < 6; index++)
        {
            Apply(values, $":{index}:Shows;:{index}:Repeats;:{index}:News=false;:{index}:Start={6 + index:00}:00;:{index}:Shows:0=show-a");
            Apply(values, $":{index + 6}:Start={14 + index:00}:00;:{index + 6}:News=false;:{index + 6}:Pairs=false;:{index + 6}:Repeats={6 + index:00}:00");
        }

        TimetableSettings settings = new();

        // Act
        List<string> failures = settings.Populate(Configuration(values));

        // Assert
        Assert.Empty(failures);
        Assert.Equal([6, 7, 8, 9, 10, 11, 14, 15, 16, 17, 18, 19], settings.Entries.Select(e => e.Start.Hour));
    }

    /// <summary>A timetable that is set to an empty text is valid and has no entry.</summary>
    [Fact]
    public void Populate_EmptyText_IsValidWithNoEntry()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        Apply(values, ":0;:1;:2;:3;:4;:5;:=");
        TimetableSettings settings = new();

        // Act
        List<string> failures = settings.Populate(Configuration(values));

        // Assert
        Assert.Empty(failures);
        Assert.Empty(settings.Entries);
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static void Apply(Dictionary<string, string?> values, string changes)
    {
        foreach (string[] change in changes.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(c => c.Split('=', 2)))
        {
            string key = change[0] == ":" ? TimetableKey : change[0][0] == ':' ? TimetableKey + change[0] : change[0];
            if (change.Length == 2)
            {
                values[key] = change[1];
                continue;
            }

            foreach (string gone in values.Keys.Where(k => k == key || k.StartsWith(key + ":", StringComparison.Ordinal)).ToList())
            {
                values.Remove(gone);
            }
        }
    }

    /// <summary>
    /// A valid configuration with on-air hours from 06:00 to 22:00, two lasting shows and a timetable of six blocks: three with shows, and a
    /// repeat of each from the middle of the day on; four have news.
    /// </summary>
    private Dictionary<string, string?> Valid()
    {
        Dictionary<string, string?> values = DirectorTestHost.ValidConfig(this._stateRoot, s_speech);
        DirectorTestHost.AddShow(values, 3, DirectorTestHost.Show("show-a") with { Kind = ShowKind.Lasting, MaxItemAge = null });
        DirectorTestHost.AddShow(values, 4, DirectorTestHost.Show("show-b") with { Kind = ShowKind.Lasting, MaxItemAge = null });
        Apply(
            values,
            ":;"
            + ":0:Start=06:00;:0:News=true;:0:Pairs=true;:0:Shows:0=show-a;:0:Shows:1=show-b;"
            + ":1:Start=08:00;:1:News=true;:1:Pairs=false;:1:Shows:0=show-a;"
            + ":2:Start=10:00;:2:News=false;:2:Pairs=true;:2:Shows:0=show-b;"
            + ":3:Start=14:00;:3:News=true;:3:Pairs=false;:3:Repeats=06:00;"
            + ":4:Start=16:00;:4:News=true;:4:Pairs=true;:4:Repeats=08:00;"
            + ":5:Start=18:00;:5:News=false;:5:Pairs=false;:5:Repeats=10:00");
        return values;
    }
}
