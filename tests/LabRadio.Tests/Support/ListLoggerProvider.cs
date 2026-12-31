// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;

namespace LabRadio.Tests.Support;

/// <summary>Collects every formatted log message at or above a level, with its exception text, for assertions.</summary>
/// <param name="minimum">The lowest level kept; every level when none is given.</param>
internal sealed class ListLoggerProvider(LogLevel minimum = LogLevel.Trace) : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _messages = new();

    public IReadOnlyCollection<string> Messages => this._messages;

    /// <summary>Gets or sets what runs on the thread of a log call, after its message is kept; a test acts at that moment of the code under test.</summary>
    public Action<string>? Logged { get; set; }

    public ILogger CreateLogger(string categoryName) => new ListLogger(this, minimum);

    public void Dispose()
    {
    }

    private sealed class ListLogger(ListLoggerProvider provider, LogLevel minimum) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

        /// <summary>Log.</summary>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (this.IsEnabled(logLevel))
            {
                string message = formatter(state, exception) + (exception is null ? string.Empty : " " + exception);
                provider._messages.Enqueue(message);
                provider.Logged?.Invoke(message);
            }
        }
    }
}
