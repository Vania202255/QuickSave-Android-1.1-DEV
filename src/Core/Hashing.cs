using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace QuickSave.Core;

/// <summary>SHA-256 helpers. All hashes in QuickSave are lowercase hex SHA-256.</summary>
internal static class Hashing
{
    public static string Sha256Hex(byte[] data)
    {
        return Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    }

    public static string Sha256Hex(string text)
    {
        return Sha256Hex(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>Computes size and SHA-256 of a file using a single sequential read.</summary>
    public static FileStamp StampFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
        long size = stream.Length;
        byte[] hash = SHA256.HashData(stream);
        return new FileStamp(size, Convert.ToHexString(hash).ToLowerInvariant());
    }

    public static FileStamp StampBytes(byte[] data)
    {
        return new FileStamp(data.LongLength, Sha256Hex(data));
    }
}

internal readonly struct FileStamp
{
    public FileStamp(long size, string sha256)
    {
        this.Size = size;
        this.Sha256 = sha256;
    }

    public long Size { get; }

    public string Sha256 { get; }
}
