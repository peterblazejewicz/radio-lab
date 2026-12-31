// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>
/// A running order file in the form of the second build, with a pairs unit and no link or episode entry, is read and aired
/// unchanged; a file with an entry kind that the build does not know is unreadable and airs nothing.
/// </summary>
public sealed class M2RunningOrderTests
{
    private const string ProgrammeId = "2026-12-15";
    private const string LeadInFilePrefix = "lead-in-";
    private const string NewsItemKind = "\"kind\":\"news_item\"";
    private const string UnknownKind = "\"kind\":\"interlude\"";

    private const string RunningOrderJson = """
        {"programme_id":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","hard_out_at":"2026-12-15T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented ident.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"date_line","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":2.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented date line.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"attribution","audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":2.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented attribution.","credit":"Invented Source","ref_ids":[]},
        {"index":3,"unit":1,"kind":"news_item","audio_key":"dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd","seconds":10.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented news item.","credit":"Invented Source","ref_ids":["https://news.example/articles/1"]},
        {"index":4,"unit":2,"kind":"pair_japanese","audio_key":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","seconds":2.0,"gap_after":3.0,"gain_db":-9.0,"display_text":"An invented Japanese sentence.","credit":"Invented pair credit","ref_ids":["9000001"]},
        {"index":5,"unit":2,"kind":"pair_english","audio_key":"ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff","seconds":2.0,"gap_after":0.5,"gain_db":-3.0,"display_text":"An invented English sentence.","credit":"Invented pair credit","ref_ids":["9000001"]},
        {"index":6,"unit":3,"kind":"sign_off","audio_key":"1111111111111111111111111111111111111111111111111111111111111111","seconds":3.0,"gap_after":0.0,"gain_db":-6.0,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}
        """;

    /// <summary>
    /// The literal running order airs the lead-in, then each entry from <c>audio/&lt;audio_key&gt;.wav</c> with its gain as the volume,
    /// waits each gap (3 s after the Japanese clip), and writes one <c>ended</c> <c>played</c> record per entry with its kind and
    /// ref ids. The sign-off waits for the last minute before the hard out, so it has the lead-in again.
    /// </summary>
    [Fact]
    public async Task AirAsync_M2FormRunningOrder_AirsEveryEntryAsM2Async()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await WriteAsync(rig, RunningOrderJson);
        string[] keys = [.. "abcdef1".Select(c => new string(c, 64))];

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync(ProgrammeId);

        // Assert
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.Equal(8, plays.Count);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[0].Path), StringComparison.Ordinal);
        Assert.Equal(keys.Select(k => Path.Combine(rig.StateRoot, "audio", k + ".wav")), plays.Skip(1).Select(p => p.Path));
        Assert.Equal([3.0, 2.0, 2.0, 10.0, 2.0, 2.0, 3.0], plays.Skip(1).Select(p => p.Seconds));
        Assert.Equal([0.5011872336272722, 0.5011872336272722, 0.5011872336272722, 0.5011872336272722, 0.35481338923357547, 0.7079457843841379, 0.5011872336272722], plays.Skip(1).Select(p => p.Volume));
        Assert.Equal(
            [TimeSpan.FromMilliseconds(700), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMilliseconds(700), TimeSpan.FromMilliseconds(700)],
            plays.Skip(1).Select(p => p.LeadIn));
        Assert.Equal([TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(3), TimeSpan.FromMilliseconds(500)], waits.Take(6));
        IReadOnlyList<AsRunEntry> records = rig.Records(ProgrammeId);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], records.Select(r => r.EntryIndex ?? -1));
        Assert.All(records, r => Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Played), (r.Event, r.Outcome)));
        Assert.All(records, r => Assert.Null(r.Reason));
        Assert.Equal(
            [EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.PairJapanese, EntryKind.PairEnglish, EntryKind.SignOff],
            records.Select(r => r.Kind));
        Assert.Equal(["https://news.example/articles/1"], records[3].RefIds);
        Assert.Equal(["9000001"], records[4].RefIds);
        Assert.Equal(["9000001"], records[5].RefIds);
        Assert.All(records.Where(r => r.EntryIndex is 0 or 1 or 2 or 6), r => Assert.Empty(r.RefIds));
    }

    /// <summary>
    /// A running order with an entry kind that the build does not know is unreadable: nothing airs, and one programme-level
    /// <c>running_order_unreadable</c> record ends the programme.
    /// </summary>
    [Fact]
    public async Task AirAsync_RunningOrderWithUnknownEntryKind_RecordsProgrammeUnreadableAndPlaysNothingAsync()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        await WriteAsync(rig, RunningOrderJson.Replace(NewsItemKind, UnknownKind, StringComparison.Ordinal));

        // Act
        await rig.AirAsync(ProgrammeId);

        // Assert
        Assert.Empty(rig.Scripted.Plays);
        AsRunEntry record = Assert.Single(rig.Records(ProgrammeId));
        Assert.Equal(
            (EntryKind.Programme, null, AsRunOutcome.Skipped, AsRunReason.RunningOrderUnreadable, PlayoutRig.StartAt),
            (record.Kind, record.EntryIndex, record.Outcome, record.Reason, record.ScheduledAt));
        Assert.Contains(ProgrammeId, rig.Index.TerminalProgrammes().Keys);
    }

    private static async Task WriteAsync(PlayoutRig rig, string json)
    {
        Directory.CreateDirectory(Path.Combine(rig.StateRoot, "running-orders"));
        await File.WriteAllTextAsync(Path.Combine(rig.StateRoot, "running-orders", ProgrammeId + ".json"), json, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }
}
