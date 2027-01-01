// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.AudioOutput.Host;
using LabRadio.ServiceDefaults.Hosting;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddAudioOutput();
WebApplication app = builder.Build();
return await StartupExit.RunAsync(app, () => app.MapAudioOutput()).ConfigureAwait(false);
