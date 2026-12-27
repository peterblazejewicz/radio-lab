// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Shared.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LabRadio.Display;

/// <summary>The display program: the settings check, the search for the devices and the exit codes. No telemetry is exported.</summary>
internal static class Program
{
    /// <summary>Runs the start-up check.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="root">The folder that holds the device folders of the system.</param>
    /// <param name="logger">The log.</param>
    /// <returns>The exit code.</returns>
    internal static int Run(IConfiguration configuration, string root, ILogger logger)
    {
        DisplaySettings settings = new();
        List<string> failures = settings.Populate(configuration);
        foreach (string failure in failures)
        {
            logger.LogError("{Failure}", failure);
        }

        if (failures.Count > 0)
        {
            return ExitCodes.ConfigurationError;
        }

        DisplayDevices devices = new(root);
        bool hasOutput = devices.FindCard(settings.Output) is not null;
        if (!hasOutput)
        {
            logger.LogError("{Key}: no card of this driver has a connected screen.", DisplaySettings.OutputKey);
        }

        bool hasTouchPanel = devices.HasTouchPanel(settings.TouchDevice);
        if (!hasTouchPanel)
        {
            logger.LogError("{Key}: the touch panel is not there.", DisplaySettings.TouchDeviceKey);
        }

        return hasOutput && hasTouchPanel ? 0 : ExitCodes.DeviceUnavailable;
    }

    private static int Main()
    {
        // Every value comes from the environment. Disposing the logger factory writes out the lines that are still queued.
        IConfiguration configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        using ILoggerFactory loggers = LoggerFactory.Create(logging => logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd'T'HH':'mm':'ss.fff'Z' ";
        }));
        return Run(configuration, "/", loggers.CreateLogger(typeof(Program).FullName!));
    }
}
