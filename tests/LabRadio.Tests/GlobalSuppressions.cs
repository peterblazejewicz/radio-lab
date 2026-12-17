// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;

[assembly: SuppressMessage("Naming", "CA1716:Identifiers should not match keywords", Justification = "Shared is a Visual Basic keyword; the tests of the shared library are used from C# only.", Scope = "namespaceanddescendants", Target = "~N:LabRadio.Tests.Shared")]
