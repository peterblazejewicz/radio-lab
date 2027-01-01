// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Pairs.Import;
using LabRadio.Pairs.Import.Readings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

Func<IConfiguration, Action<IServiceCollection>, TextWriter, CancellationToken, Task<int>>? command = args switch
{
    [] => ImportApp.RunAsync,
    [ImportApp.StoriesArgument] => ImportApp.RunStoriesAsync,
    [ReadingsApp.Argument] => ReadingsApp.RunAsync,
    _ => null,
};
if (command is null)
{
    await Console.Error.WriteLineAsync($"Usage: LabRadio.Pairs.Import [{ImportApp.StoriesArgument}|{ReadingsApp.Argument}]").ConfigureAwait(false);
    return ImportApp.ConfigurationError;
}

// Every value comes from the environment; Ctrl+C cancels the run, which ends after the pool write of the last finished clip or
// sentence; a cancelled run of the stories leaves their list as it was.
IConfiguration configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
using CancellationTokenSource interrupt = new();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    interrupt.Cancel();
};

return await command(
    configuration,
    services => services.AddLogging(logging => logging.AddSimpleConsole(options => options.UseUtcTimestamp = true)),
    Console.Out,
    interrupt.Token).ConfigureAwait(false);
