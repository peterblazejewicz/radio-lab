// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using LabRadio.Contracts;
using LabRadio.Shared.Storage;
using Microsoft.Agents.AI.Workflows;

namespace LabRadio.Director.Host.Programme;

/// <summary>
/// Identifies the build that wrote a checkpoint, compared for equality only: the workflow package matches a stored type by its name,
/// so it would restore the state of another build with members lost or changed and give no error.
/// </summary>
internal static class BuildStamp
{
    /// <summary>
    /// Gets the stamp of the running build: the module version ids of the director host, the contracts, the shared project and the
    /// workflow package. The compiler derives such an id from the source, while the informational version is equal for two builds of
    /// one version.
    /// </summary>
    public static string Current { get; } = string.Join(
        ',',
        new[] { typeof(BuildStamp), typeof(SegmentResult), typeof(AtomicFile), typeof(CheckpointInfo) }.Select(type => type.Module.ModuleVersionId));
}
