// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Net;
using System.Text;
using System.Text.Json;
using A2A;
using LabRadio.Contracts;
using LabRadio.Shared.Personas;
using LabRadio.Speech.Host.Agent;
using LabRadio.Speech.Host.Tests.Support;
using LabRadio.Tests.Personas;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LabRadio.Speech.Host.Tests.Hosting;

/// <summary>HTTP tests of the speech host: token on every route, the agent card and the audio route.</summary>
public sealed class SpeechHostHttpTests : IDisposable
{
    private const string CardMark = "From the card: ";
    private const string SpeechFolder = "speech";
    private const string AudioFolder = "audio";
    private const string AudioPrefix = "/audio/";
    private const string UnknownAudioPath = "/audio/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Text = "Hello world.";
    private const string ServiceName = "labradio.speech";
    private const string TextPlain = "text/plain";
    private const string SendPath = "/speech/message:send";
    private const string CardPath = "/speech/.well-known/agent-card.json";

    private readonly SpeechHostFactory _factory = new();

    /// <inheritdoc/>
    public void Dispose() => this._factory.Dispose();

    /// <summary>The host has no data protection, whose start-up would write a key file into the home folder of the account.</summary>
    [Fact]
    public void Services_SpeechHost_HoldNoDataProtectionProvider()
    {
        // Arrange
        IServiceProvider services = this._factory.Services;

        // Act
        IDataProtectionProvider? provider = services.GetService<IDataProtectionProvider>();

        // Assert
        Assert.Null(provider);
    }

    /// <summary>The card and audio routes with a missing or a wrong token give 401.</summary>
    [Theory]
    [InlineData(CardPath, null)]
    [InlineData(CardPath, SpeechHostFactory.WrongToken)]
    [InlineData(UnknownAudioPath, null)]
    [InlineData(UnknownAudioPath, SpeechHostFactory.WrongToken)]
    public async Task Get_CardAndAudioRoutesWithoutToken_Gives401Async(string path, string? token)
    {
        // Arrange
        (HttpClient client, _) = this._factory.CreateTokenClient(token);
        using (client)
        {
            // Act
            using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);

            // Assert
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    /// <summary><c>speak</c> with a missing or a wrong token gives 401 and the agent does not run.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(SpeechHostFactory.WrongToken)]
    public async Task Speak_WithoutToken_Gives401AndAgentDoesNotRunAsync(string? token)
    {
        // Arrange
        (HttpClient client, SpeechHostFactory.StatusRecorder recorder) = this._factory.CreateTokenClient(token);
        using (client)
        {
            // Act
            Exception ex = await Assert.ThrowsAnyAsync<Exception>(() => SpeechCalls.SpeakAsync(SpeechCalls.CreateAgent(client), Text)).ConfigureAwait(true);

            // Assert
            Assert.True(SpeechCalls.IsRefused(ex), ex.ToString());
            Assert.Equal([HttpStatusCode.Unauthorized], recorder.Codes);
            Assert.Equal(0, this._factory.Synthesiser.Calls);
        }
    }

    /// <summary>With the token, <c>speak</c> runs the agent once (the control case of the 401 tests).</summary>
    [Fact]
    [Skill("speak", typeof(SpeechAgent))]
    public async Task Speak_WithToken_RunsTheAgentAsync()
    {
        // Arrange
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            // Act
            SpeechEnvelope reply = await SpeechCalls.SpeakAsync(SpeechCalls.CreateAgent(client), Text).ConfigureAwait(true);

            // Assert
            Assert.Null(reply.Error);
            Assert.Equal(("076ff2894f3798888cb5ab22d2f7b01dffdaa06f183fac1cad0fa104f5d94cb8", 1.2), (reply.Result?.Id, reply.Result?.Seconds ?? 0));
            Assert.Equal(1, this._factory.Synthesiser.Calls);
        }
    }

    /// <summary>Metadata that disagrees with the envelope, or that holds a lone surrogate, gives the typed error and no synthesis.</summary>
    /// <param name="op">The <c>op</c> of the metadata as JSON text; the A2A client cannot send a lone surrogate, so the body is written here.</param>
    [Theory]
    [InlineData("sing")]
    [InlineData("\\ud800")]
    public async Task Speak_MetadataNotThatOfTheEnvelope_GivesInvalidEnvelopeAsync(string op)
    {
        // Arrange
        string body = """{"message":{"role":"ROLE_USER","messageId":"m1","parts":[{"text":"{\"op\":\"speak\",\"version\":1,\"idempotency_key\":\"k\",\"payload\":{\"text\":\"Hello world.\"}}"}]},"metadata":{"op":"OP","version":1}}"""
            .Replace("OP", op, StringComparison.Ordinal);
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            using StringContent content = new(body, Encoding.UTF8, "application/json");

            // Act
            using HttpResponseMessage response = await client.PostAsync(new Uri(SendPath, UriKind.Relative), content, TestContext.Current.CancellationToken).ConfigureAwait(true);
            string json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using JsonDocument reply = JsonDocument.Parse(json);
            string text = reply.RootElement.GetProperty("message").GetProperty("parts")[0].GetProperty("text").GetString()!;
            Assert.True(SpeechEnvelopeCodec.TryParseReply(text, out SpeechEnvelope? envelope), text);
            Assert.Equal(SpeechEnvelope.Failure("k", SpeechErrorCode.InvalidEnvelope, "metadata"), envelope);
            Assert.Equal(0, this._factory.Synthesiser.Calls);
        }
    }

    /// <summary>The card holds the agent card fields of the speak contract, with the configured URL.</summary>
    [Fact]
    public async Task Get_Card_HoldsContractFieldsAsync()
    {
        // Arrange
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            // Act
            string json = await client.GetStringAsync(new Uri(CardPath, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);
            AgentCard card = JsonSerializer.Deserialize<AgentCard>(json, A2AJsonUtilities.DefaultOptions)!;

            // Assert
            Assert.Equal(ServiceName, card.Name);
            Assert.False(string.IsNullOrWhiteSpace(card.Description));
            Assert.Equal("0.1.0", card.Version);
            AgentInterface endpoint = Assert.Single(card.SupportedInterfaces);
            Assert.Equal(ProtocolBindingNames.HttpJson, endpoint.ProtocolBinding);
            Assert.Equal(SpeechHostFactory.PublicBaseUrl + "/speech", endpoint.Url);
            Assert.Equal("1.0", endpoint.ProtocolVersion);
            Assert.False(card.Capabilities.Streaming ?? false);
            AgentSkill skill = Assert.Single(card.Skills);
            Assert.Equal("speak", skill.Id);
            Assert.Equal("speak", skill.Name);
            Assert.Equal(["english", "tts"], skill.Tags!.Order(StringComparer.Ordinal));
            Assert.Equal([TextPlain], card.DefaultInputModes);
            Assert.Equal([TextPlain], card.DefaultOutputModes);
        }
    }

    /// <summary>The one skill on the card has the name of its operation as id and name, and the description of the persona card that holds the skill.</summary>
    [Fact]
    public async Task Get_CardWithChangedPersonaCards_HoldsTheirSkillTextAsync()
    {
        // Arrange
        PersonaCards cards = PersonaCards.FromFiles(PersonaCards.EmbeddedFiles()
            .Select(f => (f.Name, f.Text.Replace("\"description\": \"", "\"description\": \"" + CardMark, StringComparison.Ordinal))));
        using WebApplicationFactory<Program> host = this._factory.WithWebHostBuilder(web =>
            web.ConfigureTestServices(services => services.AddSingleton(cards)));
        using HttpClient client = host.CreateDefaultClient(new SpeechHostFactory.StatusRecorder(SpeechHostFactory.ControlToken));

        // Act
        string json = await client.GetStringAsync(new Uri(CardPath, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);
        AgentCard card = JsonSerializer.Deserialize<AgentCard>(json, A2AJsonUtilities.DefaultOptions)!;

        // Assert
        AgentSkill skill = Assert.Single(card.Skills);
        Assert.Equal(
            ("speak", "speak", cards.Cards.SelectMany(c => c.Skills).Single(s => s.Name == "speak").Description),
            (skill.Id, skill.Name, skill.Description));
        Assert.StartsWith(CardMark, skill.Description, StringComparison.Ordinal);
    }

    /// <summary>An id that is not 64 lower-case hexadecimal characters gives 400.</summary>
    [Theory]
    [InlineData("abc")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.wav")]
    [InlineData("..%2F..%2Fsecrets")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa%0A")]
    public async Task Get_AudioWithInvalidId_Gives400Async(string id)
    {
        // Arrange
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            // Act
            using HttpResponseMessage response = await client.GetAsync(new Uri(AudioPrefix + id, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    /// <summary>A valid id that is not stored gives 404.</summary>
    [Fact]
    public async Task Get_AudioNotStored_Gives404Async()
    {
        // Arrange
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            // Act
            using HttpResponseMessage response = await client.GetAsync(new Uri(AudioPrefix + new string('e', 64), UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);

            // Assert
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    /// <summary>A stored id gives 200 <c>audio/wav</c> with <c>Content-Length</c> equal to the stored file.</summary>
    [Fact]
    public async Task Get_StoredAudio_Gives200WavWithContentLengthAsync()
    {
        // Arrange
        (HttpClient client, _) = this._factory.CreateTokenClient(SpeechHostFactory.ControlToken);
        using (client)
        {
            SpeechEnvelope reply = await SpeechCalls.SpeakAsync(SpeechCalls.CreateAgent(client), Text).ConfigureAwait(true);
            string path = Path.Combine(this._factory.StateRoot, SpeechFolder, AudioFolder, reply.Result!.Id + ".wav");

            // Act
            using HttpResponseMessage response = await client.GetAsync(new Uri(AudioPrefix + reply.Result.Id, UriKind.Relative), TestContext.Current.CancellationToken).ConfigureAwait(true);
            byte[] body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

            // Assert
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("audio/wav", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(new FileInfo(path).Length, response.Content.Headers.ContentLength);
            Assert.Equal(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken).ConfigureAwait(true), body);
        }
    }

    /// <summary>The host exports telemetry under the agent name, as the director uses its own dotted name.</summary>
    [Fact]
    public void Start_Telemetry_ServiceNameIsAgentName()
    {
        // Arrange
        this._factory.CreateClient().Dispose();

        // Act
        OpenTelemetry.Resources.Resource resource = this._factory.Services.GetRequiredService<TracerProvider>().GetResource();

        // Assert
        Assert.Equal(ServiceName, resource.Attributes.Single(a => a.Key == "service.name").Value);
    }

    /// <summary>Part files left in the store are deleted when the host starts.</summary>
    [Fact]
    public async Task Start_PartFilesInStore_AreDeletedAsync()
    {
        // Arrange
        string audio = Directory.CreateDirectory(Path.Combine(this._factory.StateRoot, SpeechFolder, AudioFolder)).FullName;
        string part = Path.Combine(audio, new string('f', 64) + ".part");
        await File.WriteAllBytesAsync(part, [1, 2, 3], TestContext.Current.CancellationToken).ConfigureAwait(true);

        // Act
        this._factory.CreateClient().Dispose();

        // Assert
        Assert.False(File.Exists(part));
    }
}
