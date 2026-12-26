// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;

namespace LabRadio.Contracts;

/// <summary>The body of the health route of the writer host, in the JSON form of <see cref="RecordJson.Options"/>.</summary>
/// <param name="ModelServer">The state of the model server at the time of the request.</param>
public sealed record WriterHealthReply([property: JsonRequired] WriterModelState ModelServer)
{
    /// <summary>The health route of the writer host.</summary>
    public const string Route = "/health";
}

/// <summary>The state of the model server as the writer host sees it. On the wire each is its snake_case name.</summary>
public enum WriterModelState
{
    /// <summary>The health route of the model server answered 200.</summary>
    Ready,

    /// <summary>Any other answer, no connection or no answer in time.</summary>
    Unreachable,

    /// <summary>The writer host answers from the corpus only and asks no model server.</summary>
    NotUsed,
}
