// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Director.Host;
using LabRadio.Director.Host.Programme;
using LabRadio.ServiceDefaults.Hosting;

// The switch takes no value; the command-line configuration would give it the next argument as one.
WebApplicationBuilder builder = WebApplication.CreateBuilder([.. args.Where(a => a != DryRun.Argument)]);
if (args.Contains(DryRun.Argument))
{
    return await DryRun.RunAsync(builder.Configuration, TimeProvider.System, Console.Out, Console.Error).ConfigureAwait(false);
}

builder.AddDirector();
WebApplication app = builder.Build();
return await StartupExit.RunAsync(app, () => app.MapDirector()).ConfigureAwait(false);
