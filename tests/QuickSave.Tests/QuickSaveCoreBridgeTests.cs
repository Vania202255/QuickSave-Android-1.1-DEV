using System;
using System.Collections.Generic;
using QuickSave.Core;

namespace QuickSave.Tests;

internal static class QuickSaveCoreBridgeTests
{
    public static void Register(Action<string, Action> run)
    {
        run("QuickSaveCore routes lifecycle events through the existing SaveService bridge exactly once", LifecycleCallbacksAreForwardedExactlyOnce);
        run("SaveService lifecycle bridge rejects dispatch outside its initialized lifetime", BridgeRequiresInitialization);
    }

    private static void LifecycleCallbacksAreForwardedExactlyOnce()
    {
        var calls = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        registry.Register(new SaveServiceLifecycleModule(
            () => calls.Add("game-launched"),
            () => calls.Add("save-loaded"),
            () => calls.Add("returned-to-title")));
        var core = new QuickSaveCore(registry, new QuickSaveCoreContext((_, __) => { }));

        QuickSaveOperationResult initialized = core.Initialize();
        if (!initialized.Succeeded)
            throw new Exception("core failed to initialize the SaveService lifecycle bridge");

        if (!core.DispatchLifecycle(QuickSaveLifecycleEvent.GameLaunched).Succeeded
            || !core.DispatchLifecycle(QuickSaveLifecycleEvent.SaveLoaded).Succeeded
            || !core.DispatchLifecycle(QuickSaveLifecycleEvent.ReturnedToTitle).Succeeded)
            throw new Exception("a supported lifecycle event failed");

        string actual = string.Join(",", calls);
        if (actual != "game-launched,save-loaded,returned-to-title")
            throw new Exception("lifecycle callbacks were skipped, duplicated, or reordered: " + actual);

        if (!core.Shutdown().Succeeded)
            throw new Exception("core failed to shut down the lifecycle bridge");
    }

    private static void BridgeRequiresInitialization()
    {
        var bridge = new SaveServiceLifecycleModule(() => { }, () => { }, () => { });
        bool rejected = false;
        try { bridge.OnLifecycleEvent(QuickSaveLifecycleEvent.GameLaunched); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected)
            throw new Exception("bridge accepted an event before initialization");

        bridge.Initialize(new QuickSaveCoreContext((_, __) => { }));
        bridge.Shutdown();

        rejected = false;
        try { bridge.OnLifecycleEvent(QuickSaveLifecycleEvent.SaveLoaded); }
        catch (InvalidOperationException) { rejected = true; }
        if (!rejected)
            throw new Exception("bridge accepted an event after shutdown");
    }
}
