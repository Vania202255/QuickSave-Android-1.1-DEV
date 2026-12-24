using System;
using System.IO;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Text;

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
        long maximumBase64Length = ((MaximumPayloadBytes + 2L) / 3L) * 4L;
        if (payload.Length > maximumBase64Length)
            throw new InvalidDataException("NetFields base64 payload exceeds the supported size before decoding at " + context);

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

    public static void ValidateEmbeddedTypeNames(byte[] bytes, HashSet<string> allowedTypeNames)
    {
        if (bytes == null) throw new ArgumentNullException(nameof(bytes));
        if (allowedTypeNames == null) throw new ArgumentNullException(nameof(allowedTypeNames));

        // Netcode writes Type.FullName values using BinaryWriter.Write(string). Scan every
        // possible 7-bit string boundary and reject type-shaped strings not present in the
        // factory-created NetFields graph before ReadFull can resolve/instantiate them.
        for (int index = 0; index < bytes.Length; index++)
        {
            if (!TryRead7BitLength(bytes, index, out int length, out int prefixLength)
                || length <= 0 || length > 512 || index + prefixLength + length > bytes.Length)
                continue;
            string candidate = Encoding.UTF8.GetString(bytes, index + prefixLength, length);
            if (!LooksLikeTypeName(candidate))
                continue;
            if (!allowedTypeNames.Contains(candidate))
                throw new NotSupportedException("NetFields payload contains a type outside the factory allow-list: " + candidate);
        }
    }

    private static bool TryRead7BitLength(byte[] bytes, int offset, out int value, out int bytesRead)
    {
        value = 0;
        bytesRead = 0;
        int shift = 0;
        while (shift < 35 && offset + bytesRead < bytes.Length)
        {
            byte current = bytes[offset + bytesRead++];
            value |= (current & 0x7F) << shift;
            if ((current & 0x80) == 0)
                return true;
            shift += 7;
        }
        return false;
    }

    private static bool LooksLikeTypeName(string value)
    {
        if (value.Length < 4 || value.Length > 512 || value.IndexOf('.') < 0)
            return false;
        foreach (char c in value)
            if (!(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '+' || c == '`' || c == '[' || c == ']'))
                return false;
        return true;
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
