// SPDX-FileCopyrightText: The radio-lab contributors
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using System.Text;

namespace LabRadio.ServiceDefaults.Authentication;

/// <summary>The comparison of a presented secret with the expected one.</summary>
public static class SecretCompare
{
    /// <summary>Compares two secrets by their SHA-256 hashes in fixed time, so the time taken does not tell where the two differ.</summary>
    /// <param name="presented">The secret to check.</param>
    /// <param name="expected">The secret it must equal.</param>
    /// <returns>True when the two are equal.</returns>
    public static bool FixedTimeEquals(string presented, string expected) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(presented)), SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
