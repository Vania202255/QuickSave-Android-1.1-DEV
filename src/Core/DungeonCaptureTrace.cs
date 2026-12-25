using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using QuickSave.API;

namespace QuickSave.Core;

internal sealed class DungeonCaptureTrace
{
    private readonly QuickSaveApi api;
    private readonly string captureId = Guid.NewGuid().ToString("N");
    private long sequence;

    public DungeonCaptureTrace(QuickSaveApi api) => this.api = api ?? throw new ArgumentNullException(nameof(api));

    public void Emit(string stage, string? floorName = null, string? collectionName = null,
        string? runtimeType = null, string? stableKey = null, string outcome = "INFO",
        string? reason = null, string? payloadFormat = null, int payloadLength = -1,
        string? payloadSha256 = null, int entityIndex = -1, int entityCount = -1)
    {
        try
        {
            var args = new DungeonCaptureDiagnosticEventArgs(this.captureId,
                Interlocked.Increment(ref this.sequence),
                DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                Clean(stage, 128), Clean(floorName, 512), Clean(collectionName, 256),
                Clean(runtimeType, 512), Clean(stableKey, 1024), Clean(outcome, 64),
                Clean(reason, 1024), Clean(payloadFormat, 64), payloadLength,
                Clean(payloadSha256, 128), entityIndex, entityCount);
            this.api.PublishDungeonCaptureEvent(args);
        }
        catch { /* Diagnostics must never affect snapshot creation. */ }
    }

    public static string Sha256(string value) => Sha256(Encoding.UTF8.GetBytes(value ?? string.Empty));
    public static string Sha256(byte[] value)
    {
        using SHA256 sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(value)).Replace("-", string.Empty).ToLowerInvariant();
    }

    private static string Clean(string? value, int limit)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        string clean = value.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
        return clean.Length <= limit ? clean : clean.Substring(0, limit) + "[truncated]";
    }
}
