// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

namespace LabRadio.Tests.Support;

/// <summary>A cancellation of a type derived from <see cref="OperationCanceledException"/>, other than the task one.</summary>
internal sealed class DerivedCancellation() : OperationCanceledException("A derived cancellation.");
