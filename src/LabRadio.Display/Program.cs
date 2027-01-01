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
    /// <summary>Checks the settings and the devices, then draws until the drawing ends or fails, or a device is lost. After the start one error tells why.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="root">The folder that holds the device folders of the system.</param>
    /// <param name="logger">The log.</param>
    /// <param name="time">The clock.</param>
    /// <param name="draw">Draws with the settings on the card at a device path, gives each error of a frame to an action, and gives the exit code.</param>
    /// <returns>The exit code.</returns>
    internal static int Run(IConfiguration configuration, string root, ILogger logger, TimeProvider time, Func<DisplaySettings, string, Action<string>, int> draw)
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

        TaskCompletionSource<string> failedFrame = new();
        using CancellationTokenSource stop = new();
        try
        {
            // The drawing has a thread of its own, because after a loss it can wait for the device for ever.
            Task<string> loss = devices.WaitForLossAsync(settings, card, time, stop.Token);
            Task<int> drawing = Task.Factory.StartNew(
                () => draw(settings, card, error => failedFrame.TrySetResult(error)),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            // The first one that is complete counts: after a loss or a failed frame the exit code of the drawing does not matter.
            Task[] ends = [loss, failedFrame.Task, drawing];
            if (ends[Task.WaitAny(ends)] is Task<string> error)
            {
                logger.LogError("{Failure}", error.GetAwaiter().GetResult());
                return ExitCodes.DeviceUnavailable;
            }

            return drawing.GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            // The screen can refuse its first frame after it was plugged in; the next start works. The type only: a message can hold a path.
            logger.LogError("{OutputKey} or {TouchDeviceKey}: the drawing failed ({Reason}).", DisplaySettings.OutputKey, DisplaySettings.TouchDeviceKey, ex.GetType().Name);
            return ExitCodes.DeviceUnavailable;
        }
        finally
        {
            stop.Cancel();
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
    /// Starts the two clients, which do not wait for each other: the screens of the one and the button of the other go to the view, and the
    /// touches of the view go to the client of the speaker. An unexpected error of either leaves the application loop and ends the program. Call
    /// it before the view is on the screen, so that no error of a frame is missed.
    /// </summary>
    /// <param name="view">The view.</param>
    /// <param name="director">The client of the director.</param>
    /// <param name="speaker">The client of the audio output agent.</param>
    /// <param name="fail">Takes the error of each frame that is not drawn, on any thread.</param>
    internal static void Connect(ScreenView view, DirectorClient director, SpeakerClient speaker, Action<string> fail)
    {
        view.Failed += fail;
        Avalonia.Logging.Logger.Sink = new DrawingErrors(view.FailDrawing);
        view.Touched += async mute => await speaker.TouchAsync(mute, CancellationToken.None).ConfigureAwait(true);
        Dispatcher.UIThread.Post(async () =>
            await director.RunAsync(screen => Dispatcher.UIThread.Post(() => view.Show(screen)), CancellationToken.None).ConfigureAwait(true));
        Dispatcher.UIThread.Post(async () =>
            await speaker.RunAsync((muted, failedTouch) => Dispatcher.UIThread.Post(() => view.ShowButton(muted, failedTouch)), CancellationToken.None).ConfigureAwait(true));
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
            exitCode = Run(configuration, "/", logger, TimeProvider.System, (settings, card, fail) => Draw(settings, card, logger, fail));
        }

        // Not a return: the thread that draws, or one of the library, may still wait for a device.
        Environment.Exit(exitCode);
    }

    private static int Draw(DisplaySettings settings, string card, ILogger logger, Action<string> fail)
    {
        using DirectorClient director = new(settings, DirectorClient.CreateHandler(), TimeProvider.System, logger);
        using SpeakerClient speaker = new(settings, DirectorClient.CreateHandler(), TimeProvider.System, logger);
        return AppBuilder.Configure<DisplayApp>()
            .UseHarfBuzz()
            .AfterSetup(builder =>
            {
                IApplicationLifetime lifetime = builder.Instance!.ApplicationLifetime!;
                if (CreateView(((IControlledApplicationLifetime)lifetime).Shutdown, logger, TimeProvider.System) is { } view)
                {
                    // Before the view is on the screen, else an error of the first frame is missed.
                    Connect(view, director, speaker, fail);
                    ((ISingleViewApplicationLifetime)lifetime).MainView = view;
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
