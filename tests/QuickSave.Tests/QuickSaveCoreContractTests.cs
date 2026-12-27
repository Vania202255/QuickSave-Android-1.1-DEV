using System;
using System.Collections.Generic;
using QuickSave.Core;

namespace QuickSave.Tests;

internal static class QuickSaveCoreContractTests
{
    private sealed class ModuleStub : IQuickSaveModule
    {
        public QuickSaveModuleDescriptor Descriptor { get; }
        public List<string> Events { get; }
        public string Name { get; }
        public bool ThrowOnInitialize { get; set; }
        public bool ThrowOnLifecycle { get; set; }
        public bool ThrowOnShutdown { get; set; }

        public ModuleStub(string id, List<string> events, params string[] dependencies)
        {
            Name = id;
            Events = events;
            Descriptor = new QuickSaveModuleDescriptor(id, id, QuickSaveModuleRegistry.CurrentContractVersion, dependencies);
        }

        public void Initialize(QuickSaveCoreContext context)
        {
            Events.Add("init:" + Name);
            if (ThrowOnInitialize) throw new InvalidOperationException("injected init failure");
        }

        public void OnLifecycleEvent(QuickSaveLifecycleEvent lifecycleEvent)
        {
            Events.Add("event:" + Name + ":" + lifecycleEvent);
            if (ThrowOnLifecycle) throw new InvalidOperationException("injected lifecycle failure");
        }

        public void Shutdown()
        {
            Events.Add("stop:" + Name);
            if (ThrowOnShutdown) throw new InvalidOperationException("injected shutdown failure");
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("core registry rejects duplicate IDs and unsupported contract versions", DuplicateAndVersionGuards);
        run("core registry orders dependencies deterministically", DependencyOrder);
        run("core registry rejects missing dependencies and cycles", DependencyFailures);
        run("core initialization failure rolls back initialized modules in reverse order", InitializationRollback);
        run("core lifecycle dispatch reports structured failures without skipping peers", LifecycleDispatch);
        run("error reporter failures do not interrupt lifecycle dispatch", LifecycleReporterFailure);
        run("core shutdown is reverse ordered and idempotent", ShutdownOrder);
        run("operation result enforces structured error and terminal state invariants", OperationResultInvariants);
        run("module descriptor validates stable identifiers and dependencies", DescriptorValidation);
    }

    private static QuickSaveCoreContext Context(List<string> errors) =>
        new QuickSaveCoreContext((id, error) => errors.Add(id + ":" + error.Code));

    private static void DuplicateAndVersionGuards()
    {
        var events = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        registry.Register(new ModuleStub("world-save", events));
        bool duplicate = false;
        try { registry.Register(new ModuleStub("world-save", events)); }
        catch (InvalidOperationException) { duplicate = true; }
        if (!duplicate) throw new Exception("duplicate module ID was accepted");

        bool version = false;
        try
        {
            registry.Register(new IQuickSaveModuleStub(new QuickSaveModuleDescriptor(
                "integrity", "integrity", QuickSaveModuleRegistry.CurrentContractVersion + 1)));
        }
        catch (NotSupportedException) { version = true; }
        if (!version) throw new Exception("unsupported module contract version was accepted");
    }

    private sealed class IQuickSaveModuleStub : IQuickSaveModule
    {
        public QuickSaveModuleDescriptor Descriptor { get; }
        public IQuickSaveModuleStub(QuickSaveModuleDescriptor descriptor) { Descriptor = descriptor; }
        public void Initialize(QuickSaveCoreContext context) { }
        public void OnLifecycleEvent(QuickSaveLifecycleEvent lifecycleEvent) { }
        public void Shutdown() { }
    }

    private static void DependencyOrder()
    {
        var events = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        registry.Register(new ModuleStub("entity", events, "dungeon"));
        registry.Register(new ModuleStub("world-save", events));
        registry.Register(new ModuleStub("dungeon", events, "world-save"));
        var core = new QuickSaveCore(registry, Context(new List<string>()));
        if (!core.Initialize().Succeeded) throw new Exception("core initialization failed");
        string actual = string.Join(",", core.ModuleOrder);
        if (actual != "world-save,dungeon,entity") throw new Exception("unexpected deterministic module order: " + actual);
    }

    private static void DependencyFailures()
    {
        var events = new List<string>();
        var missing = new QuickSaveModuleRegistry();
        missing.Register(new ModuleStub("entity", events, "dungeon"));
        QuickSaveOperationResult missingResult = new QuickSaveCore(missing, Context(new List<string>())).Initialize();
        if (missingResult.Succeeded || missingResult.Error?.Code != QuickSaveErrorCode.MissingDependency)
            throw new Exception("missing dependency was not reported with a stable code");

        var cyclic = new QuickSaveModuleRegistry();
        cyclic.Register(new ModuleStub("world-save", events, "transaction"));
        cyclic.Register(new ModuleStub("transaction", events, "world-save"));
        QuickSaveOperationResult cycleResult = new QuickSaveCore(cyclic, Context(new List<string>())).Initialize();
        if (cycleResult.Succeeded || cycleResult.Error?.Code != QuickSaveErrorCode.DependencyCycle)
            throw new Exception("dependency cycle was not reported with a stable code");
    }

    private static void InitializationRollback()
    {
        var events = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        registry.Register(new ModuleStub("world-save", events));
        var second = new ModuleStub("transaction", events, "world-save") { ThrowOnInitialize = true };
        registry.Register(second);
        QuickSaveOperationResult result = new QuickSaveCore(registry, Context(new List<string>())).Initialize();
        if (result.Succeeded || result.Error?.Code != QuickSaveErrorCode.ModuleInitializationFailed)
            throw new Exception("initialization failure was not returned");
        if (string.Join(",", events) != "init:world-save,init:transaction,stop:transaction,stop:world-save")
            throw new Exception("partially initialized and prior modules were not rolled back in reverse order: " + string.Join(",", events));
    }

    private static void LifecycleDispatch()
    {
        var events = new List<string>();
        var errors = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        var first = new ModuleStub("world-save", events);
        var second = new ModuleStub("transaction", events, "world-save") { ThrowOnLifecycle = true };
        var third = new ModuleStub("integrity", events, "transaction");
        registry.Register(third);
        registry.Register(second);
        registry.Register(first);
        var core = new QuickSaveCore(registry, Context(errors));
        if (!core.Initialize().Succeeded) throw new Exception("core initialization failed");
        QuickSaveOperationResult result = core.DispatchLifecycle(QuickSaveLifecycleEvent.GameLaunched);
        if (result.Succeeded || result.Error?.Code != QuickSaveErrorCode.ModuleLifecycleFailed)
            throw new Exception("lifecycle exception was not structured");
        if (events.FindAll(value => value.StartsWith("event:", StringComparison.Ordinal)).Count != 3)
            throw new Exception("one module failure prevented dispatch to later modules");
        if (errors.Count != 1 || !errors[0].Contains("transaction:ModuleLifecycleFailed", StringComparison.Ordinal))
            throw new Exception("module error reporter did not receive exact failure");
    }

    private static void LifecycleReporterFailure()
    {
        var events = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        var first = new ModuleStub("world-save", events);
        var second = new ModuleStub("transaction", events, "world-save") { ThrowOnLifecycle = true };
        var third = new ModuleStub("integrity", events, "transaction");
        registry.Register(third);
        registry.Register(second);
        registry.Register(first);
        var context = new QuickSaveCoreContext((id, error) =>
            throw new InvalidOperationException("injected reporter failure"));
        var core = new QuickSaveCore(registry, context);
        if (!core.Initialize().Succeeded) throw new Exception("core initialization failed");

        QuickSaveOperationResult result = core.DispatchLifecycle(QuickSaveLifecycleEvent.GameLaunched);
        if (result.Succeeded || result.Error?.Code != QuickSaveErrorCode.ModuleLifecycleFailed)
            throw new Exception("original lifecycle failure was not preserved");
        if (events.FindAll(value => value.StartsWith("event:", StringComparison.Ordinal)).Count != 3)
            throw new Exception("reporter failure interrupted dispatch to later modules");
    }

    private static void ShutdownOrder()
    {
        var events = new List<string>();
        var registry = new QuickSaveModuleRegistry();
        registry.Register(new ModuleStub("entity", events, "dungeon"));
        registry.Register(new ModuleStub("world-save", events));
        registry.Register(new ModuleStub("dungeon", events, "world-save"));
        var core = new QuickSaveCore(registry, Context(new List<string>()));
        if (!core.Initialize().Succeeded) throw new Exception("core initialization failed");
        if (!core.Shutdown().Succeeded) throw new Exception("core shutdown failed");
        if (!core.Shutdown().Succeeded) throw new Exception("second shutdown should be idempotent");
        string tail = string.Join(",", events.GetRange(events.Count - 3, 3));
        if (tail != "stop:entity,stop:dungeon,stop:world-save")
            throw new Exception("shutdown order was not reverse dependency order: " + tail);
    }

    private static void OperationResultInvariants()
    {
        try { QuickSaveOperationResult.Success(); }
        catch { throw new Exception("valid success result rejected"); }

        bool rejectedNullError = false;
        try { QuickSaveOperationResult.Failure(null!); }
        catch (ArgumentNullException) { rejectedNullError = true; }
        if (!rejectedNullError) throw new Exception("null failure error was accepted");

        bool rejectedSuccessfulFailedState = false;
        try { QuickSaveOperationResult.Success(QuickSaveOperationState.Failed); }
        catch (ArgumentException) { rejectedSuccessfulFailedState = true; }
        if (!rejectedSuccessfulFailedState) throw new Exception("successful result accepted a Failed state");

        bool rejectedFailureInProgressState = false;
        try
        {
            QuickSaveOperationResult.Failure(
                new QuickSaveError(QuickSaveErrorCode.InternalFailure, "test"),
                QuickSaveOperationState.Capturing);
        }
        catch (ArgumentException) { rejectedFailureInProgressState = true; }
        if (!rejectedFailureInProgressState) throw new Exception("failed result accepted a non-terminal state");

        QuickSaveOperationResult rejected = QuickSaveOperationResult.Failure(
            new QuickSaveError(QuickSaveErrorCode.PreflightRejected, "rejected"),
            QuickSaveOperationState.Rejected);
        if (rejected.Succeeded || rejected.State != QuickSaveOperationState.Rejected)
            throw new Exception("valid Rejected result was not preserved");

        QuickSaveOperationResult rolledBack = QuickSaveOperationResult.Failure(
            new QuickSaveError(QuickSaveErrorCode.TransactionFailure, "rolled back"),
            QuickSaveOperationState.RolledBack);
        if (rolledBack.Succeeded || rolledBack.State != QuickSaveOperationState.RolledBack)
            throw new Exception("valid RolledBack result was not preserved");
    }

    private static void DescriptorValidation()
    {
        bool badId = false;
        try { new QuickSaveModuleDescriptor("World_Save", "bad", 1); }
        catch (ArgumentException) { badId = true; }
        if (!badId) throw new Exception("noncanonical module ID was accepted");

        bool selfDependency = false;
        try { new QuickSaveModuleDescriptor("world-save", "bad", 1, new[] { "world-save" }); }
        catch (ArgumentException) { selfDependency = true; }
        if (!selfDependency) throw new Exception("self dependency was accepted");
    }
}
