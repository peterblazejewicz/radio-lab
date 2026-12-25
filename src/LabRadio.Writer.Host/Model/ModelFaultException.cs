// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Writer.Host.Model;

/// <summary>The kind of a fault of the model call.</summary>
internal enum ModelFaultKind
{
    /// <summary>No connection, or it broke before the reply was complete.</summary>
    Unreachable,

    /// <summary>The call ended with no answer although its caller did not end it.</summary>
    Timeout,

    /// <summary>An HTTP error status, a reply that does not parse, or any other fault.</summary>
    Error,
}

/// <summary>
/// A fault of the model call. Its message is fixed by its kind and it has no inner exception, because telemetry writes both into spans
/// and the original can hold the address or the error body of the model server.
/// </summary>
/// <param name="kind">The kind.</param>
/// <param name="cause">The HTTP status or the type name of the original exception, for the log.</param>
internal sealed class ModelFaultException(ModelFaultKind kind, string cause) : Exception(MessageFor(kind))
{
    /// <summary>Gets the kind.</summary>
    public ModelFaultKind Kind { get; } = kind;

    /// <summary>Gets the HTTP status or the type name of the original exception.</summary>
    public string Cause { get; } = cause;

    private static string MessageFor(ModelFaultKind kind) => kind switch
    {
        ModelFaultKind.Unreachable => "The model server gave no answer.",
        ModelFaultKind.Timeout => "The model call ended before its limit with no answer.",
        _ => "The model server gave an error or an unreadable reply.",
    };
}
