// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LabRadio.ServiceDefaults.Hosting;

/// <summary>
/// Runs a host so that a failed start-up check ends the process once, with exit code 78 (sysexits <c>EX_CONFIG</c>) and
/// one error log line, and not with an unhandled exception that the service manager restarts
/// (contracts/configuration.md "Start-up exit").
/// </summary>
public static class StartupExit
{
    private const int ExitCode = 78;

    /// <summary>
    /// Validates the options registered with <c>ValidateOnStart</c>, runs <paramref name="prepare"/>, starts the host and
    /// waits for shutdown. An options validation failure or a <see cref="StartupCheckException"/> logs its message (the
    /// key or the file, no stack) and returns 78; any other exception propagates.
    /// </summary>
    /// <param name="app">The built application; disposed on return.</param>
    /// <param name="prepare">The start-up checks and route mapping that run before the host starts.</param>
    /// <returns>0 after a normal shutdown, or 78 when a start-up check failed.</returns>
    public static async Task<int> RunAsync(WebApplication app, Action prepare)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(prepare);

        // Disposal flushes the console logger, so the error line is written before the process ends.
        await using (app.ConfigureAwait(false))
        {
            try
            {
                // Validated here and not in StartAsync, because the host logs a failed start-up validation with its stack.
                app.Services.GetRequiredService<IStartupValidator>().Validate();
                prepare();
                await app.StartAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (IsCheckFailure(ex))
            {
                app.Logger.LogError("Start-up check failed: {Failures}", string.Join(" ", Messages(ex)));
                return ExitCode;
            }

            await app.WaitForShutdownAsync().ConfigureAwait(false);
            return 0;
        }
    }

    private static bool IsCheckFailure(Exception ex) =>
        ex is OptionsValidationException or StartupCheckException
        || (ex is AggregateException aggregate && aggregate.InnerExceptions.All(IsCheckFailure));

    private static IEnumerable<string> Messages(Exception ex) =>
        ex is AggregateException aggregate ? aggregate.InnerExceptions.SelectMany(Messages) : [ex.Message];
}
