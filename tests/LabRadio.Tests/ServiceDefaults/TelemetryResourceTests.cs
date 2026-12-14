// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Tests.Support;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for telemetry resource.</summary>
[Collection(nameof(EnvironmentSerial))]
public sealed class TelemetryResourceTests : IDisposable
{
    private const string ResourceAttributesKey = "OTEL_RESOURCE_ATTRIBUTES";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-telemetry-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>Exported resource holds only service and sdk keys even when the environment sets others.</summary>
    [Fact]
    public async Task Resource_EnvironmentSetsOtherKeys_ExportsOnlyServiceAndSdkKeysAsync()
    {
        // Arrange
        string? before = Environment.GetEnvironmentVariable(ResourceAttributesKey);
        Environment.SetEnvironmentVariable(ResourceAttributesKey, "host.name=lab-host-x,process.owner=someone");
        try
        {
            List<Activity> exported = [];
            WebApplicationBuilder builder = HostTestConfig.CreateBuilder(HostTestConfig.Valid(this._stateRoot));
            builder.AddLabRadioTelemetry("labradio.test", "labradio.test");
            builder.Services.ConfigureOpenTelemetryTracerProvider(t => t.AddInMemoryExporter(exported));
            using WebApplication app = builder.Build();

            // Act
            await app.StartAsync(TestContext.Current.CancellationToken);

            using ActivitySource source = new("labradio.test");
            Activity? activity = source.StartActivity("probe");
            activity?.Dispose();
            bool flushed = app.Services.GetRequiredService<TracerProvider>().ForceFlush(5000);

            // Assert
            Assert.NotNull(activity);
            Assert.True(flushed);
            Assert.Single(exported);

            AssertOnlyAllowedKeys(app.Services.GetRequiredService<TracerProvider>().GetResource());
            AssertOnlyAllowedKeys(app.Services.GetRequiredService<LoggerProvider>().GetResource());
            Assert.Equal("labradio.test", app.Services.GetRequiredService<TracerProvider>().GetResource().Attributes.Single(a => a.Key == "service.name").Value);
            await app.StopAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ResourceAttributesKey, before);
        }
    }

    /// <summary>Start up does not block on an unreachable endpoint.</summary>
    [Fact]
    public async Task Start_UnreachableEndpoint_DoesNotBlockAsync()
    {
        // Arrange
        Dictionary<string, string?> values = HostTestConfig.Valid(this._stateRoot);
        values[HostSettings.OtlpEndpointKey] = "http://127.0.0.1:1";
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.AddLabRadioTelemetry("labradio.test");
        using WebApplication app = builder.Build();

        // Act
        Stopwatch watch = Stopwatch.StartNew();
        await app.StartAsync(TestContext.Current.CancellationToken);
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("probe").LogInformation("probe");
        watch.Stop();

        // Assert
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"start-up took {watch.Elapsed}");
        await app.StopAsync(TestContext.Current.CancellationToken);
    }

    private static void AssertOnlyAllowedKeys(OpenTelemetry.Resources.Resource resource)
    {
        string[] keys = [.. resource.Attributes.Select(a => a.Key)];
        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.True(k.StartsWith("service.", StringComparison.Ordinal) || k.StartsWith("telemetry.sdk.", StringComparison.Ordinal), $"unexpected resource key {k}"));
    }
}

/// <summary>Tests for environment serial.</summary>
[CollectionDefinition(nameof(EnvironmentSerial), DisableParallelization = true)]
public sealed class EnvironmentSerial;
