using System;
using QuickSave.Core;

namespace QuickSave.Core;

/// <summary>
/// Transitional host adapter that routes the existing SaveService lifecycle callbacks
/// through QuickSaveCore without moving save/load logic or changing SMAPI event ordering.
/// </summary>
internal sealed class SaveServiceLifecycleModule : IQuickSaveModule
{
    private readonly Action onGameLaunched;
    private readonly Action onSaveLoaded;
    private readonly Action onReturnedToTitle;
    private readonly QuickSaveModuleDescriptor descriptor = new QuickSaveModuleDescriptor(
        QuickSaveModuleIds.WorldSave,
        "Existing SaveService lifecycle bridge",
        QuickSaveModuleRegistry.CurrentContractVersion);
    private bool initialized;

    public QuickSaveModuleDescriptor Descriptor => this.descriptor;

    public SaveServiceLifecycleModule(
        Action onGameLaunched,
        Action onSaveLoaded,
        Action onReturnedToTitle)
    {
        this.onGameLaunched = onGameLaunched ?? throw new ArgumentNullException(nameof(onGameLaunched));
        this.onSaveLoaded = onSaveLoaded ?? throw new ArgumentNullException(nameof(onSaveLoaded));
        this.onReturnedToTitle = onReturnedToTitle ?? throw new ArgumentNullException(nameof(onReturnedToTitle));
    }

    public void Initialize(QuickSaveCoreContext context)
    {
        if (context == null)
            throw new ArgumentNullException(nameof(context));
        if (this.initialized)
            throw new InvalidOperationException("SaveService lifecycle bridge is already initialized.");
        this.initialized = true;
    }

    public void OnLifecycleEvent(QuickSaveLifecycleEvent lifecycleEvent)
    {
        if (!this.initialized)
            throw new InvalidOperationException("SaveService lifecycle bridge is not initialized.");

        switch (lifecycleEvent)
        {
            case QuickSaveLifecycleEvent.GameLaunched:
                this.onGameLaunched();
                break;
            case QuickSaveLifecycleEvent.SaveLoaded:
                this.onSaveLoaded();
                break;
            case QuickSaveLifecycleEvent.ReturnedToTitle:
                this.onReturnedToTitle();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(lifecycleEvent), lifecycleEvent, "Unsupported SaveService lifecycle event.");
        }
    }

    public void Shutdown()
    {
        this.initialized = false;
    }
}
