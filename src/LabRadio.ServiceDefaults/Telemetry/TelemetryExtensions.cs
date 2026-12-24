// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Shared.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace LabRadio.ServiceDefaults.Telemetry;

/// <summary>Traces and logs over OTLP with a resource that carries only service and SDK attributes.</summary>
public static class TelemetryExtensions
{
    /// <summary>The framework and library activity sources every host exports.</summary>
    private static readonly string[] s_commonSources =
    [
        "Experimental.Microsoft.Agents.AI",
        "A2A",
        "A2A.AspNetCore",
        "Microsoft.AspNetCore",
        "System.Net.Http",
    ];

    /// <summary>
    /// Adds OpenTelemetry tracing and logging to OTLP. The resource is built from an empty builder plus the service
    /// name, so no host, process or OS detector runs and <c>OTEL_RESOURCE_ATTRIBUTES</c> cannot add attributes.
    /// The endpoint and headers come from <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> and <c>OTEL_EXPORTER_OTLP_HEADERS</c>.
    /// Start-up does not wait for the collector.
    /// </summary>
    /// <param name="builder">The host builder.</param>
    /// <param name="serviceName">The <c>service.name</c> resource value.</param>
    /// <param name="activitySources">The host's own activity source names, in addition to the common ones.</param>
    /// <returns>The builder.</returns>
    public static TBuilder AddLabRadioTelemetry<TBuilder>(this TBuilder builder, string serviceName, params string[] activitySources)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        string[] sources = [.. s_commonSources, .. activitySources];
        string? endpoint = builder.Configuration[HostSettings.OtlpEndpointKey];
        string? headers = builder.Configuration[HostSettings.OtlpHeadersKey];
        void ConfigureOtlp(OtlpExporterOptions options)
        {
            if (SettingParser.TryHttpOrHttpsUrl(endpoint, out Uri? uri))
            {
                options.Endpoint = uri;
            }

            if (!string.IsNullOrWhiteSpace(headers))
            {
                options.Headers = headers;
            }
        }

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.Clear().AddService(serviceName).AddTelemetrySdk())
            .WithTracing(tracing => tracing.AddSource(sources).AddOtlpExporter(ConfigureOtlp))
            .WithLogging(logging => logging.AddOtlpExporter(ConfigureOtlp), options => options.IncludeScopes = true);
        return builder;
    }
}
