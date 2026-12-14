// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.ServiceDefaults.Hosting;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddDirector();
WebApplication app = builder.Build();
return await StartupExit.RunAsync(app, () => app.MapDirector()).ConfigureAwait(false);
