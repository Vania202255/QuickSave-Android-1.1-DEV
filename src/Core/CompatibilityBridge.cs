using System;
using System.Collections.Generic;

namespace QuickSave.Core;

/// <summary>
/// Versioned, opt-in compatibility contract. Adapters may observe and export their own
/// state, but must not mutate another mod's live objects or invoke its private methods.
/// </summary>
internal interface IQuickSaveCompatibilityAdapter
{
    string Id { get; }
    int ProtocolVersion { get; }
    bool IsAvailable { get; }
    CompatibilitySnapshot Capture();
}

internal sealed class CompatibilitySnapshot
{
    public string AdapterId { get; set; } = string.Empty;
    public int ProtocolVersion { get; set; }
    public string Status { get; set; } = "unavailable";
    public string Details { get; set; } = string.Empty;
    public Dictionary<string, string> Metadata { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// Initial adapter registry. Detection is observational only; FTM sidecars continue to use
/// the existing Saving/Loading lifecycle. SVE and Grandpa's Farm are content packs and are
/// not treated as independent save-state providers unless they expose an explicit contract.
/// </summary>
internal sealed class CompatibilityBridge
{
    public const int ProtocolVersion = 1;
    private readonly List<IQuickSaveCompatibilityAdapter> adapters = new List<IQuickSaveCompatibilityAdapter>();

    public void Register(IQuickSaveCompatibilityAdapter adapter)
    {
        if (adapter == null) throw new ArgumentNullException(nameof(adapter));
        if (adapter.ProtocolVersion != ProtocolVersion)
            throw new InvalidOperationException("Unsupported QuickSave adapter protocol version for " + adapter.Id);
        if (this.adapters.Exists(a => string.Equals(a.Id, adapter.Id, StringComparison.Ordinal)))
            throw new InvalidOperationException("Duplicate QuickSave adapter ID: " + adapter.Id);
        this.adapters.Add(adapter);
    }

    public IReadOnlyList<CompatibilitySnapshot> Capture()
    {
        var results = new List<CompatibilitySnapshot>();
        foreach (IQuickSaveCompatibilityAdapter adapter in this.adapters)
        {
            try
            {
                CompatibilitySnapshot snapshot = adapter.Capture();
                if (snapshot == null)
                    throw new InvalidOperationException("adapter returned a null snapshot");
                results.Add(snapshot);
            }
            catch (Exception ex)
            {
                results.Add(new CompatibilitySnapshot
                {
                    AdapterId = adapter.Id,
                    ProtocolVersion = adapter.ProtocolVersion,
                    Status = "error",
                    Details = ex.GetType().Name + ": " + ex.Message
                });
            }
        }
        return results;
    }
}
