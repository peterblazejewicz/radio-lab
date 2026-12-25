// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;

namespace LabRadio.Writer.Host.Model;

/// <summary>
/// A fault of the model call. Its message is fixed by its code and it has no inner exception, because telemetry writes both into spans
/// and the original can hold the address or the error body of the model server.
/// </summary>
/// <param name="code">The code of the reply: no answer (<c>model_unreachable</c>), a call that ended early (<c>model_timeout</c>) or any other fault (<c>model_error</c>).</param>
/// <param name="cause">The HTTP status or the type name of the original exception, for the log.</param>
internal sealed class ModelFaultException(WriteErrorCode code, string cause) : Exception(MessageFor(code))
{
    /// <summary>Gets the code of the reply.</summary>
    public WriteErrorCode Code { get; } = code;

    /// <summary>Gets the HTTP status or the type name of the original exception.</summary>
    public string Cause { get; } = cause;

    private static string MessageFor(WriteErrorCode code) => code switch
    {
        WriteErrorCode.ModelUnreachable => "The model server gave no answer.",
        WriteErrorCode.ModelTimeout => "The model call ended before its limit with no answer.",
        WriteErrorCode.ModelError => "The model server gave an error or an unreadable reply.",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code.ToString()),
    };
}
