// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.Tests.Support;
using Microsoft.AspNetCore.TestHost;

namespace LabRadio.Tests.ServiceDefaults;

/// <summary>Tests for control token authentication.</summary>
public sealed class ControlTokenAuthenticationTests
{
    private const string ValidToken = "unit-test-control-token-0123456789-abcdef";

    /// <summary>Missing or wrong token gives 401 before the endpoint runs.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Bearer unit-test-wrong-token-0123456789-abcdefgh")]
    [InlineData("Bearer ")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer unit-test-control-token-0123456789-abcde")]
    public async Task Missing_or_wrong_token_gives_401_before_the_endpoint_runsAsync(string? authorization)
    {
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        using HttpResponseMessage response = await harness.SendAsync("/protected", authorization);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, harness.EndpointRuns);
    }

    /// <summary>Correct token reaches the endpoint.</summary>
    [Fact]
    public async Task Correct_token_reaches_the_endpointAsync()
    {
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        using HttpResponseMessage response = await harness.SendAsync("/protected", "Bearer " + ValidToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, harness.EndpointRuns);
    }

    /// <summary>Route mapped without a policy is refused by the fallback policy.</summary>
    [Fact]
    public async Task Route_mapped_without_a_policy_is_refused_by_the_fallback_policyAsync()
    {
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        using HttpResponseMessage refused = await harness.SendAsync("/open", null);
        using HttpResponseMessage accepted = await harness.SendAsync("/open", "Bearer " + ValidToken);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(1, harness.EndpointRuns);
    }

    /// <summary>Server without a configured token refuses every request.</summary>
    [Fact]
    public async Task Server_without_a_configured_token_refuses_every_requestAsync()
    {
        using Harness harness = await Harness.StartAsync(configuredToken: null).ConfigureAwait(true);

        using HttpResponseMessage response = await harness.SendAsync("/protected", "Bearer anything");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, harness.EndpointRuns);
    }

    /// <summary>Log holds the credential name and presence never the value.</summary>
    [Fact]
    public async Task Log_holds_the_credential_name_and_presence_never_the_valueAsync()
    {
        const string Wrong = "unit-test-wrong-token-0123456789-abcdefgh";
        using Harness harness = await Harness.StartAsync().ConfigureAwait(true);

        (await harness.SendAsync("/protected", null)).Dispose();
        (await harness.SendAsync("/protected", "Bearer " + Wrong)).Dispose();
        (await harness.SendAsync("/protected", "Bearer " + ValidToken)).Dispose();

        string log = string.Join('\n', harness.Logs.Messages);
        Assert.Contains("ControlToken missing", log);
        Assert.Contains("ControlToken present", log);
        Assert.DoesNotContain(ValidToken, log, StringComparison.Ordinal);
        Assert.DoesNotContain(Wrong, log, StringComparison.Ordinal);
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

        public int EndpointRuns => Volatile.Read(ref this._endpointRuns);

        /// <summary>Start.</summary>
        public static async Task<Harness> StartAsync(string? configuredToken = ValidToken)
        {
            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Configuration.Sources.Clear();
            if (configuredToken is not null)
            {
                builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["LabRadio:ControlToken"] = configuredToken });
            }

            ListLoggerProvider logs = new();
            builder.Logging.ClearProviders();
            builder.Logging.SetMinimumLevel(LogLevel.Trace);
            builder.Logging.AddProvider(logs);
            builder.Services.AddControlTokenAuthentication();

            WebApplication app = builder.Build();
            Harness harness = new(app, logs);
            app.MapGet("/protected", () => { Interlocked.Increment(ref harness._endpointRuns); return "ok"; }).RequireAuthorization();
            app.MapGet("/open", () => { Interlocked.Increment(ref harness._endpointRuns); return "ok"; });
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
