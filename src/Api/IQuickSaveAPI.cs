namespace QuickSave.API;

/// <summary>
/// Public compatibility API returned from <c>ModEntry.GetApi()</c>. The member names,
/// nested delegate types and marker event-argument interfaces intentionally match the
/// interface Farm Type Manager 1.26.1 requests through SMAPI's interface proxy
/// (<c>FarmTypeManager.IQuickSaveAPI</c> bound to UniqueID <c>DLX.QuickSave</c>).
/// </summary>
public interface IQuickSaveAPI : IDungeonCaptureDiagnosticsAPI
{
    /// <summary>Raised before the snapshot is taken. <see cref="IsSaving"/> is true while handlers run.</summary>
    event SavingDelegate SavingEvent;

    /// <summary>Raised after the snapshot has been serialized and the live world is restored. <see cref="IsSaving"/> is still true while handlers run.</summary>
    event SavedDelegate SavedEvent;

    /// <summary>Raised right before the restored world starts loading. <see cref="IsLoading"/> is true while handlers run.</summary>
    event LoadingDelegate LoadingEvent;

    /// <summary>Raised when a quick load completed or failed. <see cref="IsLoading"/> is false while handlers run.</summary>
    event LoadedDelegate LoadedEvent;

    /// <summary>True from the start of a quick save until its save lifecycle (including <see cref="SavedEvent"/>) finished.</summary>
    bool IsSaving { get; }

    /// <summary>True from just before a quick load starts until the loaded world is back in normal gameplay.</summary>
    bool IsLoading { get; }

    delegate void SavingDelegate(object sender, ISavingEventArgs e);

    delegate void SavedDelegate(object sender, ISavedEventArgs e);

    delegate void LoadingDelegate(object sender, ILoadingEventArgs e);

    delegate void LoadedDelegate(object sender, ILoadedEventArgs e);
}

/// <summary>Event arguments for <see cref="IQuickSaveAPI.SavingEvent"/>.</summary>
public interface ISavingEventArgs
{
}

/// <summary>Event arguments for <see cref="IQuickSaveAPI.SavedEvent"/>.</summary>
public interface ISavedEventArgs
{
}

/// <summary>Event arguments for <see cref="IQuickSaveAPI.LoadingEvent"/>.</summary>
public interface ILoadingEventArgs
{
}

/// <summary>Event arguments for <see cref="IQuickSaveAPI.LoadedEvent"/>.</summary>
public interface ILoadedEventArgs
{
}


/// <summary>Optional read-only event stream for the generated-floor snapshot pipeline.</summary>
public interface IDungeonCaptureDiagnosticsAPI
{
    event DungeonCaptureDelegate DungeonCaptureEvent;
    delegate void DungeonCaptureDelegate(object sender, IDungeonCaptureDiagnosticEventArgs e);
}

/// <summary>Metadata emitted while QuickSave captures and serializes the current generated floor.</summary>
public interface IDungeonCaptureDiagnosticEventArgs
{
    string CaptureId { get; }
    long Sequence { get; }
    string TimestampUtc { get; }
    string Stage { get; }
    string FloorName { get; }
    string CollectionName { get; }
    string RuntimeType { get; }
    string StableKey { get; }
    string Outcome { get; }
    string Reason { get; }
    string PayloadFormat { get; }
    int PayloadLength { get; }
    string PayloadSha256 { get; }
    int EntityIndex { get; }
    int EntityCount { get; }
}
