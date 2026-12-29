// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using LabRadio.Tests.Support;
using LabRadio.Writer.Host.Configuration;
using Microsoft.Extensions.Options;

namespace LabRadio.Tests.WriterHost;

/// <summary>Tests for the settings of the writer host.</summary>
public sealed class WriterHostSettingsTests : IDisposable
{
    private const string ControlTokenKey = "LabRadio:ControlToken";
    private const string PortKey = "LabRadio:Port";
    private const string StateRootKey = "LabRadio:StateRoot";
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string OtlpHeadersKey = "OTEL_EXPORTER_OTLP_HEADERS";
    private const string PublicBaseUrlKey = "LabRadio:PublicBaseUrl";
    private const string FirstBindAddressKey = "LabRadio:WriterHost:BindAddresses:0";
    private const string SecondBindAddressKey = "LabRadio:WriterHost:BindAddresses:1";
    private const string RoleKey = "LabRadio:Model:Role";
    private const string TokenizerFileKey = "LabRadio:Model:TokenizerFile";
    private const string ModeKey = "LabRadio:Model:Mode";
    private const string BaseUrlKey = "LabRadio:Model:BaseUrl";
    private const string ApiKeyKey = "LabRadio:Model:ApiKey";
    private const string FileKey = "LabRadio:Model:File";
    private const string MaxOutputTokensKey = "LabRadio:Model:MaxOutputTokens";
    private const string CallTimeoutKey = "LabRadio:Model:CallTimeout";
    private const string ProbeTimeoutKey = "LabRadio:Model:ProbeTimeout";
    private const int ConfigExitCode = 78;

    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-writer-host-settings-").FullName;

    /// <inheritdoc/>
    public void Dispose() => Directory.Delete(this._stateRoot, recursive: true);

    /// <summary>The valid configuration starts.</summary>
    [Fact]
    public async Task Start_ValidValues_Exits0Async()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Empty(errors);
    }

    /// <summary>Each required key missing stops start-up with exit 78 and one line that names it.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(ControlTokenKey)]
    [InlineData(PortKey)]
    [InlineData(StateRootKey)]
    [InlineData(OtlpEndpointKey)]
    [InlineData(OtlpHeadersKey)]
    [InlineData(PublicBaseUrlKey)]
    [InlineData(RoleKey)]
    [InlineData(ModeKey)]
    [InlineData(BaseUrlKey)]
    [InlineData(ApiKeyKey)]
    [InlineData(FileKey)]
    [InlineData(MaxOutputTokensKey)]
    [InlineData(CallTimeoutKey)]
    [InlineData(ProbeTimeoutKey)]
    public async Task Start_EachKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        Assert.True(values.Remove(key));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key + " is missing", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A base URL with a query, a fragment or user information stops start-up with exit 78 and one line that names the key, never the value.</summary>
    /// <param name="key">The key of the URL.</param>
    /// <param name="value">The URL.</param>
    [Theory]
    [InlineData(PublicBaseUrlKey, "http://writer.example:18083/?q=1")]
    [InlineData(PublicBaseUrlKey, "http://writer.example:18083/#part")]
    [InlineData(PublicBaseUrlKey, "http://user:placeholder@writer:18083/")]
    [InlineData(BaseUrlKey, "http://model-server.example/root?q=1")]
    [InlineData(BaseUrlKey, "http://model-server.example/root#part")]
    [InlineData(BaseUrlKey, "http://user:placeholder@model-server/root")]
    public async Task Start_BaseUrlWithQueryFragmentOrUserInfo_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
        Assert.DoesNotContain("placeholder", line, StringComparison.Ordinal);
    }

    /// <summary>Each other invalid value stops start-up with exit 78 and one line that names the key, never the value.</summary>
    /// <param name="key">The key.</param>
    /// <param name="value">The invalid value.</param>
    [Theory]
    [InlineData(PublicBaseUrlKey, "ftp://writer.example/")]
    [InlineData(PublicBaseUrlKey, "not-a-url-value")]
    [InlineData(PublicBaseUrlKey, "http://writer.example:18083/writer")]
    [InlineData(PublicBaseUrlKey, "http://writer.example:18083/?")]
    [InlineData(PublicBaseUrlKey, "http://writer.example:18083/#")]
    [InlineData(FirstBindAddressKey, "127.0.0.1")]
    [InlineData(FirstBindAddressKey, "writer.example")]
    [InlineData(RoleKey, "reader")]
    [InlineData(RoleKey, "Translator")]
    [InlineData(ModeKey, "record")]
    [InlineData(ModeKey, "Live")]
    [InlineData(BaseUrlKey, "ftp://model-server.example/")]
    [InlineData(BaseUrlKey, "not-a-url-value")]
    [InlineData(BaseUrlKey, "/relative/root")]
    [InlineData(BaseUrlKey, "http://model-server.example/root?")]
    [InlineData(BaseUrlKey, "http://model-server.example/root#")]
    [InlineData(ApiKeyKey, "fifteen-chars-x")]
    [InlineData(ApiKeyKey, "writer key with white space")]
    [InlineData(FileKey, "test-model.bin")]
    [InlineData(FileKey, "models/test-model.gguf")]
    [InlineData(FileKey, "models\\test-model.gguf")]
    [InlineData(MaxOutputTokensKey, "15")]
    [InlineData(MaxOutputTokensKey, "513")]
    [InlineData(MaxOutputTokensKey, "20.5")]
    [InlineData(CallTimeoutKey, "00:00:00.999")]
    [InlineData(CallTimeoutKey, "00:00:20.001")]
    [InlineData(ProbeTimeoutKey, "00:00:00.499")]
    [InlineData(ProbeTimeoutKey, "00:00:10.001")]
    public async Task Start_EachInvalidValue_Exits78AndNamesOnlyKeyAsync(string key, string value)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[key] = value;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(key, line, StringComparison.Ordinal);
        Assert.DoesNotContain(value, line, StringComparison.Ordinal);
    }

    /// <summary>The valid configuration of the role <c>translator</c> starts.</summary>
    [Fact]
    public async Task Start_TranslatorRole_Exits0Async()
    {
        // Arrange
        Dictionary<string, string?> values = this.ValidTranslator();

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(
            values,
            builder => builder.Services.AddSingleton(WriterTestHost.LoadTokenizer()));

        // Assert
        Assert.Equal(0, exitCode);
        Assert.Empty(errors);
    }

    /// <summary>The role <c>translator</c> without a tokenizer file stops start-up with exit 78 and one line that names the key.</summary>
    [Fact]
    public async Task Start_TranslatorWithNoTokenizerKey_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.ValidTranslator();
        Assert.True(values.Remove(TokenizerFileKey));

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(TokenizerFileKey + " is missing", Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>A tokenizer path with no file stops start-up with exit 78 and one line that names the key, never the path.</summary>
    [Fact]
    public async Task Start_TokenizerFileNotThere_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.ValidTranslator();
        values[TokenizerFileKey] = Path.Combine(this._stateRoot, "no-tokenizer.json");

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TokenizerFileKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain("no-tokenizer.json", line, StringComparison.Ordinal);
    }

    /// <summary>A tokenizer file with other bytes than the pinned one stops start-up with exit 78 and one line that names the key and the pinned hash, never the path.</summary>
    [Fact]
    public async Task Start_TokenizerFileWithAnotherHash_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.ValidTranslator();

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TokenizerFileKey, line, StringComparison.Ordinal);
        Assert.Contains("7d59e63a3188c11f74698e68ecb2360471536f1218ca3a01b13e619e8d19f18a", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(values[TokenizerFileKey]!), line, StringComparison.Ordinal);
    }

    /// <summary>A tokenizer file with the role <c>writer</c>, which has no use for one, stops start-up with exit 78 and one line that names the key, never the path.</summary>
    [Fact]
    public async Task Start_WriterWithTokenizerFile_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        string path = this.ValidTranslator()[TokenizerFileKey]!;
        values[TokenizerFileKey] = path;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(TokenizerFileKey, line, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetFileName(path), line, StringComparison.Ordinal);
    }

    /// <summary>An API key longer than 512 characters is refused, and the line says that one is present without holding it.</summary>
    [Fact]
    public async Task Start_ApiKeyOverLimit_Exits78AndNamesOnlyKeyAsync()
    {
        // Arrange
        string apiKey = new('k', 513);
        Dictionary<string, string?> values = this.Valid();
        values[ApiKeyKey] = apiKey;

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        string line = Assert.Single(errors);
        Assert.Contains(ApiKeyKey + " is present", line, StringComparison.Ordinal);
        Assert.DoesNotContain(apiKey, line, StringComparison.Ordinal);
    }

    /// <summary>A model file that is only the extension is refused.</summary>
    [Fact]
    public async Task Start_ModelFileWithNoName_Exits78AndNamesKeyAsync()
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[FileKey] = ".gguf";

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(FileKey, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>In <c>replay</c> mode the settings of the model server are still required.</summary>
    /// <param name="key">The missing key.</param>
    [Theory]
    [InlineData(BaseUrlKey)]
    [InlineData(ApiKeyKey)]
    public async Task Start_ReplayModeWithKeyMissing_Exits78AndNamesKeyAsync(string key)
    {
        // Arrange
        Dictionary<string, string?> values = this.Valid();
        values[ModeKey] = "replay";
        values.Remove(key);

        // Act
        (int exitCode, IReadOnlyCollection<string> errors) = await WriterTestHost.RunStartupAsync(values);

        // Assert
        Assert.Equal(ConfigExitCode, exitCode);
        Assert.Contains(key, Assert.Single(errors), StringComparison.Ordinal);
    }

    /// <summary>The upper limits are accepted and read; a path of the model server is kept, with one trailing slash.</summary>
    [Fact]
    public void Options_UpperLimitValues_AreRead()
    {
        // Arrange
        string apiKey = new('k', 512);
        Dictionary<string, string?> values = this.Valid();
        values[PublicBaseUrlKey] = "https://writer.example:18083";
        values[FirstBindAddressKey] = "192.0.2.10";
        values[SecondBindAddressKey] = "192.0.2.11";
        values[ModeKey] = "replay";
        values[BaseUrlKey] = "https://model-server.example:8443/root";
        values[ApiKeyKey] = apiKey;
        values[FileKey] = "other-model.gguf";
        values[MaxOutputTokensKey] = "512";
        values[CallTimeoutKey] = "00:00:20";
        values[ProbeTimeoutKey] = "00:00:10";

        // Act
        (WriterHostSettings host, ModelSettings model) = Read(values);

        // Assert
        Assert.Equal(new Uri("https://writer.example:18083/"), host.PublicBaseUrl);
        Assert.Equal([IPAddress.Parse("192.0.2.10"), IPAddress.Parse("192.0.2.11")], host.BindAddresses);
        Assert.Equal("replay", model.Mode);
        Assert.Equal(new Uri("https://model-server.example:8443/root/"), model.BaseUrl);
        Assert.Equal(apiKey, model.ApiKey);
        Assert.Equal("other-model.gguf", model.File);
        Assert.Equal(512, model.MaxOutputTokens);
        Assert.Equal(TimeSpan.FromSeconds(20), model.CallTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), model.ProbeTimeout);
    }

    /// <summary>The lower limits are accepted and read; with no bind list there is no further address.</summary>
    [Fact]
    public void Options_LowerLimitValues_AreRead()
    {
        // Arrange
        string apiKey = new('k', 16);
        Dictionary<string, string?> values = this.Valid();
        values[ModeKey] = "live";
        values[ApiKeyKey] = apiKey;
        values[MaxOutputTokensKey] = "16";
        values[CallTimeoutKey] = "00:00:01";
        values[ProbeTimeoutKey] = "00:00:00.5";

        // Act
        (WriterHostSettings host, ModelSettings model) = Read(values);

        // Assert
        Assert.Empty(host.BindAddresses);
        Assert.Equal("live", model.Mode);
        Assert.Equal(apiKey, model.ApiKey);
        Assert.Equal(16, model.MaxOutputTokens);
        Assert.Equal(TimeSpan.FromSeconds(1), model.CallTimeout);
        Assert.Equal(TimeSpan.FromMilliseconds(500), model.ProbeTimeout);
    }

    /// <summary>The role and the tokenizer file are read; the role <c>writer</c> has no such file.</summary>
    [Fact]
    public void Options_EachRole_AreRead()
    {
        // Arrange
        Dictionary<string, string?> translatorValues = this.ValidTranslator();

        // Act
        (_, ModelSettings writer) = Read(this.Valid());
        (_, ModelSettings translator) = Read(translatorValues);

        // Assert
        Assert.Equal(("writer", null), (writer.Role, writer.TokenizerFile));
        Assert.Equal(("translator", translatorValues[TokenizerFileKey]), (translator.Role, translator.TokenizerFile));
    }

    /// <summary>Reads both settings from the services that the writer host registers.</summary>
    private static (WriterHostSettings Host, ModelSettings Model) Read(Dictionary<string, string?> values)
    {
        WebApplicationBuilder builder = HostTestConfig.CreateBuilder(values);
        builder.AddWriterHostSettings();
        using ServiceProvider services = builder.Services.BuildServiceProvider();
        return (services.GetRequiredService<IOptions<WriterHostSettings>>().Value, services.GetRequiredService<IOptions<ModelSettings>>().Value);
    }

    private Dictionary<string, string?> Valid() => WriterTestHost.ValidConfig(this._stateRoot);

    private Dictionary<string, string?> ValidTranslator()
    {
        Dictionary<string, string?> values = this.Valid();
        WriterTestHost.UseTranslatorRole(values);
        return values;
    }
}
