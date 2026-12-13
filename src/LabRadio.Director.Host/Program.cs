// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddDirector();
WebApplication app = builder.Build();
app.MapDirector();
app.Run();
