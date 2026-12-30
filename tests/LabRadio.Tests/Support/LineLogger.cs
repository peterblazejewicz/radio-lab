// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0


namespace LabRadio.Tests.Support;

/// <summary>
/// A logger that runs an action at each line with a prefix, so a test can move the clock or fail there; every other line is dropped. The
/// empty prefix stands for every line.
/// </summary>
/// <param name="prefix">How the line starts.</param>
/// <param name="action">What runs at the line.</param>
internal sealed class LineLogger<T>(string prefix, Action action) : ILogger<T>
{
    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => true;

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (formatter(state, exception).StartsWith(prefix, StringComparison.Ordinal))
        {
            action();
        }
    }
}
