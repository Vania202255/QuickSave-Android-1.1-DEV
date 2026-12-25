using System;
using System.Collections.Generic;
using System.Threading;

namespace QuickSave.API;

/// <summary>Outcome of raising one lifecycle event.</summary>
public sealed class EventRaiseResult
{
    public int HandlerCount { get; set; }

    public List<string> Failures { get; } = new List<string>();

    public bool AnyFailed => this.Failures.Count > 0;

    public string FailureSummary => string.Join("; ", this.Failures);
}

/// <summary>
/// Thread-safe implementation of the QuickSave compatibility API. Every handler is
/// invoked individually: a failing handler never hides the other handlers and its error
/// is reported back so a save aborts before committing data that may be half-prepared.
/// </summary>
public sealed class QuickSaveApi : IQuickSaveAPI, IDungeonCaptureDiagnosticsAPI
{
    private readonly object sync = new object();
    private IQuickSaveAPI.SavingDelegate? saving;
    private IQuickSaveAPI.SavedDelegate? saved;
    private IQuickSaveAPI.LoadingDelegate? loading;
    private IQuickSaveAPI.LoadedDelegate? loaded;
    private IDungeonCaptureDiagnosticsAPI.DungeonCaptureDelegate? dungeonCapture;
    private volatile bool isSaving;
    private volatile bool isLoading;

    public event IQuickSaveAPI.SavingDelegate SavingEvent
    {
        add { lock (this.sync) { this.saving += value; } }
        remove { lock (this.sync) { this.saving -= value; } }
    }

    public event IQuickSaveAPI.SavedDelegate SavedEvent
    {
        add { lock (this.sync) { this.saved += value; } }
        remove { lock (this.sync) { this.saved -= value; } }
    }

    public event IQuickSaveAPI.LoadingDelegate LoadingEvent
    {
        add { lock (this.sync) { this.loading += value; } }
        remove { lock (this.sync) { this.loading -= value; } }
    }

    public event IQuickSaveAPI.LoadedDelegate LoadedEvent
    {
        add { lock (this.sync) { this.loaded += value; } }
        remove { lock (this.sync) { this.loaded -= value; } }
    }

    public event IDungeonCaptureDiagnosticsAPI.DungeonCaptureDelegate DungeonCaptureEvent
    {
        add { lock (this.sync) { this.dungeonCapture += value; } }
        remove { lock (this.sync) { this.dungeonCapture -= value; } }
    }

    public bool IsSaving => this.isSaving;

    public bool IsLoading => this.isLoading;

    public void SetSaving(bool value)
    {
        this.isSaving = value;
    }

    public void SetLoading(bool value)
    {
        this.isLoading = value;
    }

    public EventRaiseResult RaiseSaving()
    {
        IQuickSaveAPI.SavingDelegate? handlers;
        lock (this.sync)
        {
            handlers = this.saving;
        }

        return InvokeAll(handlers, new SavingEventArgs());
    }

    public EventRaiseResult RaiseSaved()
    {
        IQuickSaveAPI.SavedDelegate? handlers;
        lock (this.sync)
        {
            handlers = this.saved;
        }

        return InvokeAll(handlers, new SavedEventArgs());
    }

    public EventRaiseResult RaiseLoading()
    {
        IQuickSaveAPI.LoadingDelegate? handlers;
        lock (this.sync)
        {
            handlers = this.loading;
        }

        return InvokeAll(handlers, new LoadingEventArgs());
    }

    public EventRaiseResult RaiseLoaded()
    {
        IQuickSaveAPI.LoadedDelegate? handlers;
        lock (this.sync)
        {
            handlers = this.loaded;
        }

        return InvokeAll(handlers, new LoadedEventArgs());
    }

    internal void PublishDungeonCaptureEvent(DungeonCaptureDiagnosticEventArgs args)
    {
        IDungeonCaptureDiagnosticsAPI.DungeonCaptureDelegate? handlers;
        lock (this.sync)
            handlers = this.dungeonCapture;
        _ = InvokeAll(handlers, args);
    }

    public string DescribeHandlers()
    {
        lock (this.sync)
        {
            return "saving=" + (this.saving?.GetInvocationList().Length ?? 0) +
                   ", saved=" + (this.saved?.GetInvocationList().Length ?? 0) +
                   ", loading=" + (this.loading?.GetInvocationList().Length ?? 0) +
                   ", loaded=" + (this.loaded?.GetInvocationList().Length ?? 0);
        }
    }

    private static EventRaiseResult InvokeAll(Delegate? handlers, EventArgs args)
    {
        var result = new EventRaiseResult();
        if (handlers == null)
        {
            return result;
        }

        foreach (Delegate handler in handlers.GetInvocationList())
        {
            result.HandlerCount++;
            try
            {
                // Pass null as sender (conventional for API-forwarded events); the bound target is preserved by the delegate itself.
                handler.DynamicInvoke(null, args);
            }
            catch (Exception ex)
            {
                Exception root = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                result.Failures.Add(handler.Method.DeclaringType?.FullName + "." + handler.Method.Name + ": " + root.GetType().Name + ": " + root.Message);
            }
        }

        return result;
    }

    private sealed class SavingEventArgs : EventArgs, ISavingEventArgs
    {
    }

    private sealed class SavedEventArgs : EventArgs, ISavedEventArgs
    {
    }

    private sealed class LoadingEventArgs : EventArgs, ILoadingEventArgs
    {
    }

    private sealed class LoadedEventArgs : EventArgs, ILoadedEventArgs
    {
    }
}


internal sealed class DungeonCaptureDiagnosticEventArgs : EventArgs, IDungeonCaptureDiagnosticEventArgs
{
    internal DungeonCaptureDiagnosticEventArgs(string captureId, long sequence, string timestampUtc,
        string stage, string floorName, string collectionName, string runtimeType, string stableKey,
        string outcome, string reason, string payloadFormat, int payloadLength, string payloadSha256,
        int entityIndex, int entityCount)
    {
        this.CaptureId = captureId; this.Sequence = sequence; this.TimestampUtc = timestampUtc;
        this.Stage = stage; this.FloorName = floorName; this.CollectionName = collectionName;
        this.RuntimeType = runtimeType; this.StableKey = stableKey; this.Outcome = outcome;
        this.Reason = reason; this.PayloadFormat = payloadFormat; this.PayloadLength = payloadLength;
        this.PayloadSha256 = payloadSha256; this.EntityIndex = entityIndex; this.EntityCount = entityCount;
    }
    public string CaptureId { get; }
    public long Sequence { get; }
    public string TimestampUtc { get; }
    public string Stage { get; }
    public string FloorName { get; }
    public string CollectionName { get; }
    public string RuntimeType { get; }
    public string StableKey { get; }
    public string Outcome { get; }
    public string Reason { get; }
    public string PayloadFormat { get; }
    public int PayloadLength { get; }
    public string PayloadSha256 { get; }
    public int EntityIndex { get; }
    public int EntityCount { get; }
}
