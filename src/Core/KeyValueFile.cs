using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace QuickSave.Core;

/// <summary>
/// Line-based <c>key=value</c> text format used for QuickSave metadata, READY markers,
/// journals and sidecar manifests. Values are percent-escaped, so any string (including
/// paths, player names and newlines) survives a round trip. Keys are ASCII identifiers.
/// </summary>
internal static class KeyValueFile
{
    private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static string Escape(string? value)
    {
        return Uri.EscapeDataString(value ?? string.Empty);
    }

    public static string Unescape(string value)
    {
        return Uri.UnescapeDataString(value);
    }

    public static string Serialize(IReadOnlyDictionary<string, string> values)
    {
        var keys = new List<string>(values.Keys);
        keys.Sort(StringComparer.Ordinal);
        var builder = new StringBuilder();
        foreach (string key in keys)
        {
            ValidateKey(key);
            builder.Append(key).Append('=').Append(Escape(values[key])).Append('\n');
        }

        return builder.ToString();
    }

    public static byte[] SerializeToBytes(IReadOnlyDictionary<string, string> values)
    {
        return StrictUtf8.GetBytes(Serialize(values));
    }

    public static Dictionary<string, string> Parse(byte[] bytes)
    {
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException ex)
        {
            throw new FormatException("file is not valid UTF-8", ex);
        }

        return Parse(text);
    }

    public static Dictionary<string, string> Parse(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] lines = text.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index];
            if (line.EndsWith('\r'))
            {
                line = line.Substring(0, line.Length - 1);
            }

            if (line.Length == 0)
            {
                continue;
            }

            int separator = line.IndexOf('=');
            if (separator <= 0)
            {
                throw new FormatException("line " + (index + 1).ToString(CultureInfo.InvariantCulture) + " is not a key=value pair");
            }

            string key = line.Substring(0, separator);
            ValidateKey(key);
            string rawValue = line.Substring(separator + 1);
            if (result.ContainsKey(key))
            {
                throw new FormatException("duplicate key '" + key + "'");
            }

            try
            {
                result[key] = Uri.UnescapeDataString(rawValue);
            }
            catch (Exception ex)
            {
                throw new FormatException("invalid escape sequence for key '" + key + "'", ex);
            }
        }

        return result;
    }

    public static Dictionary<string, string> ReadFile(string path)
    {
        return Parse(File.ReadAllBytes(path));
    }

    /// <summary>Writes the file through a same-directory temp file, fsync and atomic rename.</summary>
    public static void WriteAtomic(string path, IReadOnlyDictionary<string, string> values)
    {
        FileOps.WriteAllBytesDurable(path, SerializeToBytes(values));
    }

    public static string Require(Dictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out string? value))
        {
            throw new FormatException("required key '" + key + "' is missing");
        }

        return value;
    }

    public static string Get(Dictionary<string, string> values, string key, string fallback = "")
    {
        return values.TryGetValue(key, out string? value) ? value : fallback;
    }

    public static int GetInt(Dictionary<string, string> values, string key, int fallback)
    {
        if (!values.TryGetValue(key, out string? value) || value.Length == 0)
        {
            return fallback;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            throw new FormatException("key '" + key + "' is not an integer");
        }

        return parsed;
    }

    public static long GetLong(Dictionary<string, string> values, string key, long fallback)
    {
        if (!values.TryGetValue(key, out string? value) || value.Length == 0)
        {
            return fallback;
        }

        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed))
        {
            throw new FormatException("key '" + key + "' is not an integer");
        }

        return parsed;
    }

    private static void ValidateKey(string key)
    {
        if (key.Length == 0)
        {
            throw new FormatException("empty key");
        }

        foreach (char c in key)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
            if (!ok)
            {
                throw new FormatException("invalid key '" + key + "'");
            }
        }
    }
}
