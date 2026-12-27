// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LinuxFramebuffer;
using Avalonia.LinuxFramebuffer.Input.EvDev;
using Avalonia.Threading;
using LabRadio.Shared.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace LabRadio.Display;

/// <summary>The display program: the settings check, the search for the devices, the drawing and the exit codes. No telemetry is exported.</summary>
internal static class Program
{
    /// <summary>Checks the settings and the devices, then draws until the program ends.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="root">The folder that holds the device folders of the system.</param>
    /// <param name="logger">The log.</param>
    /// <param name="draw">Draws with the settings on the card at a device path, and gives the exit code.</param>
    /// <returns>The exit code.</returns>
    internal static int Run(IConfiguration configuration, string root, ILogger logger, Func<DisplaySettings, string, int> draw)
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
        string? card = devices.FindCard(settings.Output);
        if (card is null)
        {
            logger.LogError("{Key}: no card of this driver has a connected screen.", DisplaySettings.OutputKey);
        }

        bool hasTouchPanel = devices.HasTouchPanel(settings.TouchDevice);
        if (!hasTouchPanel)
        {
            logger.LogError("{Key}: the touch panel is not there.", DisplaySettings.TouchDeviceKey);
        }

        if (card is null || !hasTouchPanel)
        {
            return ExitCodes.DeviceUnavailable;
        }

        try
        {
            return draw(settings, card);
        }
        catch (Exception ex)
        {
            // The screen can refuse its first frame after it was plugged in; the next start works. The type only: a message can hold a path.
            logger.LogError("{OutputKey} or {TouchDeviceKey}: the drawing failed ({Reason}).", DisplaySettings.OutputKey, DisplaySettings.TouchDeviceKey, ex.GetType().Name);
            return ExitCodes.DeviceUnavailable;
        }
    }

    /// <summary>Creates the view, or ends the program when the machine has no font with Japanese.</summary>
    /// <param name="end">Ends the program with an exit code.</param>
    /// <param name="logger">The log.</param>
    /// <param name="time">The clock.</param>
    /// <returns>The view, or null when the program ends.</returns>
    internal static ScreenView? CreateView(Action<int> end, ILogger logger, TimeProvider time)
    {
        if (DisplayApp.JapaneseFace() is { } face)
        {
            return new ScreenView(face, logger, time);
        }

        logger.LogError("No font of this machine has Japanese.");
        end(ExitCodes.ConfigurationError);
        return null;
    }

    /// <summary>
    /// Starts the client: its screens go to the view, and the touches of the view go to it. An unexpected error of either leaves the
    /// application loop and ends the program.
    /// </summary>
    /// <param name="view">The view.</param>
    /// <param name="client">The client.</param>
    internal static void Connect(ScreenView view, DirectorClient client)
    {
        view.Touched += async mute => await client.TouchAsync(mute, CancellationToken.None).ConfigureAwait(true);
        Dispatcher.UIThread.Post(async () =>
            await client.RunAsync(screen => Dispatcher.UIThread.Post(() => view.Show(screen)), CancellationToken.None).ConfigureAwait(true));
    }

    /// <summary>Sets the log up: one line for each entry on the standard output, with the time in UTC.</summary>
    /// <param name="logging">The log.</param>
    internal static void ConfigureLog(ILoggingBuilder logging) => logging.AddSimpleConsole(options =>
    {
        options.SingleLine = true;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-dd'T'HH':'mm':'ss.fff'Z' ";
    });

    private static void Main()
    {
        // Every value comes from the environment. Disposing the logger factory writes out the lines that are still queued.
        IConfiguration configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        int exitCode;
        using (ILoggerFactory loggers = LoggerFactory.Create(ConfigureLog))
        {
            ILogger logger = loggers.CreateLogger(typeof(Program).FullName!);
            exitCode = Run(configuration, "/", logger, (settings, card) => Draw(settings, card, logger));
        }

        // Not a return: a thread of the library may still wait for a device.
        Environment.Exit(exitCode);
    }

    private static int Draw(DisplaySettings settings, string card, ILogger logger)
    {
        using DirectorClient client = new(settings, DirectorClient.CreateHandler(), TimeProvider.System, logger);
        return AppBuilder.Configure<DisplayApp>()
            .UseHarfBuzz()
            .AfterSetup(builder =>
            {
                IApplicationLifetime lifetime = builder.Instance!.ApplicationLifetime!;
                if (CreateView(((IControlledApplicationLifetime)lifetime).Shutdown, logger, TimeProvider.System) is { } view)
                {
                    ((ISingleViewApplicationLifetime)lifetime).MainView = view;
                    Connect(view, client);
                }
            })
            .StartLinuxDrm(
                [],
                card,

                // The list of modes that the system keeps can be empty for a connected screen, so the connector is asked.
                connectorsForceProbe: true,
                new DrmOutputOptions { Scaling = settings.PixelsPerMillimetre },
                new EvDevBackend([new EvDevTouchScreenDeviceDescription { Path = settings.TouchDevice }]));
    }
}
