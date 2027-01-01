// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;

namespace LabRadio.Tests.Playout;

/// <summary>A running order file in the form of the first bulletin build, with no pair entry, is read and aired unchanged.</summary>
public sealed class M1RunningOrderTests
{
    private const string LeadInFilePrefix = "lead-in-";

    private const string RunningOrderJson = """
        {"programme_id":"2026-12-15","start_at":"2026-12-15T07:00:00+00:00","hard_out_at":"2026-12-15T22:00:00+00:00","entries":[
        {"index":0,"unit":0,"kind":"ident","audio_key":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","seconds":3.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented ident.","credit":null,"ref_ids":[]},
        {"index":1,"unit":1,"kind":"date_line","audio_key":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","seconds":2.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented date line.","credit":null,"ref_ids":[]},
        {"index":2,"unit":1,"kind":"attribution","audio_key":"cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc","seconds":2.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented attribution.","credit":"Invented Source","ref_ids":[]},
        {"index":3,"unit":1,"kind":"news_item","audio_key":"dddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddddd","seconds":10.0,"gap_after":0.5,"gain_db":-6.0,"display_text":"An invented news item.","credit":"Invented Source","ref_ids":["https://news.example/articles/1"]},
        {"index":4,"unit":2,"kind":"sign_off","audio_key":"eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee","seconds":3.0,"gap_after":0.0,"gain_db":-6.0,"display_text":"An invented sign-off.","credit":null,"ref_ids":[]}]}
        """;

    /// <summary>
    /// The literal running order airs the lead-in, then each entry from <c>audio/&lt;audio_key&gt;.wav</c> with the volume 10^(−6/20),
    /// waits each gap, and writes one <c>ended</c> <c>played</c> record per entry with its kind and ref ids. The sign-off waits for the last
    /// minute before the hard out, so it has the lead-in again.
    /// </summary>
    [Fact]
    public async Task AirAsync_M1FormRunningOrder_AirsEveryEntryAsM1Async()
    {
        // Arrange
        using PlayoutRig rig = PlayoutRig.Create(PlayoutRig.StartAt);
        Directory.CreateDirectory(Path.Combine(rig.StateRoot, "running-orders"));
        await File.WriteAllTextAsync(Path.Combine(rig.StateRoot, "running-orders", "2026-12-15.json"), RunningOrderJson, TestContext.Current.CancellationToken);
        string[] keys = [.. "abcde".Select(c => new string(c, 64))];

        // Act
        IReadOnlyList<TimeSpan> waits = await rig.AirAsync("2026-12-15");

        // Assert
        IReadOnlyList<ScriptedPlay> plays = rig.Scripted.Plays;
        Assert.Equal(6, plays.Count);
        Assert.StartsWith(LeadInFilePrefix, Path.GetFileName(plays[0].Path), StringComparison.Ordinal);
        Assert.Equal(keys.Select(k => Path.Combine(rig.StateRoot, "audio", k + ".wav")), plays.Skip(1).Select(p => p.Path));
        Assert.Equal([3.0, 2.0, 2.0, 10.0, 3.0], plays.Skip(1).Select(p => p.Seconds));
        Assert.All(plays.Skip(1), p => Assert.Equal(0.5011872336272722, p.Volume, 12));
        Assert.Equal([TimeSpan.FromMilliseconds(700), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMilliseconds(700)], plays.Skip(1).Select(p => p.LeadIn));
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700), plays[1].StartedAt);
        Assert.Equal(PlayoutRig.StartAt + TimeSpan.FromMilliseconds(700 + 700 + 3000 + 500), plays[2].StartedAt);
        Assert.Equal(PlayoutRig.StartAt.AddHours(15).AddSeconds(-60), plays[5].StartedAt);
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(500), 4), waits.Take(4));
        IReadOnlyList<AsRunEntry> records = rig.Records("2026-12-15");
        Assert.Equal([0, 1, 2, 3, 4], records.Select(r => r.EntryIndex ?? -1));
        Assert.All(records, r => Assert.Equal((AsRunEvent.Ended, AsRunOutcome.Played), (r.Event, r.Outcome)));
        Assert.All(records, r => Assert.Null(r.Reason));
        Assert.Equal([EntryKind.Ident, EntryKind.DateLine, EntryKind.Attribution, EntryKind.NewsItem, EntryKind.SignOff], records.Select(r => r.Kind));
        Assert.Equal(["https://news.example/articles/1"], records[3].RefIds);
        Assert.All(records.Where(r => r.EntryIndex != 3), r => Assert.Empty(r.RefIds));
    }
}
