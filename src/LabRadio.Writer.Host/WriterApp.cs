// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using A2A;
using A2A.AspNetCore;
using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Shared.Personas;
using LabRadio.Writer.Host.Agent;
using LabRadio.Writer.Host.Configuration;
using LabRadio.Writer.Host.Model;
using LabRadio.Writer.Host.Replay;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace LabRadio.Writer.Host;

/// <summary>Registers and maps the writer host: settings, authentication, telemetry, the writer agent, its card and the health route.</summary>
internal static class WriterApp
{
    /// <summary>The telemetry service name of the writer host.</summary>
    private const string ServiceName = "labradio.writer";

    /// <summary>The name of the HTTP client of the model server.</summary>
    private const string ModelHttpClientName = "model-server";

    /// <summary>The log category of the ASP.NET Core request start and end lines.</summary>
    private const string HostingDiagnosticsCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    /// <summary>Registers every service of the writer host.</summary>
    /// <param name="builder">The web application builder.</param>
    /// <returns>The builder.</returns>
    public static WebApplicationBuilder AddWriter(this WebApplicationBuilder builder)
    {
        builder.AddLabRadioHostSettings();
        builder.AddWriterHostSettings();
        builder.AddLabRadioTelemetry(ServiceName);

        // The request start and end lines hold the full URL with its query, where a client may have put a token.
        builder.Logging.AddFilter(HostingDiagnosticsCategory, LogLevel.Warning);
        IServiceCollection services = builder.Services;

        // Loopback is bound by the shared host settings; the host also listens on each listed address, on the same port.
        services.AddOptions<KestrelServerOptions>()
            .Configure<IOptions<WriterHostSettings>, IOptions<HostSettings>>((kestrel, writer, host) =>
                BindAddressList.Listen(kestrel, writer.Value.BindAddresses, host.Value.Port));
        services.AddControlTokenAuthentication();
        services.TryAddSingleton(TimeProvider.System);

        // No timeout of its own: each call takes its configured limit on the time provider. No redirect: it would carry the title to an
        // address that is not configured.
        services.AddHttpClient(ModelHttpClientName, http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .AddTypedClient<ModelServerProbe>();
        services.AddSingleton(_ => PersonaCards.Load());
        services.AddSingleton(sp => WriterPrompt.ForRole(sp.GetRequiredService<IOptions<ModelSettings>>().Value.Role));
        services.AddSingleton(sp => UnigramEncoder.Load(sp.GetRequiredService<IOptions<ModelSettings>>().Value.TokenizerFile!, UnigramEncoder.Sha256));
        services.AddSingleton(sp => new ReplayCorpus(
            sp.GetRequiredService<IOptions<HostSettings>>().Value.StateRoot,
            sp.GetRequiredService<ILogger<ReplayCorpus>>()));

        // One instance: it holds the lock that lets one call at a time reach the model server.
        services.AddSingleton(sp => new WriterService(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(ModelHttpClientName),
            sp.GetRequiredService<IReadOnlyDictionary<string, WriterPrompt>>(),
            sp.GetRequiredService<IOptions<ModelSettings>>().Value.Role == ModelSettings.TranslatorRole ? sp.GetRequiredService<UnigramEncoder>() : null,
            sp.GetRequiredService<ReplayCorpus>(),
            sp.GetRequiredService<IOptions<ModelSettings>>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILoggerFactory>()));
        services.AddKeyedSingleton(WriteEnvelope.AgentName, (sp, _) =>
            new WriterAgent(sp.GetRequiredService<WriterService>(), sp.GetRequiredService<ILogger<WriterAgent>>()).AsBuilder().UseLabRadioTelemetry().Build());
        builder.AddA2AServer(WriteEnvelope.AgentName, options => options.ServerOptions = new A2AServerOptions { SupportsStreaming = false });
        return builder;
    }

    /// <summary>Checks the persona cards and the frozen prompts of the role and loads the tokenizer file that it needs, then adds authentication and maps the agent, its card and the health route, each under the control token.</summary>
    /// <param name="app">The application.</param>
    /// <returns>The application.</returns>
    /// <exception cref="StartupCheckException">A persona card is faulty, the callable skills are not the operations of the role, or an embedded prompt or the tokenizer file is not the pinned one.</exception>
    public static WebApplication MapWriter(this WebApplication app)
    {
        IReadOnlyDictionary<string, WriterPrompt> prompts = app.Services.GetRequiredService<IReadOnlyDictionary<string, WriterPrompt>>();
        PersonaCards cards = app.Services.GetRequiredService<PersonaCards>();
        PersonaHost host = app.Services.GetRequiredService<IOptions<ModelSettings>>().Value.Role == ModelSettings.TranslatorRole ? PersonaHost.Translator : PersonaHost.Writer;
        StartupCheckException.ThrowIfAny(cards.HostFailures(host, prompts.Keys));

        if (prompts.FirstOrDefault(prompt => prompt.Value.Failure is not null) is { Key: { } op, Value: { } changed })
        {
            throw new StartupCheckException($"The prompt of the operation {op}: {changed.Failure}");
        }

        // The service needs the tokenizer file, which is read here and not at the first request.
        _ = app.Services.GetRequiredService<WriterService>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapA2AHttpJson(WriteEnvelope.AgentName, WriteEnvelope.AgentPath).RequireAuthorization();
        app.MapWellKnownAgentCard(
            WriterCard.Create(app.Services.GetRequiredService<IOptions<WriterHostSettings>>().Value.PublicBaseUrl, cards.CallableSkills(host)),
            WriteEnvelope.AgentPath).RequireAuthorization();
        app.MapGet(WriterHealthReply.Route, async (ModelServerProbe probe, CancellationToken cancellationToken) =>
            Results.Json(new WriterHealthReply(await probe.CheckAsync(cancellationToken).ConfigureAwait(false)), RecordJson.Options)).RequireAuthorization();
        return app;
    }
}
