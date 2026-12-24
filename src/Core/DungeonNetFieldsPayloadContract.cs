using System;
using System.IO;
using System.Security.Cryptography;

namespace QuickSave.Core;

/// <summary>
/// Pure integrity and size contract for serialized NetFields full-state payloads.
/// The runtime codec is separate so this contract can be tested without game assemblies.
/// </summary>
internal static class DungeonNetFieldsPayloadContract
{
    public const string CurrentFormat = "netfields-full-v1";
    public const int MaximumPayloadBytes = 4 * 1024 * 1024;

    public static string ComputeSha256(byte[] bytes)
    {
        if (bytes == null) throw new ArgumentNullException(nameof(bytes));
        using (SHA256 sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
    }

    public static byte[] Validate(
        string format, string schema, string payload, string sha256, string context)
    {
        if (!string.Equals(format, CurrentFormat, StringComparison.Ordinal))
            throw new InvalidDataException("unsupported NetFields payload format at " + context);
        if (!IsSha256(schema) || !IsSha256(sha256))
            throw new InvalidDataException("NetFields schema or payload hash is invalid at " + context);
        if (string.IsNullOrWhiteSpace(payload))
            throw new InvalidDataException("NetFields payload is empty at " + context);

        byte[] bytes;
        try { bytes = Convert.FromBase64String(payload); }
        catch (FormatException ex)
        {
            throw new InvalidDataException("NetFields payload is not valid base64 at " + context, ex);
        }

        if (bytes.Length == 0 || bytes.Length > MaximumPayloadBytes)
            throw new InvalidDataException("NetFields payload size is outside the supported bounds at " + context);
        if (!string.Equals(ComputeSha256(bytes), sha256, StringComparison.Ordinal))
            throw new InvalidDataException("NetFields payload hash mismatch at " + context);
        return bytes;
    }

    public static bool IsSha256(string? value)
    {
        if (value == null || value.Length != 64)
            return false;
        foreach (char c in value)
            if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f'))
                return false;
        return true;
    }
}
