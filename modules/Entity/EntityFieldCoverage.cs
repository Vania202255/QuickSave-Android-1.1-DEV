namespace QuickSave.Entity;

/// <summary>Inventory supplied by a version-specific, read-only runtime adapter.</summary>
public sealed record EntityFieldObservation(string Name, string WireType, IReadOnlyList<string> Callbacks);

/// <summary>A reviewed field and the codec responsible for it.</summary>
public sealed record EntityFieldRule(string Name, string WireType, string Codec, IReadOnlyList<string> Callbacks);

public static class EntityFieldCoverage
{
    /// <summary>
    /// Requires exact field, wire type and callback coverage. The adapter must obtain
    /// observations from the actual target runtime and reject unreadable fields.
    /// </summary>
    public static void Validate(IReadOnlyList<EntityFieldRule> rules,
        IReadOnlyList<EntityFieldObservation> observed)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(observed);
        if (rules.Count > 10_000 || observed.Count > 10_000)
            throw new InvalidDataException("Field inventory limit exceeded.");
        var expected = new Dictionary<string, EntityFieldRule>(StringComparer.Ordinal);
        foreach (EntityFieldRule rule in rules)
        {
            if (rule is null || !Valid(rule.Name) || !Valid(rule.WireType) || !Valid(rule.Codec)
                || !expected.TryAdd(rule.Name, rule))
                throw new InvalidDataException("Invalid or duplicate field rule.");
            CheckCallbacks(rule.Callbacks);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (EntityFieldObservation field in observed)
        {
            if (field is null || !Valid(field.Name) || !seen.Add(field.Name)
                || !expected.TryGetValue(field.Name, out EntityFieldRule? rule)
                || field.WireType != rule.WireType)
                throw new InvalidDataException("Unknown, duplicate, or incompatible runtime field.");
            CheckCallbacks(field.Callbacks);
            if (!rule.Callbacks.Order(StringComparer.Ordinal).SequenceEqual(
                    field.Callbacks.Order(StringComparer.Ordinal), StringComparer.Ordinal))
                throw new InvalidDataException("Runtime callback coverage differs.");
        }
        if (seen.Count != expected.Count)
            throw new InvalidDataException("Runtime field coverage is incomplete.");
    }

    private static bool Valid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 512 && !value.Any(char.IsControl);

    private static void CheckCallbacks(IReadOnlyList<string>? callbacks)
    {
        if (callbacks is null || callbacks.Count > 1024 || callbacks.Any(c => !Valid(c))
            || callbacks.Distinct(StringComparer.Ordinal).Count() != callbacks.Count)
            throw new InvalidDataException("Invalid callback inventory.");
    }
}
