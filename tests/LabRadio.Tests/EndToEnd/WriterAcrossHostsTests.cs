// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.EndToEnd;

/// <summary>
/// A preparation over both hosts: the director with its workflow, the writer host on a loopback port and a fake model server behind it,
/// all in this process.
/// </summary>
public sealed class WriterAcrossHostsTests : IDisposable
{
    private const string HttpClientSource = "System.Net.Http";

    /// <summary>The random id of an agent in the name of its span.</summary>
    private static readonly Regex s_agentId = new("[0-9a-f]{32}", RegexOptions.CultureInvariant);

    private readonly SpanRecorder _spans = new();

    /// <inheritdoc/>
    public void Dispose() => this._spans.Dispose();

    /// <summary>
    /// The running order of a block is, but for its id, byte for byte the one that the director wrote for the same items and model replies
    /// while it still called the model server itself; that file is the fixture.
    /// </summary>
    [Fact]
    public async Task PrepareScheduledAsync_ItemsAndRepliesOfTheInProcessWriter_WritesTheSameRunningOrderAsync()
    {
        // Arrange
        using ProgrammeRig rig = await this.StartAsync(
            ModelStep.Reply("The hall opens."),
            ModelStep.Reply("Kawa opened 9 halls."),
            ModelStep.Reply("Docks open today.", reasoning: "I should restate it."),
            ModelStep.Reply("The parks are open."));
        await rig.StoreAsync(ProgrammeRig.Item("b", "Halls open"), ProgrammeRig.Item("c", "Docks open"), ProgrammeRig.Item("d", "Parks open"));

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        string expected = await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Fixtures", "running-orders", "in-process-writer.json"),
            TestContext.Current.CancellationToken);
        Assert.Equal(expected, await rig.OrderTextAsync());
    }

    /// <summary>The request that reaches the model server is the end of one chain of spans that starts at the preparation on the director.</summary>
    [Fact]
    public async Task RunAsync_OneItem_GivesOneTraceOverBothHostsAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-15.51";
        using ProgrammeRig rig = await this.StartAsync(ModelStep.Reply("The hall opens."));

        // Act
        await rig.RunAsync(ProgrammeId);
        Activity[] spans = await this.WaitForSpansAsync(ProgrammeId, rig.WriterHost.Model.BaseUrl);

        // Assert
        List<string> chain = [];
        for (Activity? span = ChatRequest(spans, rig.WriterHost.Model.BaseUrl); span is not null; span = spans.SingleOrDefault(s => s.SpanId == span.ParentSpanId))
        {
            chain.Insert(0, $"{span.Source.Name}: {s_agentId.Replace(span.DisplayName, "<id>")}");
        }

        Assert.Equal(
            [
                "labradio.director: prepare_programme",
                "Microsoft.Agents.AI.Workflows: workflow.session",
                "Microsoft.Agents.AI.Workflows: invoke_workflow labradio.programme",
                "Microsoft.Agents.AI.Workflows: executor.process news",
                "Experimental.Microsoft.Agents.AI: invoke_agent <id>",
                "A2A: A2AClient/SendMessage",
                "System.Net.Http: POST",
                "Microsoft.AspNetCore: Microsoft.AspNetCore.Hosting.HttpRequestIn",
                "A2A.AspNetCore: REST.SendMessage",
                "A2A: A2AServer.SendMessage",
                "Experimental.Microsoft.Agents.AI: invoke_agent labradio.writer(<id>)",
                "Experimental.Microsoft.Agents.AI: invoke_agent labradio.writer.model(<id>)",
                "Experimental.Microsoft.Agents.AI: chat test-model.gguf",
                "System.Net.Http: POST",
            ],
            chain);
    }

    /// <summary>
    /// The director requests the health route and the <c>write</c> route at the configured address of the writer host and nothing else
    /// there: not the agent card, and not the address that the card names.
    /// </summary>
    [Fact]
    public async Task RunAsync_OneItem_RequestsNoCardAndNoOtherAddressAsync()
    {
        // Arrange
        const string ProgrammeId = "2026-12-15.52";
        using ProgrammeRig rig = await this.StartAsync(ModelStep.Reply("The hall opens."));

        // Act
        await rig.RunAsync(ProgrammeId);
        Activity[] spans = await this.WaitForSpansAsync(ProgrammeId, rig.WriterHost.Model.BaseUrl);

        // Assert
        Uri[] requested = [.. spans.Where(s => s.Source.Name == HttpClientSource).Select(UrlOf)];
        Assert.Equal(
            [new Uri(rig.WriterHost.BaseUrl, "health"), new Uri(rig.WriterHost.BaseUrl, "writer/message:send")],
            requested.Where(url => url.Authority == rig.WriterHost.BaseUrl.Authority).Order(Comparer<Uri>.Create((x, y) => string.CompareOrdinal(x.AbsolutePath, y.AbsolutePath))));
        string[] known = [rig.WriterHost.BaseUrl.Authority, rig.WriterHost.Model.BaseUrl.Authority, rig.Speech.BaseUrl.Authority];
        Assert.All(requested, url => Assert.Contains(url.Authority, known));
    }

    /// <summary>A corpus that an earlier version of the director left in its state root is not read, written or deleted by a preparation.</summary>
    [Fact]
    public async Task PrepareScheduledAsync_CorpusOfTheInProcessWriterOnTheDirector_LeavesItUnchangedAsync()
    {
        // Arrange
        using ProgrammeRig rig = await this.StartAsync(ModelStep.Reply("The hall opens."));
        byte[] corpus = Encoding.UTF8.GetBytes("""{"key":"k","prompt_sha256":"p","input":"Title: Hall opens","response":"An old text.","reasoning":null,"finish_reason":"stop","model_file":"test-model.gguf","at":"2026-12-14T06:45:00+00:00"}""" + "\n{\"key\":");
        string path = Path.Combine(rig.Host.StateRoot, "replay", "writer.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, corpus, TestContext.Current.CancellationToken);

        // Act
        await rig.PrepareScheduledAsync();

        // Assert
        Assert.Equal(corpus, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal([path], Directory.EnumerateFiles(Path.GetDirectoryName(path)!));
        Assert.Single(await File.ReadAllLinesAsync(rig.WriterHost.CorpusPath, TestContext.Current.CancellationToken));
        Assert.Contains("The hall opens.", await rig.OrderTextAsync(), StringComparison.Ordinal);
    }

    /// <summary>The URL of the request of an HTTP client span.</summary>
    private static Uri UrlOf(Activity span) => new((string)span.GetTagItem("url.full")!);

    /// <summary>The span of the one chat request to the model server; null while it has not ended.</summary>
    private static Activity? ChatRequest(Activity[] spans, Uri modelServer) =>
        spans.SingleOrDefault(s => s.Source.Name == HttpClientSource && s.DisplayName == "POST" && UrlOf(s).Authority == modelServer.Authority);

    /// <summary>Starts both hosts with one news item and the content of the other segments.</summary>
    private async Task<ProgrammeRig> StartAsync(params ModelStep[] replies)
    {
        ProgrammeRig rig = await ProgrammeRig.StartAsync(
            DirectorTestHost.AddDayBlock,
            builder => builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(this._spans)),
            writerHost: await WriterHostRig.StartAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await rig.SeedEverySegmentAsync().ConfigureAwait(false);
        rig.WriterHost.Model.Script(replies);
        return rig;
    }

    /// <summary>Waits until the span of the preparation and that of the chat request have ended, and gives the spans of that trace.</summary>
    private async Task<Activity[]> WaitForSpansAsync(string programmeId, Uri modelServer)
    {
        Activity[] spans = [];
        await Eventually.HoldsAsync(() =>
        {
            spans = this._spans.OfPreparation(programmeId);
            return ChatRequest(spans, modelServer) is not null;
        }).ConfigureAwait(false);
        return spans;
    }
}
