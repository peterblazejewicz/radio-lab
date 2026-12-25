// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.ServiceDefaults.Hosting;
using LabRadio.Writer.Host;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddWriter();
WebApplication app = builder.Build();
return await StartupExit.RunAsync(app, () => app.MapWriter()).ConfigureAwait(false);
