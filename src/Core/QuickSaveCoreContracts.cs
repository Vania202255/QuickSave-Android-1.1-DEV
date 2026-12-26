using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace QuickSave.Core;

/// <summary>Stable IDs for the seven specialized QuickSave subsystems.</summary>
internal static class QuickSaveModuleIds
{
    public const string WorldSave = "world-save";
    public const string FtmIntegration = "ftm-integration";
    public const string Dungeon = "dungeon";
    public const string Entity = "entity";
    public const string Integrity = "integrity";
    public const string Transaction = "transaction";
    public const string Diagnostics = "diagnostics";

    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(new[]
    {
        WorldSave, FtmIntegration, Dungeon, Entity, Integrity, Transaction, Diagnostics
    });
}

internal enum QuickSaveCoreState
{
    Created,
    Initializing,
    Ready,
    Faulted,
    ShuttingDown,
    Stopped
}

internal enum QuickSaveLifecycleEvent
{
    GameLaunched,
    SaveLoaded,
    ReturnedToTitle
}

internal enum QuickSaveOperationKind
{
    Save,
    Load,
    Recovery,
    Validation
}

internal enum QuickSaveOperationState
{
    Created,
    Preflight,
    Capturing,
    Staging,
    Validating,
    Committing,
    Restoring,
    Verifying,
    Completed,
    Rejected,
    Failed,
    RolledBack
}

internal enum QuickSaveErrorCode
{
    None,
    InvalidArgument,
    DuplicateModule,
    MissingDependency,
    DependencyCycle,
    UnsupportedContractVersion,
    InvalidCoreState,
    ModuleInitializationFailed,
    ModuleLifecycleFailed,
    ModuleShutdownFailed,
    PreflightRejected,
    IntegrityFailure,
    TransactionFailure,
    UnsupportedState,
    InternalFailure
}

/// <summary>Stable machine-readable error. Human-readable text is diagnostic, not a control-flow key.</summary>
internal sealed class QuickSaveError
{
    public QuickSaveErrorCode Code { get; }
    public string Message { get; }
    public string? ModuleId { get; }
    public string? Stage { get; }
    public bool Retryable { get; }

    public QuickSaveError(QuickSaveErrorCode code, string message, string? moduleId = null,
        string? stage = null, bool retryable = false)
    {
        if (code == QuickSaveErrorCode.None)
            throw new ArgumentException("An error must have a non-zero error code.", nameof(code));
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("An error message is required.", nameof(message));
        Code = code;
        Message = message;
        ModuleId = moduleId;
        Stage = stage;
        Retryable = retryable;
    }
}

/// <summary>Immutable identity and intent for one coordinated operation.</summary>
internal sealed class QuickSaveOperationContext
{
    public string OperationId { get; }
    public QuickSaveOperationKind Kind { get; }
    public DateTimeOffset StartedAtUtc { get; }
    public string Source { get; }

    public QuickSaveOperationContext(string operationId, QuickSaveOperationKind kind,
        DateTimeOffset startedAtUtc, string source)
    {
        if (string.IsNullOrWhiteSpace(operationId))
            throw new ArgumentException("Operation ID is required.", nameof(operationId));
        if (string.IsNullOrWhiteSpace(source))
            throw new ArgumentException("Operation source is required.", nameof(source));
        OperationId = operationId;
        Kind = kind;
        StartedAtUtc = startedAtUtc;
        Source = source;
    }
}

/// <summary>Common result envelope; callers must inspect Code/state, not parse Message.</summary>
internal sealed class QuickSaveOperationResult
{
    public bool Succeeded { get; }
    public QuickSaveOperationState State { get; }
    public QuickSaveError? Error { get; }

    private QuickSaveOperationResult(bool succeeded, QuickSaveOperationState state, QuickSaveError? error)
    {
        if (succeeded && error != null)
            throw new ArgumentException("A successful result cannot contain an error.", nameof(error));
        if (succeeded && state != QuickSaveOperationState.Completed)
            throw new ArgumentException("A successful result must be in the Completed state.", nameof(state));
        if (!succeeded && error == null)
            throw new ArgumentException("A failed result must contain a structured error.", nameof(error));
        if (!succeeded && state != QuickSaveOperationState.Rejected
            && state != QuickSaveOperationState.Failed
            && state != QuickSaveOperationState.RolledBack)
            throw new ArgumentException("A failed result must be Rejected, Failed or RolledBack.", nameof(state));
        Succeeded = succeeded;
        State = state;
        Error = error;
    }

    public static QuickSaveOperationResult Success(QuickSaveOperationState state = QuickSaveOperationState.Completed) =>
        new QuickSaveOperationResult(true, state, null);

    public static QuickSaveOperationResult Failure(QuickSaveError error, QuickSaveOperationState state = QuickSaveOperationState.Failed) =>
        new QuickSaveOperationResult(false, state, error ?? throw new ArgumentNullException(nameof(error)));
}

/// <summary>Versioned metadata describing a module and its initialization dependencies.</summary>
internal sealed class QuickSaveModuleDescriptor
{
    public string Id { get; }
    public string DisplayName { get; }
    public int ContractVersion { get; }
    public IReadOnlyList<string> Dependencies { get; }

    public QuickSaveModuleDescriptor(string id, string displayName, int contractVersion,
        IEnumerable<string>? dependencies = null)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Any(ch => !(char.IsLower(ch) || char.IsDigit(ch) || ch == '-')))
            throw new ArgumentException("Module ID must use lowercase letters, digits and hyphens.", nameof(id));
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Module display name is required.", nameof(displayName));
        if (contractVersion <= 0)
            throw new ArgumentOutOfRangeException(nameof(contractVersion));
        string[] deps = (dependencies ?? Array.Empty<string>()).ToArray();
        if (deps.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Module dependencies cannot contain blank IDs.", nameof(dependencies));
        if (deps.Distinct(StringComparer.Ordinal).Count() != deps.Length)
            throw new ArgumentException("Module dependencies cannot contain duplicates.", nameof(dependencies));
        if (deps.Contains(id, StringComparer.Ordinal))
            throw new ArgumentException("A module cannot depend on itself.", nameof(dependencies));
        Id = id;
        DisplayName = displayName;
        ContractVersion = contractVersion;
        Dependencies = new ReadOnlyCollection<string>(deps);
    }
}

/// <summary>Small host context; deliberately contains no SMAPI or Stardew runtime objects.</summary>
internal sealed class QuickSaveCoreContext
{
    private readonly Action<string, QuickSaveError> reportError;

    public QuickSaveCoreContext(Action<string, QuickSaveError> reportError)
    {
        this.reportError = reportError ?? throw new ArgumentNullException(nameof(reportError));
    }

    public void ReportError(string moduleId, QuickSaveError error)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
            throw new ArgumentException("Module ID is required.", nameof(moduleId));
        reportError(moduleId, error ?? throw new ArgumentNullException(nameof(error)));
    }
}

/// <summary>
/// Module boundary for all seven subsystems. Implementations exchange only versioned
/// contracts and must not directly depend on another module's implementation.
/// </summary>
internal interface IQuickSaveModule
{
    QuickSaveModuleDescriptor Descriptor { get; }
    void Initialize(QuickSaveCoreContext context);
    void OnLifecycleEvent(QuickSaveLifecycleEvent lifecycleEvent);
    void Shutdown();
}

/// <summary>Registers modules and produces a deterministic dependency-safe initialization order.</summary>
internal sealed class QuickSaveModuleRegistry
{
    public const int CurrentContractVersion = 1;
    private readonly Dictionary<string, IQuickSaveModule> modules = new Dictionary<string, IQuickSaveModule>(StringComparer.Ordinal);
    private bool sealedRegistry;

    public int Count => modules.Count;

    public void Register(IQuickSaveModule module)
    {
        if (module == null) throw new ArgumentNullException(nameof(module));
        if (sealedRegistry)
            throw new InvalidOperationException("The module registry is sealed after initialization begins.");
        QuickSaveModuleDescriptor descriptor = module.Descriptor
            ?? throw new InvalidOperationException("A module must provide a descriptor.");
        if (descriptor.ContractVersion != CurrentContractVersion)
            throw new NotSupportedException("Unsupported contract version " + descriptor.ContractVersion + " for module " + descriptor.Id + ".");
        if (modules.ContainsKey(descriptor.Id))
            throw new InvalidOperationException("Duplicate module ID: " + descriptor.Id + ".");
        modules.Add(descriptor.Id, module);
    }

    public IReadOnlyList<IQuickSaveModule> SealAndGetInitializationOrder()
    {
        if (sealedRegistry)
            throw new InvalidOperationException("The module registry has already been sealed.");

        foreach (IQuickSaveModule module in modules.Values)
        {
            foreach (string dependency in module.Descriptor.Dependencies)
            {
                if (!modules.ContainsKey(dependency))
                    throw new MissingMemberException("Module " + module.Descriptor.Id + " requires missing module " + dependency + ".");
            }
        }

        var ordered = new List<IQuickSaveModule>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        Action<string> visit = null!;
        visit = id =>
        {
            if (visited.Contains(id)) return;
            if (!visiting.Add(id))
                throw new InvalidOperationException("Module dependency cycle detected at " + id + ".");
            IQuickSaveModule module = modules[id];
            foreach (string dependency in module.Descriptor.Dependencies.OrderBy(value => value, StringComparer.Ordinal))
                visit(dependency);
            visiting.Remove(id);
            visited.Add(id);
            ordered.Add(module);
        };

        foreach (string id in modules.Keys.OrderBy(value => value, StringComparer.Ordinal))
            visit(id);

        sealedRegistry = true;
        return new ReadOnlyCollection<IQuickSaveModule>(ordered);
    }
}

/// <summary>Central coordinator for module lifecycle; it owns ordering, not game-state serialization.</summary>
internal sealed class QuickSaveCore
{
    private readonly QuickSaveModuleRegistry registry;
    private readonly QuickSaveCoreContext context;
    private readonly List<IQuickSaveModule> initialized = new List<IQuickSaveModule>();
    private IReadOnlyList<IQuickSaveModule> ordered = Array.Empty<IQuickSaveModule>();

    public QuickSaveCoreState State { get; private set; } = QuickSaveCoreState.Created;
    public IReadOnlyList<string> ModuleOrder => ordered.Select(module => module.Descriptor.Id).ToArray();

    public QuickSaveCore(QuickSaveModuleRegistry registry, QuickSaveCoreContext context)
    {
        this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        this.context = context ?? throw new ArgumentNullException(nameof(context));
    }

    public QuickSaveOperationResult Initialize()
    {
        if (State != QuickSaveCoreState.Created)
            return QuickSaveOperationResult.Failure(new QuickSaveError(
                QuickSaveErrorCode.InvalidCoreState, "Core can only initialize once.", stage: "initialize"));

        State = QuickSaveCoreState.Initializing;
        try
        {
            ordered = registry.SealAndGetInitializationOrder();
            foreach (IQuickSaveModule module in ordered)
            {
                try
                {
                    // Register before calling Initialize: implementations may partially acquire
                    // resources before throwing, and must receive Shutdown during rollback.
                    initialized.Add(module);
                    module.Initialize(context);
                }
                catch (Exception ex)
                {
                    State = QuickSaveCoreState.Faulted;
                    RollbackInitialization();
                    return QuickSaveOperationResult.Failure(new QuickSaveError(
                        QuickSaveErrorCode.ModuleInitializationFailed,
                        ex.GetType().Name + ": " + ex.Message,
                        module.Descriptor.Id, "initialize"));
                }
            }

            State = QuickSaveCoreState.Ready;
            return QuickSaveOperationResult.Success();
        }
        catch (Exception ex)
        {
            State = QuickSaveCoreState.Faulted;
            return QuickSaveOperationResult.Failure(new QuickSaveError(
                ex is MissingMemberException ? QuickSaveErrorCode.MissingDependency :
                ex.Message.IndexOf("cycle", StringComparison.OrdinalIgnoreCase) >= 0 ? QuickSaveErrorCode.DependencyCycle :
                QuickSaveErrorCode.InternalFailure,
                ex.GetType().Name + ": " + ex.Message, stage: "module-registration"));
        }
    }

    public QuickSaveOperationResult DispatchLifecycle(QuickSaveLifecycleEvent lifecycleEvent)
    {
        if (State != QuickSaveCoreState.Ready)
            return QuickSaveOperationResult.Failure(new QuickSaveError(
                QuickSaveErrorCode.InvalidCoreState, "Lifecycle event requires a ready core.", stage: "lifecycle"));

        QuickSaveError? firstError = null;
        foreach (IQuickSaveModule module in ordered)
        {
            try { module.OnLifecycleEvent(lifecycleEvent); }
            catch (Exception ex)
            {
                QuickSaveError error = new QuickSaveError(QuickSaveErrorCode.ModuleLifecycleFailed,
                    ex.GetType().Name + ": " + ex.Message, module.Descriptor.Id, lifecycleEvent.ToString());
                firstError ??= error;
                ReportErrorSafely(module.Descriptor.Id, error);
            }
        }

        return firstError == null
            ? QuickSaveOperationResult.Success()
            : QuickSaveOperationResult.Failure(firstError);
    }

    public QuickSaveOperationResult Shutdown()
    {
        if (State == QuickSaveCoreState.Stopped)
            return QuickSaveOperationResult.Success();
        if (State != QuickSaveCoreState.Ready && State != QuickSaveCoreState.Faulted)
            return QuickSaveOperationResult.Failure(new QuickSaveError(
                QuickSaveErrorCode.InvalidCoreState, "Core cannot shut down from state " + State + ".", stage: "shutdown"));

        State = QuickSaveCoreState.ShuttingDown;
        QuickSaveError? firstError = null;
        for (int i = initialized.Count - 1; i >= 0; i--)
        {
            IQuickSaveModule module = initialized[i];
            try { module.Shutdown(); }
            catch (Exception ex)
            {
                QuickSaveError error = new QuickSaveError(QuickSaveErrorCode.ModuleShutdownFailed,
                    ex.GetType().Name + ": " + ex.Message, module.Descriptor.Id, "shutdown");
                firstError ??= error;
                ReportErrorSafely(module.Descriptor.Id, error);
            }
        }
        initialized.Clear();
        State = firstError == null ? QuickSaveCoreState.Stopped : QuickSaveCoreState.Faulted;
        return firstError == null ? QuickSaveOperationResult.Success() : QuickSaveOperationResult.Failure(firstError);
    }

    // Error reporting is an observer boundary. A faulty logger/host callback must never
    // prevent remaining modules from receiving lifecycle events or being shut down.
    private void ReportErrorSafely(string moduleId, QuickSaveError error)
    {
        try { context.ReportError(moduleId, error); }
        catch { /* Preserve the original operation failure; reporting is best-effort. */ }
    }

    private void RollbackInitialization()
    {
        for (int i = initialized.Count - 1; i >= 0; i--)
        {
            try { initialized[i].Shutdown(); }
            catch (Exception ex)
            {
                ReportErrorSafely(initialized[i].Descriptor.Id, new QuickSaveError(
                    QuickSaveErrorCode.ModuleShutdownFailed, ex.GetType().Name + ": " + ex.Message,
                    initialized[i].Descriptor.Id, "initialization-rollback"));
            }
        }
        initialized.Clear();
    }
}
