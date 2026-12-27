using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace QuickSave.Core;

/// <summary>
/// Process-wide log sink. Messages go to the SMAPI console (through a callback configured
/// by ModEntry) and to <c>QuickSaveAndroid_1.1/logs/quicksave.log</c>. Logging never throws:
/// a failed log write must not break a save or load.
/// </summary>
internal static class ModLog
{
    private const long MaxLogBytes = 2 * 1024 * 1024;
    private static readonly object Sync = new object();
    private static string? logPath;
    private static Action<string, int>? consoleSink;

    public static void Configure(string? path, Action<string, int> sink)
    {
        lock (Sync)
        {
            logPath = string.IsNullOrWhiteSpace(path) ? null : path;
            consoleSink = sink;
        }
    }

    public static void Info(string message)
    {
        Write(0, message);
    }

    public static void Warn(string message)
    {
        Write(1, message);
    }

    public static void Error(string message)
    {
        Write(2, message);
    }

    /// <summary>Writes an entry only when diagnostics are enabled; errors are always written.</summary>
    public static void Debug(bool enabled, string message)
    {
        if (enabled)
        {
            Write(0, message);
        }
    }

    private static void Write(int level, string message)
    {
        string line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + " [" + LevelName(level) + "] " + message;
        lock (Sync)
        {
            try
            {
                consoleSink?.Invoke(message, level);
            }
            catch
            {
                // never let a console sink failure break the caller
            }

            if (logPath == null)
            {
                return;
            }

            try
            {
                RotateIfNeeded();
                string? directory = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                using var stream = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: false);
            }
            catch
            {
                // file logging is best effort only
            }
        }
    }

    private static void RotateIfNeeded()
    {
        if (logPath == null)
        {
            return;
        }

        var info = new FileInfo(logPath);
        if (!info.Exists || info.Length < MaxLogBytes)
        {
            return;
        }

        string old = logPath + ".old";
        try
        {
            File.Move(logPath, old, overwrite: true);
        }
        catch
        {
            // if rotation fails we keep appending
        }
    }

    private static string LevelName(int level)
    {
        return level == 2 ? "ERROR" : level == 1 ? "WARN" : "INFO";
    }
}
