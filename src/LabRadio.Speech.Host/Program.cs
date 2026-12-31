// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: GPL-3.0-or-later

using A2A;
using A2A.AspNetCore;
using LabRadio.Contracts;
using LabRadio.ServiceDefaults.Authentication;
using LabRadio.ServiceDefaults.Configuration;
using LabRadio.ServiceDefaults.Hosting;
using LabRadio.ServiceDefaults.Telemetry;
using LabRadio.Shared.Personas;
using LabRadio.Speech.Host.Agent;
using LabRadio.Speech.Host.Assets;
using LabRadio.Speech.Host.Configuration;
using LabRadio.Speech.Host.FrontEnd;
using LabRadio.Speech.Host.Hosting;
using LabRadio.Speech.Host.Storage;
using LabRadio.Speech.Host.Synthesis;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Options;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddLabRadioHostSettings();
builder.AddSpeechSettings();
builder.AddLabRadioTelemetry(SpeechEnvelope.AgentName);
builder.Services.AddControlTokenAuthentication();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(_ => PersonaCards.Load());

// Start-up chain (resolved below, before serving). The synthesis profile runs the asset hash check; the front
// end and the model resolve the profile first, so no native code touches an asset before its hash is checked.
builder.Services.AddSingleton(_ => AssetManifest.LoadEmbedded());
builder.Services.AddSingleton(sp =>
{
    SpeechSettings settings = sp.GetRequiredService<IOptions<SpeechSettings>>().Value;
    AssetManifest manifest = sp.GetRequiredService<AssetManifest>();
    AssetCheck.Verify(manifest, settings.ModelDir, settings.EspeakDataDir);
    return SynthesisProfile.From(manifest, PiperFrontEnd.Version, settings.Sid, settings.Speed);
});
builder.Services.AddSingleton(sp =>
{
    _ = sp.GetRequiredService<SynthesisProfile>();
    SpeechSettings settings = sp.GetRequiredService<IOptions<SpeechSettings>>().Value;
    PiperFrontEnd.Initialize(settings.EspeakDataDir);
    return new WordCheck(PiperFrontEnd.Phonemize, TokenMap.Load(Path.Combine(settings.ModelDir, AssetManifest.TokensFile)));
});
builder.Services.AddSingleton<ISynthesiser>(sp =>
{
    _ = sp.GetRequiredService<SynthesisProfile>();
    return new KokoroSynthesiser(sp.GetRequiredService<IOptions<SpeechSettings>>().Value);
});
builder.Services.AddSingleton(sp => new AudioStore(
    sp.GetRequiredService<IOptions<HostSettings>>().Value.StateRoot,
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILogger<AudioStore>>()));
builder.Services.AddSingleton(sp =>
{
    string profileHash = sp.GetRequiredService<SynthesisProfile>().Hash;
    SpeechSettings settings = sp.GetRequiredService<IOptions<SpeechSettings>>().Value;

    // Past the hard limit: FailFast, not Exit, because Exit runs teardown, which can block while a thread is inside the native call.
    return new SpeechService(
        sp.GetRequiredService<WordCheck>(),
        sp.GetRequiredService<ISynthesiser>(),
        sp.GetRequiredService<AudioStore>(),
        profileHash,
        settings.MaxCharacters,
        settings.HardLimit,
        sp.GetRequiredService<TimeProvider>(),
        sp.GetRequiredService<ILogger<SpeechService>>(),
        () => Environment.FailFast("speak: a synthesis call outlived the hard limit."));
});
builder.Services.AddKeyedSingleton(SpeechEnvelope.AgentName, (sp, _) =>
    new SpeechAgent(sp.GetRequiredService<SpeechService>()).AsBuilder().UseLabRadioTelemetry().Build());
builder.AddA2AServer(SpeechEnvelope.AgentName, options => options.ServerOptions = new A2AServerOptions { SupportsStreaming = false });

WebApplication app = builder.Build();

// The guard validates the settings; then the check of the persona cards, the asset check, and the front end and the
// model, before the host serves. A failed check ends the process with exit code 78.
return await StartupExit.RunAsync(app, () =>
{
    PersonaCards cards = app.Services.GetRequiredService<PersonaCards>();
    StartupCheckException.ThrowIfAny(cards.HostFailures(PersonaHost.Speech, [SpeechEnvelope.SpeakOp]));

    SpeechSettings speechSettings = app.Services.GetRequiredService<IOptions<SpeechSettings>>().Value;
    _ = app.Services.GetRequiredService<SpeechService>();
    AudioStore audio = app.Services.GetRequiredService<AudioStore>();
    audio.DeletePartFiles();
    audio.StartCleanUp();

    app.UseAuthentication();
    app.UseAuthorization();

    app.MapA2AHttpJson(SpeechEnvelope.AgentName, SpeechEnvelope.AgentPath).RequireAuthorization();
    app.MapWellKnownAgentCard(AgentCardFactory.Create(speechSettings.PublicBaseUrl, cards.CallableSkills(PersonaHost.Speech)), SpeechEnvelope.AgentPath).RequireAuthorization();
    app.MapGet(SpeechEnvelope.AudioRoute, (string id, AudioStore store) =>
            !SpeechEnvelopeCodec.IsValidId(id) ? Results.BadRequest()
            : store.Find(id) is string path ? Results.File(path, "audio/wav")
            : Results.NotFound())
        .RequireAuthorization();
}).ConfigureAwait(false);
