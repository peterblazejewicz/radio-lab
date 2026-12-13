// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Text.Json;
using A2A;
using LabRadio.Contracts;
using LabRadio.Speech.Host.Tests.Support;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>HTTP tests of the speech host: token on every route, the agent card and the audio route.</summary>
public sealed class SpeechHostHttpTests : IDisposable
{
    private const string CardPath = "/speech/.well-known/agent-card.json";

    private readonly SpeechHostFactory _factory = new();

    /// <inheritdoc/>
    public void Dispose() => this._factory.Dispose();

    /// <summary>The card and audio routes with a missing or a wrong token give 401 (4 of the 6 cases of SC-004).</summary>
    [Theory]
    [InlineData(CardPath, null)]
    [InlineData(CardPath, SpeechHostFactory.WrongToken)]
    [InlineData("/audio/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", null)]
    [InlineData("/audio/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", SpeechHostFactory.WrongToken)]
    public async Task Card_and_audio_routes_without_the_token_give_401Async(string path, string? token)
    {
        (HttpClient client, _) = this._factory.CreateTokenClient(token);
        using (client)
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    /// <summary><c>speak</c> with a missing or a wrong token gives 401 and the agent does not run (2 of the 6 cases of SC-004).</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(SpeechHostFactory.WrongToken)]
    public async Task Speak_without_the_token_gives_401_and_the_agent_does_not_runAsync(string? token)
    {
        (HttpClient client, SpeechHostFactory.StatusRecorder recorder) = this._factory.CreateTokenClient(token);
        using (client)
        {
            Exception ex = await Assert.ThrowsAnyAsync<Exception>(() => SpeechCalls.SpeakAsync(SpeechCalls.CreateAgent(client), "Hello world.")).ConfigureAwait(true);

            Assert.True(SpeechCalls.IsRefused(ex), ex.ToString());
            Assert.Equal([HttpStatusCode.Unauthorized], recorder.Codes);
            Assert.Equal(0, this._factory.Synthesiser.Calls);
        }
    }

    /// <summary>With the token, <c>speak</c> runs the agent once (the control case of the 401 tests).</summary>
    [Fact]
    public async Task Speak_with_the_token_runs_the_agentAsync()
    {
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            SpeechEnvelope reply = await SpeechCalls.SpeakAsync(SpeechCalls.CreateAgent(client), "Hello world.").ConfigureAwait(true);

            Assert.Null(reply.Error);
            Assert.Equal(1, this._factory.Synthesiser.Calls);
        }
    }

    /// <summary>The card holds the fields of contracts/a2a-speak.md "Agent card", with the configured URL.</summary>
    [Fact]
    public async Task Card_holds_the_contract_fieldsAsync()
    {
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            string json = await client.GetStringAsync(new Uri(CardPath, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);
            AgentCard card = JsonSerializer.Deserialize<AgentCard>(json, A2AJsonUtilities.DefaultOptions)!;

            Assert.Equal("labradio.speech", card.Name);
            Assert.False(string.IsNullOrWhiteSpace(card.Description));
            Assert.False(string.IsNullOrWhiteSpace(card.Version));
            AgentInterface endpoint = Assert.Single(card.SupportedInterfaces);
            Assert.Equal(ProtocolBindingNames.HttpJson, endpoint.ProtocolBinding);
            Assert.Equal(SpeechHostFactory.PublicBaseUrl + "/speech", endpoint.Url);
            Assert.False(card.Capabilities.Streaming ?? false);
            AgentSkill skill = Assert.Single(card.Skills);
            Assert.Equal("speak", skill.Id);
            Assert.Equal(["english", "tts"], skill.Tags!.Order(StringComparer.Ordinal));
            Assert.Equal(["text/plain"], card.DefaultInputModes);
            Assert.Equal(["text/plain"], card.DefaultOutputModes);
        }
    }

    /// <summary>An id that is not 64 lower-case hexadecimal characters gives 400.</summary>
    [Theory]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.wav")]
    [InlineData("..%2F..%2Fsecrets")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa%0A")]
    public async Task Audio_with_an_invalid_id_gives_400Async(string id)
    {
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri("/audio/" + id, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    /// <summary>A valid id that is not stored gives 404.</summary>
    [Fact]
    public async Task Audio_not_stored_gives_404Async()
    {
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            using HttpResponseMessage response = await client.GetAsync(new Uri("/audio/" + new string('e', 64), UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    /// <summary>A stored id gives 200 <c>audio/wav</c> with <c>Content-Length</c> equal to the stored file.</summary>
    [Fact]
    public async Task Stored_audio_gives_200_wav_with_content_lengthAsync()
    {
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            SpeechEnvelope reply = await SpeechCalls.SpeakAsync(SpeechCalls.CreateAgent(client), "Hello world.").ConfigureAwait(true);
            string path = Path.Combine(this._factory.StateRoot, "speech", "audio", reply.Result!.Id + ".wav");

            using HttpResponseMessage response = await client.GetAsync(new Uri("/audio/" + reply.Result.Id, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);
            byte[] body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("audio/wav", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(new FileInfo(path).Length, response.Content.Headers.ContentLength);
            Assert.Equal(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken).ConfigureAwait(true), body);
        }
    }

    /// <summary>The host exports telemetry under the agent name, as the director uses its own dotted name.</summary>
    [Fact]
    public void Telemetry_service_name_is_the_agent_name()
    {
        this._factory.CreateClient().Dispose();

        OpenTelemetry.Resources.Resource resource = this._factory.Services.GetRequiredService<TracerProvider>().GetResource();

        Assert.Equal("labradio.speech", resource.Attributes.Single(a => a.Key == "service.name").Value);
    }

    /// <summary>Part files left in the store are deleted when the host starts.</summary>
    [Fact]
    public async Task Part_files_are_deleted_when_the_host_startsAsync()
    {
        string audio = Directory.CreateDirectory(Path.Combine(this._factory.StateRoot, "speech", "audio")).FullName;
        string part = Path.Combine(audio, new string('f', 64) + ".part");
        await File.WriteAllBytesAsync(part, [1, 2, 3], TestContext.Current.CancellationToken).ConfigureAwait(true);

        this._factory.CreateClient().Dispose();

        Assert.False(File.Exists(part));
    }
}
