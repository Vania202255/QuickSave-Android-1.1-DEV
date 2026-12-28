namespace KernelDiagnostics;

internal static class KernelInfo
{
#if QS_KERNEL_CORE
    public const string Id = "quicksave-core";
    public const string DisplayName = "QuickSaveCore";
#elif QS_KERNEL_WORLD
    public const string Id = "world-save";
    public const string DisplayName = "World Save Engine";
#elif QS_KERNEL_FTM
    public const string Id = "ftm-integration";
    public const string DisplayName = "FTM Integration Engine";
#elif QS_KERNEL_DUNGEON
    public const string Id = "dungeon";
    public const string DisplayName = "Dungeon Engine";
#elif QS_KERNEL_ENTITY
    public const string Id = "entity";
    public const string DisplayName = "Entity Engine";
#elif QS_KERNEL_INTEGRITY
    public const string Id = "integrity";
    public const string DisplayName = "Integrity Engine";
#elif QS_KERNEL_TRANSACTION
    public const string Id = "transaction";
    public const string DisplayName = "Transaction Engine";
#elif QS_KERNEL_DIAGNOSTICS
    public const string Id = "diagnostics";
    public const string DisplayName = "Diagnostics Engine";
#else
#error A diagnostic kernel symbol must be defined by the packager.
#endif
}