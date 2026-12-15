// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Director.Host.Source;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Workflow;

/// <summary>
/// <c>Select</c> (FR-007, research.md R16): writes the programme window to the shared scope, then sends the stored items newest first,
/// at most <see cref="MaxItems"/>. Every exception sends an empty list.
/// </summary>
internal sealed class SelectExecutor : Executor<PrepareProgramme, SelectedItems>
{
    /// <summary>The most items sent to the news executor (policy value).</summary>
    public const int MaxItems = 8;

    private readonly ItemStore _store;
    private readonly ILogger<SelectExecutor> _logger;

    /// <summary>Initializes a new instance of the <see cref="SelectExecutor"/> class.</summary>
    /// <param name="id">The executor id.</param>
    /// <param name="store">The item store.</param>
    /// <param name="logger">The logger.</param>
    public SelectExecutor(string id, ItemStore store, ILogger<SelectExecutor> logger)
        : base(id)
    {
        this._store = store;
        this._logger = logger;
    }

    /// <inheritdoc/>
    public override async ValueTask<SelectedItems> HandleAsync(PrepareProgramme message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);
        await context.QueueStateUpdateAsync(ProgrammeWindow.StateKey, message, ProgrammeWindow.ScopeName, cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlyList<FeedItem> items = await this._store.LatestItemsAsync(MainichiFeed.FeedId, cancellationToken).ConfigureAwait(false);
            return new SelectedItems([.. items.OrderByDescending(i => i.PublishedAt ?? i.FetchedAt).Take(MaxItems)]);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            this._logger.LogWarning("Select failed ({Failure}); sending an empty list.", ex.GetType().Name);
            return new SelectedItems([]);
        }
    }
}
