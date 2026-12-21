// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using LabRadio.Director.Host.Storage;
using LabRadio.Director.Host.Writer;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Support;

/// <summary>
/// Seeds a state root for a workstation replay run: invented items, with no third-party text in a fixture, in
/// the item store, and one replay record per item whose brief passes the gate, keyed as the <c>replay</c> writer client looks it up.
/// </summary>
internal static class ReplaySeed
{
    /// <summary>The invented items: key, title and the brief that restates it.</summary>
    private static readonly (string Key, string Title, string Brief)[] s_items =
    [
        ("seed-cranes", "Harbour cranes get a new coat of paint", "The cranes at the harbour are being painted again."),
        ("seed-library", "City library extends its weekend opening hours", "The city library will now stay open longer at weekends."),
        ("seed-ferry", "Ferry adds a late run on weekdays", "A later ferry will run on weekdays."),
    ];

    /// <summary>Writes the items to <c>source/mainichi-en/items.json</c> and their records to <c>replay/writer.jsonl</c>.</summary>
    /// <param name="stateRoot">The state root.</param>
    /// <param name="modelFile">The model file name of the replay key.</param>
    /// <param name="now">The fetch time of the items, so the feed's <c>MaxItemAge</c> keeps them.</param>
    /// <param name="cancellationToken">The caller's token.</param>
    /// <returns>The seeded items, newest first.</returns>
    public static async Task<IReadOnlyList<FeedItem>> SeedAsync(string stateRoot, string modelFile, DateTimeOffset now, CancellationToken cancellationToken)
    {
        StateRootPaths paths = new(stateRoot);
        WriterPrompt prompt = WriterPrompt.LoadEmbedded();
        FeedItem[] items = [.. s_items.Select((s, i) => new FeedItem(
            "https://feed.example/" + s.Key, DirectorTestHost.MainichiFeedId, DirectorTestHost.MainichiSourceName, s.Title, "An invented lead.", now.AddMinutes(-1 - i), now, "https://feed.example/" + s.Key))];
        await TestSettings.CreateItemStore(stateRoot, new FakeTimeProvider(now), NullLogger<ItemStore>.Instance).MergeAsync(DirectorTestHost.MainichiFeedId, items, cancellationToken).ConfigureAwait(false);
        ReplayCorpus corpus = new(paths, NullLogger<ReplayCorpus>.Instance);
        for (int i = 0; i < items.Length; i++)
        {
            string input = WriterInput.Build(items[i], prompt).UserMessage;
            ReplayRecord record = new(ReplayCorpus.Key(WriterPrompt.Sha256, input, modelFile), WriterPrompt.Sha256, input, s_items[i].Brief, null, "stop", modelFile, now);
            await corpus.AppendAsync(record, cancellationToken).ConfigureAwait(false);
        }

        return items;
    }

    /// <summary>Reads a required configuration value from its environment variable (<c>:</c> becomes <c>__</c>).</summary>
    /// <param name="key">The configuration key constant.</param>
    /// <returns>The value.</returns>
    public static string FromEnvironment(string key) =>
        Environment.GetEnvironmentVariable(key.Replace(":", "__", StringComparison.Ordinal)) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"The environment variable of {key} is not set.");
}
