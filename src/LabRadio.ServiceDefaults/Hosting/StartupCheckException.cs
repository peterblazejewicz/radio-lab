// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.ServiceDefaults.Hosting;

/// <summary>
/// A start-up check failed (for example the asset check). The message names the key or the file, never a secret value
/// or a path; <see cref="StartupExit"/> logs it and exits with code 78.
/// </summary>
public sealed class StartupCheckException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="StartupCheckException"/> class.</summary>
    public StartupCheckException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="StartupCheckException"/> class.</summary>
    /// <param name="message">The failure; names the key or the file only.</param>
    public StartupCheckException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="StartupCheckException"/> class.</summary>
    /// <param name="message">The failure; names the key or the file only.</param>
    /// <param name="innerException">The cause.</param>
    public StartupCheckException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Fails the start-up check when there is a failure.</summary>
    /// <param name="failures">The failures; each names the key or the file only.</param>
    /// <exception cref="StartupCheckException">There is a failure; the message holds all of them on one line.</exception>
    public static void ThrowIfAny(IReadOnlyCollection<string> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        if (failures.Count > 0)
        {
            throw new StartupCheckException(string.Join(" ", failures));
        }
    }
}
