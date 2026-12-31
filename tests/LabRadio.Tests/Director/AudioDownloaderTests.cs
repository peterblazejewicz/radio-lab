// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using LabRadio.Contracts;
using LabRadio.Director.Host;
using LabRadio.Director.Host.Configuration;
using LabRadio.Director.Host.Speech;
using LabRadio.Tests.Fakes;
using LabRadio.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace LabRadio.Tests.Director;

/// <summary>Tests for the audio downloader.</summary>
public sealed class AudioDownloaderTests : IAsyncLifetime
{
    private const string WavExtension = ".wav";
    private const int WavLength = 44 + 24000;
    private static readonly TimeSpan s_downloadTimeout = TimeSpan.FromSeconds(5);
    private readonly string _stateRoot = Directory.CreateTempSubdirectory("labradio-audio-").FullName;
    private readonly string _audioDir;
    private readonly List<HttpClient> _clients = [];
    private FakeSpeechServer _server = null!;

    /// <summary>Initializes a new instance of the <see cref="AudioDownloaderTests"/> class.</summary>
    public AudioDownloaderTests() => this._audioDir = Directory.CreateDirectory(Path.Combine(this._stateRoot, "audio")).FullName;

    /// <inheritdoc/>
    public async ValueTask InitializeAsync() => this._server = await FakeSpeechServer.StartAsync(TestContext.Current.CancellationToken).ConfigureAwait(true);

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        this._clients.ForEach(c => c.Dispose());
        this._server.Dispose();
        Directory.Delete(this._stateRoot, recursive: true);
        return ValueTask.CompletedTask;
    }

    /// <summary>A valid download is renamed to its final name and leaves no part file.</summary>
    [Fact]
    public async Task Download_ValidDownload_RenamesToFinalNameAndLeavesNoPartFileAsync()
    {
        // Arrange
        string id = this._server.Seed("valid");
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Path.Combine(this._audioDir, id + WavExtension), path);
        Assert.Equal(WavLength, new FileInfo(path!).Length);
        Assert.Empty(Directory.GetFiles(this._audioDir, "*.part"));
        Assert.Equal(1, this._server.AudioRequests);
    }

    /// <summary>The director's own client does not follow a redirect: no request reaches the other address, and both attempts fail.</summary>
    [Fact]
    public async Task Download_Redirect_SendsNothingToOtherAddressAsync()
    {
        // Arrange
        string id = this._server.Seed("redirected");
        using FakeModelServer other = await FakeModelServer.StartAsync(TestContext.Current.CancellationToken);
        this._server.RedirectTo = new Uri(other.BaseUrl, "health");
        using DirectorTestHost host = await DirectorTestHost.StartAsync(this._server.BaseUrl, new FakeAudioPlayer());

        // Act
        string? path = await host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Equal(2, this._server.Redirects);
        Assert.Empty(other.HealthRequests);
    }

    /// <summary>An existing final file skips the download.</summary>
    [Fact]
    public async Task Download_ExistingFinalFile_SkipsDownloadAsync()
    {
        // Arrange
        string id = this._server.Seed("cached");
        string final = Path.Combine(this._audioDir, id + WavExtension);
        await File.WriteAllBytesAsync(final, TestClips.Build(1, StoredWav.SampleRate, 100), TestContext.Current.CancellationToken);
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(final, path);
        Assert.Equal(0, this._server.AudioRequests);
    }

    /// <summary>A download is a use of the file, whether it finds the file or writes it, so it sets the write time.</summary>
    /// <param name="stored">Whether the file was there before.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Download_StoredOrNewFile_SetsWriteTimeAsync(bool stored)
    {
        // Arrange
        string id = this._server.Seed("used");
        string final = Path.Combine(this._audioDir, id + WavExtension);
        if (stored)
        {
            await File.WriteAllBytesAsync(final, TestClips.Build(1, StoredWav.SampleRate, 100), TestContext.Current.CancellationToken);
        }

        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl, new FakeTimeProvider(new DateTimeOffset(2031, 1, 2, 3, 4, 5, TimeSpan.Zero)));

        // Act
        await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(new DateTime(2031, 1, 2, 3, 4, 5, DateTimeKind.Utc), File.GetLastWriteTimeUtc(final));
        Assert.Equal(stored ? 0 : 1, this._server.AudioRequests);
    }

    /// <summary>An existing final file that is not a valid WAV is deleted and downloaded again.</summary>
    /// <param name="damage">How the existing file is damaged.</param>
    [Theory]
    [InlineData("truncated")]
    [InlineData("empty")]
    [InlineData("riff-size")]
    [InlineData("no-data")]
    public async Task Download_ExistingFinalFileThatDoesNotValidate_DownloadsAgainAsync(string damage)
    {
        // Arrange
        string id = this._server.Seed("damaged");
        string final = Path.Combine(this._audioDir, id + WavExtension);
        byte[] wav = TestClips.Build(1, StoredWav.SampleRate, 100);
        byte[] existing = damage switch
        {
            "truncated" => wav[..(wav.Length - 10)],
            "empty" => [],
            "no-data" => TestClips.Build(1, StoredWav.SampleRate, 0),
            _ => [.. wav[..4], 1, 0, 0, 0, .. wav[8..]],
        };
        await File.WriteAllBytesAsync(final, existing, TestContext.Current.CancellationToken);
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(final, path);
        Assert.Equal(WavLength, new FileInfo(final).Length);
        Assert.Equal(1, this._server.AudioRequests);
    }

    /// <summary>
    /// A body that stops half-way is bounded by the download timeout on the injected clock, retried once, then fails and leaves
    /// no file.
    /// </summary>
    [Fact]
    public async Task Download_StalledBody_IsBoundedByDownloadTimeoutAndRetriedOnceAsync()
    {
        // Arrange
        string id = this._server.Seed("stall");
        this._server.Audio = AudioBehaviour.Stall;
        FakeTimeProvider time = new();
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl, time);

        // Act
        Task<string?> download = downloader.DownloadAsync(id, TestContext.Current.CancellationToken);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        time.Advance(s_downloadTimeout);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        time.Advance(s_downloadTimeout);
        string? path = await download.WaitAsync(TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Equal(2, this._server.AudioRequests);
        Assert.Empty(Directory.GetFiles(this._audioDir));
    }

    /// <summary>A wrong RIFF size is deleted, retried once, then fails.</summary>
    [Fact]
    public async Task Download_WrongRiffSize_DeletesRetriesOnceThenFailsAsync()
    {
        // Arrange
        string id = this._server.Seed("riff");
        this._server.Audio = AudioBehaviour.RiffSizeMismatch;
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Equal(2, this._server.AudioRequests);
        Assert.Empty(Directory.GetFiles(this._audioDir));
    }

    /// <summary>A body shorter than the content length is deleted, retried once, then fails.</summary>
    [Fact]
    public async Task Download_ShortBody_DeletesRetriesOnceThenFailsAsync()
    {
        // Arrange
        string id = this._server.Seed("short");
        this._server.Audio = AudioBehaviour.Truncated;
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Equal(2, this._server.AudioRequests);
        Assert.Empty(Directory.GetFiles(this._audioDir));
    }

    /// <summary>A status other than 200 is retried once, then fails.</summary>
    [Theory]
    [InlineData(AudioBehaviour.ServerError, true)]
    [InlineData(AudioBehaviour.Valid, false)]
    public async Task Download_StatusOtherThan200_RetriesOnceThenFailsAsync(AudioBehaviour behaviour, bool seeded)
    {
        // Arrange
        string id = seeded ? this._server.Seed("status") : new string('a', 64);
        this._server.Audio = behaviour;
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Equal(2, this._server.AudioRequests);
    }

    /// <summary>A declared length below the 44 bytes of a WAV header is refused before the body is stored.</summary>
    [Fact]
    public async Task Download_DeclaredLengthBelowTheWavHeader_IsRefusedAsync()
    {
        // Arrange
        using ListLoggerProvider logs = new();
        using LoggerFactory loggers = new([logs]);
        using HttpClient http = new(new FixedBodyHandler(new byte[43])) { BaseAddress = new Uri("http://speech.example") };
        AudioDownloader downloader = new(http, TestSettings.CreateSpeechFiles(this._stateRoot, new FakeTimeProvider()), s_downloadTimeout, new FakeTimeProvider(), new CallLocks(), loggers.CreateLogger<AudioDownloader>());

        // Act
        string? path = await downloader.DownloadAsync(new string('e', 64), TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Contains(logs.Messages, message => message.Contains("Audio download refused", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(this._audioDir));
    }

    /// <summary>A bad first download followed by a good one gives the file.</summary>
    [Fact]
    public async Task Download_BadFirstDownloadThenGoodOne_GivesFileAsync()
    {
        // Arrange
        string id = this._server.Seed("retry");
        this._server.ScriptAudio(AudioBehaviour.RiffSizeMismatch, AudioBehaviour.Valid);
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync(id, TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(path);
        Assert.Equal(WavLength, new FileInfo(path).Length);
        Assert.Equal(2, this._server.AudioRequests);
    }

    /// <summary>An id that is not 64 lower-case hex characters is refused without a request.</summary>
    [Fact]
    public async Task Download_InvalidId_RefusesWithoutRequestAsync()
    {
        // Arrange
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        string? path = await downloader.DownloadAsync("../escape", TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
        Assert.Equal(0, this._server.AudioRequests);
    }

    /// <summary>A refused connection fails the download.</summary>
    [Fact]
    public async Task Download_RefusedConnection_FailsAsync()
    {
        // Arrange
        AudioDownloader downloader = this.CreateDownloader(FakeSpeechServer.ClosedPortUrl());

        // Act
        string? path = await downloader.DownloadAsync(new string('b', 64), TestContext.Current.CancellationToken);

        // Assert
        Assert.Null(path);
    }

    /// <summary>
    /// Two downloaders of the host never fetch one id at once: the second one waits, also over the retry of the first one, and then finds
    /// the file of the first one without a request. No lock stays for an id whose file is there.
    /// </summary>
    [Fact]
    public async Task Download_SameIdTwiceAtOnce_SecondFindsFileOfFirstAsync()
    {
        // Arrange
        string id = this._server.Seed("twice");
        this._server.ScriptAudio(AudioBehaviour.Stall, AudioBehaviour.Valid);
        FakeTimeProvider time = new();
        using DirectorTestHost host = await this.StartHostAsync(time);

        // Act
        Task<string?> first = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        Task<string?> second = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        time.Advance(s_downloadTimeout);
        string?[] paths = [await first.ConfigureAwait(true), await second.ConfigureAwait(true)];

        // Assert
        string audio = Path.Combine(host.StateRoot, "audio");
        string final = Path.Combine(audio, id + WavExtension);
        Assert.Equal([final, final], paths);
        Assert.Equal(2, this._server.AudioRequests);
        Assert.Equal([final], Directory.GetFiles(audio));
        Assert.Empty(host.Services.GetRequiredService<CallLocks>().Downloads);
    }

    /// <summary>A download waits for no download of another id.</summary>
    [Fact]
    public async Task Download_OtherIdIsHeld_DoesNotWaitAsync()
    {
        // Arrange
        string held = this._server.Seed("held");
        string id = this._server.Seed("other");
        this._server.ScriptAudio(AudioBehaviour.Stall);
        using DirectorTestHost host = await this.StartHostAsync(new FakeTimeProvider());
        using CancellationTokenSource caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<string?> first = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(held, caller.Token);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        string? path = await host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        bool stillHeld = !first.IsCompleted;
        await caller.CancelAsync();
        Exception? cancelled = await Record.ExceptionAsync(() => first);

        // Assert
        Assert.Equal(Path.Combine(host.StateRoot, "audio", id + WavExtension), path);
        Assert.True(stillHeld);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelled);
    }

    /// <summary>
    /// A caller that gives up its wait frees no turn that another download has, and a download that ends with an exception gives its turn
    /// back: the download after them gets the file.
    /// </summary>
    [Fact]
    public async Task Download_CancelledWaitAndCancelledDownload_GiveNextOneItsTurnAsync()
    {
        // Arrange
        string id = this._server.Seed("given-up");
        this._server.ScriptAudio(AudioBehaviour.Stall, AudioBehaviour.Valid);
        using DirectorTestHost host = await this.StartHostAsync(new FakeTimeProvider());
        using CancellationTokenSource firstCaller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using CancellationTokenSource secondCaller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        Task<string?> first = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, firstCaller.Token);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        Task<string?> second = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, secondCaller.Token);
        Task<string?> third = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        await secondCaller.CancelAsync();
        Exception? cancelledWait = await Record.ExceptionAsync(() => second);
        await firstCaller.CancelAsync();
        Exception? cancelledDownload = await Record.ExceptionAsync(() => first);
        string? path = await third.ConfigureAwait(true);

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledWait);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelledDownload);
        Assert.Equal(Path.Combine(host.StateRoot, "audio", id + WavExtension), path);
        Assert.Equal(2, this._server.AudioRequests);
    }

    /// <summary>
    /// After a download that failed, the one that waited has its turn, and one that comes only then waits for that one: two attempts of the
    /// first one, two of the second one, and none of the third one.
    /// </summary>
    [Fact]
    public async Task Download_FirstFailsWhileSecondWaits_ThirdWaitsForSecondAsync()
    {
        // Arrange
        string id = this._server.Seed("failed-first");
        this._server.ScriptAudio(AudioBehaviour.Stall, AudioBehaviour.Stall, AudioBehaviour.Stall, AudioBehaviour.Valid);
        FakeTimeProvider time = new();
        using DirectorTestHost host = await this.StartHostAsync(time);

        // Act
        Task<string?> first = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        Task<string?> second = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        time.Advance(s_downloadTimeout);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        time.Advance(s_downloadTimeout);
        string? failed = await first.ConfigureAwait(true);
        await this._server.WaitForStallAsync(TestContext.Current.CancellationToken);
        Task<string?> third = host.Services.GetRequiredService<AudioDownloader>().DownloadAsync(id, TestContext.Current.CancellationToken);
        time.Advance(s_downloadTimeout);
        string?[] paths = [await second.ConfigureAwait(true), await third.ConfigureAwait(true)];

        // Assert
        string final = Path.Combine(host.StateRoot, "audio", id + WavExtension);
        Assert.Null(failed);
        Assert.Equal([final, final], paths);
        Assert.Equal(4, this._server.AudioRequests);
    }

    /// <summary>Start-up deletes part files and keeps finished files.</summary>
    [Fact]
    public async Task DeletePartFiles_StartUp_DeletesPartFilesAndKeepsFinishedFilesAsync()
    {
        // Arrange
        string part = Path.Combine(this._audioDir, new string('c', 64) + ".part");
        string final = Path.Combine(this._audioDir, new string('d', 64) + WavExtension);
        await File.WriteAllBytesAsync(part, [1, 2, 3], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(final, [1, 2, 3], TestContext.Current.CancellationToken);
        AudioDownloader downloader = this.CreateDownloader(this._server.BaseUrl);

        // Act
        downloader.DeletePartFiles();

        // Assert
        Assert.False(File.Exists(part));
        Assert.True(File.Exists(final));
    }

    private Task<DirectorTestHost> StartHostAsync(FakeTimeProvider time) => DirectorTestHost.StartAsync(
        this._server.BaseUrl,
        new FakeAudioPlayer(),
        time,
        values => values[DirectorSettings.DownloadTimeoutKey] = s_downloadTimeout.ToString("c", CultureInfo.InvariantCulture));

    private AudioDownloader CreateDownloader(Uri baseUrl, TimeProvider? time = null)
    {
        HttpClient http = new() { BaseAddress = baseUrl };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", HostTestConfig.ControlToken);
        this._clients.Add(http);
        time ??= new FakeTimeProvider();
        return new AudioDownloader(http, TestSettings.CreateSpeechFiles(this._stateRoot, time), s_downloadTimeout, time, new CallLocks(), NullLogger<AudioDownloader>.Instance);
    }

    private sealed class FixedBodyHandler(byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) });
    }
}
