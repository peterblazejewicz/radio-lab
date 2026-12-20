// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Every value comes from the environment; Ctrl+C cancels the run, which ends after the pool write of the last finished clip.
IConfiguration configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
using CancellationTokenSource interrupt = new();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    interrupt.Cancel();
};

return await ImportApp.RunAsync(
    configuration,
    services => services.AddLogging(logging => logging.AddSimpleConsole(options => options.UseUtcTimestamp = true)),
    Console.Out,
    interrupt.Token).ConfigureAwait(false);
