// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>A log provider that throws at each line that starts with one text, and takes every other line.</summary>
/// <param name="prefix">The start of the line.</param>
internal sealed class ThrowingLoggerProvider(string prefix) : ILoggerProvider, ILogger
{
    /// <summary>The text of the failure.</summary>
    public const string FailureText = "The test log provider fails here.";

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => this;

    /// <inheritdoc/>
    public void Dispose()
    {
    }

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
            throw new IOException(FailureText);
        }
    }
}
