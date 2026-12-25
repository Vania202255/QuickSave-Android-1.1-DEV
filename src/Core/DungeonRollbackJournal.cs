using System;
using System.Collections.Generic;

namespace QuickSave.Core;

/// <summary>
/// Records rollback actions immediately before each restore mutation. Rollback
/// executes only touched actions, in reverse mutation order, and continues after
/// individual rollback failures so one broken adapter cannot suppress later recovery.
/// </summary>
internal sealed class DungeonRollbackJournal
{
    private readonly List<(string Name, Action Restore)> steps = new();
    private bool rolledBack;

    public int Count => steps.Count;

    public void Enlist(string name, Action restore)
    {
        if (rolledBack)
            throw new InvalidOperationException("Cannot enlist a rollback step after rollback has started.");
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("A rollback step name is required.", nameof(name));
        steps.Add((name, restore ?? throw new ArgumentNullException(nameof(restore))));
    }

    public IReadOnlyList<Exception> Rollback()
    {
        if (rolledBack)
            throw new InvalidOperationException("A rollback journal can only be executed once.");
        rolledBack = true;

        var failures = new List<Exception>();
        for (int i = steps.Count - 1; i >= 0; i--)
        {
            (string name, Action restore) = steps[i];
            try
            {
                restore();
            }
            catch (Exception error)
            {
                failures.Add(new InvalidOperationException(
                    "Dungeon rollback step '" + name + "' failed: " + error.GetType().Name + ": " + error.Message, error));
            }
        }
        steps.Clear();
        return failures;
    }
}
