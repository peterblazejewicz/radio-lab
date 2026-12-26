// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for control token authentication.</summary>
public sealed class ControlTokenAuthenticationTests
{
    private const string ProtectedPath = "/protected";
    private const string OpenPath = "/open";
    private const string ValidToken = "unit-test-control-token-0123456789-abcdef";

    /// <summary>Missing or wrong token gives 401 before the endpoint runs.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Bearer unit-test-wrong-token-0123456789-abcdefgh")]
    [InlineData("Bearer ")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer unit-test-control-token-0123456789-abcde")]
    [InlineData("Bearerunit-test-control-token-0123456789-abcdef")]
    public async Task Protected_MissingOrWrongToken_Returns401BeforeEndpointRunsAsync(string? authorization)
    {
        // Arrange
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        // Act
        using HttpResponseMessage response = await harness.SendAsync(ProtectedPath, authorization);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, harness.EndpointRuns);
    }

    /// <summary>Correct token reaches the endpoint.</summary>
    [Fact]
    public async Task Protected_CorrectToken_ReachesEndpointAsync()
    {
        // Arrange
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        // Act
        using HttpResponseMessage response = await harness.SendAsync(ProtectedPath, "Bearer " + ValidToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, harness.EndpointRuns);
    }

    /// <summary>Route mapped without a policy is refused by the fallback policy.</summary>
    [Fact]
    public async Task Open_RouteMappedWithoutPolicy_IsRefusedByFallbackPolicyAsync()
    {
        // Arrange
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        // Act
        using HttpResponseMessage refused = await harness.SendAsync(OpenPath, null);
        using HttpResponseMessage accepted = await harness.SendAsync(OpenPath, "Bearer " + ValidToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(1, harness.EndpointRuns);
    }

    /// <summary>Server without a configured token refuses every request.</summary>
    [Fact]
    public async Task Protected_ServerWithoutConfiguredToken_RefusesEveryRequestAsync()
    {
        // Arrange
        using Harness harness = await Harness.StartAsync(configuredToken: null).ConfigureAwait(true);

        // Act
        using HttpResponseMessage response = await harness.SendAsync(ProtectedPath, "Bearer anything");

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, harness.EndpointRuns);
    }

    /// <summary>Log holds the credential name and presence never the value.</summary>
    [Fact]
    public async Task Log_Requests_HoldsCredentialNameAndPresenceNeverValueAsync()
    {
        // Arrange
        const string Wrong = "unit-test-wrong-token-0123456789-abcdefgh";
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        // Act
        (await harness.SendAsync(ProtectedPath, null)).Dispose();
        (await harness.SendAsync(ProtectedPath, "Bearer " + Wrong)).Dispose();
        (await harness.SendAsync(ProtectedPath, "Bearer " + ValidToken)).Dispose();

        string log = string.Join('\n', harness.Logs.Messages);

        // Assert
        Assert.Contains("ControlToken missing", log);
        Assert.Contains("ControlToken present", log);
        Assert.DoesNotContain(ValidToken, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Wrong, log, StringComparison.Ordinal);
    }

    /// <summary>The scheme brings no data protection, whose start-up would write a key file into the home folder of the account.</summary>
    [Fact]
    public async Task Services_ControlTokenOnly_HoldNoDataProtectionProviderAsync()
    {
        // Arrange
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        // Act
        IDataProtectionProvider? provider = harness.Services.GetService<IDataProtectionProvider>();

        // Assert
        Assert.Null(provider);
    }

    private sealed class Harness : IDisposable
    {
        private readonly WebApplication _app;
        private int _endpointRuns;

        private Harness(WebApplication app, ListLoggerProvider logs)
        {
            this._app = app;
            this.Logs = logs;
        }

        public ListLoggerProvider Logs { get; }

        public IServiceProvider Services => this._app.Services;

        public int EndpointRuns => Volatile.Read(ref this._endpointRuns);

        /// <summary>Start.</summary>
        public static async Task<Harness> StartAsync(string? configuredToken = ValidToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Configuration.Sources.Clear();
            if (configuredToken is not null)
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [HostSettings.ControlTokenKey] = configuredToken });
            }

            ListLoggerProvider logs = new();
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Logging.AddProvider(logs);
            builder.Services.AddControlTokenAuthentication();

            WebApplication app = builder.Build();
            Harness harness = new(app, logs);
            app.MapGet(ProtectedPath, () => { Interlocked.Increment(ref harness._endpointRuns); return "ok"; }).RequireAuthorization();
            app.MapGet(OpenPath, () => { Interlocked.Increment(ref harness._endpointRuns); return "ok"; });
            await app.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);
            return harness;
        }

        /// <summary>Send.</summary>
        public Task<HttpResponseMessage> SendAsync(string path, string? authorization)
        {
            HttpClient client = this._app.GetTestClient();
            using HttpRequestMessage request = new(HttpMethod.Get, path);
            if (authorization is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            return client.SendAsync(request, TestContext.Current.CancellationToken);
        }

        public void Dispose() => ((IDisposable)this._app).Dispose();
    }
}
