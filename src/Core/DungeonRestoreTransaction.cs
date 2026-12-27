using System;
using System.Collections.Generic;

namespace QuickSave.Core;

/// <summary>
/// A prepared restore operation. CaptureRollback must be side-effect free; Apply and
/// RestoreRollback run on the game thread in the final Stardew adapter.
/// </summary>
internal sealed class DungeonRestoreStep<TTarget, TRollback>
{
    public string Name { get; }
    public TTarget Target { get; }
    public Func<TTarget, TRollback> CaptureRollback { get; }
    public Action<TTarget, TRollback> Apply { get; }
    public Func<TTarget, bool> Verify { get; }
    public Action<TTarget, TRollback> RestoreRollback { get; }

    public DungeonRestoreStep(
        string name,
        TTarget target,
        Func<TTarget, TRollback> captureRollback,
        Action<TTarget, TRollback> apply,
        Func<TTarget, bool> verify,
        Action<TTarget, TRollback> restoreRollback)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("A restore step name is required.", nameof(name));
        Name = name;
        Target = target;
        CaptureRollback = captureRollback ?? throw new ArgumentNullException(nameof(captureRollback));
        Apply = apply ?? throw new ArgumentNullException(nameof(apply));
        Verify = verify ?? throw new ArgumentNullException(nameof(verify));
        RestoreRollback = restoreRollback ?? throw new ArgumentNullException(nameof(restoreRollback));
    }
}

internal sealed class DungeonRestoreTransactionException : Exception
{
    public string FailedStep { get; }
    public IReadOnlyList<string> RollbackFailures { get; }

    public DungeonRestoreTransactionException(string failedStep, Exception cause, IReadOnlyList<string> rollbackFailures)
        : base("Dungeon restore transaction failed at '" + failedStep + "'. Rollback failures: "
            + rollbackFailures.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".", cause)
    {
        FailedStep = failedStep;
        RollbackFailures = rollbackFailures;
    }
}

/// <summary>
/// Atomic coordinator for a future allow-listed xTile/entity adapter. All rollback
/// snapshots are captured before the first mutation. A step is considered touched
/// before Apply is called so a partially-failed Apply is also rolled back.
/// </summary>
internal static class DungeonRestoreTransaction
{
    public static void Execute<TTarget, TRollback>(IReadOnlyList<DungeonRestoreStep<TTarget, TRollback>> steps)
    {
        if (steps == null) throw new ArgumentNullException(nameof(steps));
        if (steps.Count == 0) throw new ArgumentException("A dungeon restore transaction requires at least one step.", nameof(steps));

        // Freeze the caller-owned list before invoking callbacks. A capture/apply callback
        // must not be able to change which targets participate in the current transaction.
        var preparedSteps = new DungeonRestoreStep<TTarget, TRollback>[steps.Count];
        for (int i = 0; i < preparedSteps.Length; i++)
        {
            preparedSteps[i] = steps[i]
                ?? throw new ArgumentException("A dungeon restore transaction contains a null step.", nameof(steps));
        }

        var snapshots = new List<TRollback>(preparedSteps.Length);
        for (int i = 0; i < preparedSteps.Length; i++)
        {
            DungeonRestoreStep<TTarget, TRollback> step = preparedSteps[i];
            TRollback snapshot = step.CaptureRollback(step.Target);
            if (snapshot is null)
                throw new InvalidOperationException(
                    "Dungeon restore step '" + step.Name + "' returned a null rollback snapshot.");
            snapshots.Add(snapshot);
        }

        var touched = new List<int>(preparedSteps.Length);
        string failedStep = "<preflight>";
        try
        {
            for (int i = 0; i < preparedSteps.Length; i++)
            {
                DungeonRestoreStep<TTarget, TRollback> step = preparedSteps[i];
                failedStep = step.Name;
                touched.Add(i);
                step.Apply(step.Target, snapshots[i]);
                if (!step.Verify(step.Target))
                    throw new InvalidOperationException("Post-apply verification failed for dungeon restore step '" + step.Name + "'.");
            }
        }
        catch (Exception cause)
        {
            var rollbackFailures = new List<string>();
            for (int j = touched.Count - 1; j >= 0; j--)
            {
                int index = touched[j];
                DungeonRestoreStep<TTarget, TRollback> step = preparedSteps[index];
                try
                {
                    step.RestoreRollback(step.Target, snapshots[index]);
                }
                catch (Exception rollbackError)
                {
                    rollbackFailures.Add(step.Name + ": " + rollbackError.GetType().Name + ": " + rollbackError.Message);
                }
            }

            throw new DungeonRestoreTransactionException(failedStep, cause, rollbackFailures);
        }
    }
}
