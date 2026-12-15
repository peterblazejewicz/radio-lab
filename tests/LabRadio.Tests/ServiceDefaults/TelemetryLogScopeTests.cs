// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Tests.Support;
using OpenTelemetry.Logs;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests that exported logs carry the attributes of their logger scope (FR-040; research.md R27).</summary>
public sealed class TelemetryLogScopeTests : IDisposable
{
    private const string ProgrammeIdAttribute = "programme_id";
    private const string Message = "inside the programme scope";
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-log-scope-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>A log written inside a scope with <c>programme_id</c> exports the scope attribute.</summary>
    [Fact]
    public async Task Log_InsideProgrammeScope_ExportsScopeAttributeAsync()
    {
        // Arrange
        List<LogRecord> exported = [];
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(HostTestConfig.Valid(this._stateRoot));
        builder.AddLabRadioTelemetry("labradio.test");
        builder.Services.ConfigureOpenTelemetryLoggerProvider(logging => logging.AddInMemoryExporter(exported));
        await using WebApplication app = builder.Build();
        ILogger logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(TelemetryLogScopeTests));

        // Act
        using (logger.BeginScope(new Dictionary<string, object> { [ProgrammeIdAttribute] = "2026-12-15" }))
        {
            logger.LogInformation(Message);
        }

        // Assert
        LogRecord record = Assert.Single(exported, r => r.FormattedMessage == Message || r.Body == Message);
        List<KeyValuePair<string, object?>> scope = [];
        record.ForEachScope(
            (s, list) =>
            {
                foreach (KeyValuePair<string, object?> item in s)
                {
                    list.Add(item);
                }
            },
            scope);
        Assert.Contains(new KeyValuePair<string, object?>(ProgrammeIdAttribute, "2026-12-15"), scope);
    }
}
