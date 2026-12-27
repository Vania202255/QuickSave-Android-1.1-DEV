using System;
using System.Linq;
using System.Reflection;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Persistable state for the runtime's System.Random implementation used by MineShaft.
/// This deliberately supports only known internal layouts and fails closed on unknown
/// runtimes rather than pretending that storing a seed restores an already-consumed stream.
/// </summary>
public sealed class DungeonRandomStateDto
{
    public string Algorithm { get; set; } = string.Empty;
    public int Inext { get; set; } = -1;
    public int Inextp { get; set; } = -1;
    public int[] SeedArray { get; set; } = Array.Empty<int>();
    public ulong[] State64 { get; set; } = Array.Empty<ulong>();
    public uint[] State32 { get; set; } = Array.Empty<uint>();
}

public static class DungeonRandomStateAdapter
{
    private const string LegacyAlgorithm = "mono-legacy-subtractive-v1";
    private const string Net5CompatAlgorithm = "dotnet-net5-compat-subtractive-v1";
    private const string Xoshiro256Algorithm = "dotnet-xoshiro256**-v1";
    private const string Xoshiro128Algorithm = "dotnet-xoshiro128**-v1";
    private const int LegacyMbig = int.MaxValue;

    private const BindingFlags InstanceFields =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public static DungeonRandomStateDto Capture(Random random)
    {
        if (random == null) throw new ArgumentNullException(nameof(random));
        return CaptureCore(random, typeof(Random));
    }

    public static void Restore(Random random, DungeonRandomStateDto state)
    {
        if (random == null) throw new ArgumentNullException(nameof(random));
        RestoreCore(random, typeof(Random), state);
    }

    public static bool Verify(Random random, DungeonRandomStateDto expected)
    {
        DungeonRandomStateDto actual = Capture(random);
        return AreEqual(actual, expected);
    }

    internal static DungeonRandomStateDto CaptureCore(object random, Type expectedRuntimeType)
    {
        if (random == null) throw new ArgumentNullException(nameof(random));
        if (expectedRuntimeType == null) throw new ArgumentNullException(nameof(expectedRuntimeType));
        if (random.GetType() != expectedRuntimeType)
            throw new NotSupportedException("Unexpected random runtime type: " + random.GetType().AssemblyQualifiedName);

        if (TryGetField(expectedRuntimeType, "SeedArray", typeof(int[]), out FieldInfo seedArrayField)
            && TryGetField(expectedRuntimeType, "inext", typeof(int), out FieldInfo inextField)
            && TryGetField(expectedRuntimeType, "inextp", typeof(int), out FieldInfo inextpField))
        {
            var state = new DungeonRandomStateDto
            {
                Algorithm = LegacyAlgorithm,
                Inext = (int)(inextField.GetValue(random) ?? -1),
                Inextp = (int)(inextpField.GetValue(random) ?? -1),
                SeedArray = ((int[]?)seedArrayField.GetValue(random) ?? Array.Empty<int>()).ToArray()
            };
            Validate(state);
            return state;
        }

        FieldInfo? implementationField = expectedRuntimeType.GetField("_impl", InstanceFields);
        object? implementation = implementationField?.GetValue(random);
        if (implementation == null)
            throw new NotSupportedException("Unknown System.Random internal state layout: "
                + expectedRuntimeType.AssemblyQualifiedName);

        Type implementationType = implementation.GetType();
        if (string.Equals(implementationType.FullName, "System.Random+Net5CompatSeedImpl", StringComparison.Ordinal))
        {
            FieldInfo? prngField = implementationType.GetField("_prng", InstanceFields);
            object? prng = prngField?.GetValue(implementation);
            if (prng == null || prng.GetType().FullName != "System.Random+CompatPrng")
                throw new NotSupportedException("Net5CompatSeedImpl does not expose the expected CompatPrng state.");

            Type prngType = prng.GetType();
            if (!TryGetField(prngType, "_seedArray", typeof(int[]), out FieldInfo compatSeedArrayField)
                || !TryGetField(prngType, "_inext", typeof(int), out FieldInfo compatInextField)
                || !TryGetField(prngType, "_inextp", typeof(int), out FieldInfo compatInextpField))
                throw new NotSupportedException("Net5CompatSeedImpl CompatPrng fields do not match the supported .NET 9 layout.");

            var state = new DungeonRandomStateDto
            {
                Algorithm = Net5CompatAlgorithm,
                Inext = (int)(compatInextField.GetValue(prng) ?? -1),
                Inextp = (int)(compatInextpField.GetValue(prng) ?? -1),
                SeedArray = ((int[]?)compatSeedArrayField.GetValue(prng) ?? Array.Empty<int>()).ToArray()
            };
            Validate(state);
            return state;
        }

        if (TryGetXoshiroFields(implementationType, typeof(ulong), out FieldInfo[] state64Fields))
        {
            var state = new DungeonRandomStateDto
            {
                Algorithm = Xoshiro256Algorithm,
                State64 = state64Fields.Select(field => (ulong)(field.GetValue(implementation) ?? 0UL)).ToArray()
            };
            Validate(state);
            return state;
        }

        if (TryGetXoshiroFields(implementationType, typeof(uint), out FieldInfo[] state32Fields))
        {
            var state = new DungeonRandomStateDto
            {
                Algorithm = Xoshiro128Algorithm,
                State32 = state32Fields.Select(field => (uint)(field.GetValue(implementation) ?? 0U)).ToArray()
            };
            Validate(state);
            return state;
        }

        throw new NotSupportedException("Unsupported System.Random implementation: "
            + implementationType.AssemblyQualifiedName);
    }

    internal static void RestoreCore(object random, Type expectedRuntimeType, DungeonRandomStateDto state)
    {
        if (random == null) throw new ArgumentNullException(nameof(random));
        if (expectedRuntimeType == null) throw new ArgumentNullException(nameof(expectedRuntimeType));
        if (state == null) throw new ArgumentNullException(nameof(state));
        Validate(state);

        if (random.GetType() != expectedRuntimeType)
            throw new NotSupportedException("Unexpected random runtime type: " + random.GetType().AssemblyQualifiedName);

        if (state.Algorithm == LegacyAlgorithm)
        {
            if (!TryGetField(expectedRuntimeType, "SeedArray", typeof(int[]), out FieldInfo seedArrayField)
                || !TryGetField(expectedRuntimeType, "inext", typeof(int), out FieldInfo inextField)
                || !TryGetField(expectedRuntimeType, "inextp", typeof(int), out FieldInfo inextpField))
                throw new NotSupportedException("Saved Mono Random state does not match the current runtime implementation.");

            seedArrayField.SetValue(random, state.SeedArray.ToArray());
            inextField.SetValue(random, state.Inext);
            inextpField.SetValue(random, state.Inextp);
            return;
        }

        FieldInfo? implementationField = expectedRuntimeType.GetField("_impl", InstanceFields);
        object? implementation = implementationField?.GetValue(random);
        if (implementation == null)
            throw new NotSupportedException("Current System.Random has no supported implementation state.");

        Type implementationType = implementation.GetType();
        if (state.Algorithm == Net5CompatAlgorithm)
        {
            if (!string.Equals(implementationType.FullName, "System.Random+Net5CompatSeedImpl", StringComparison.Ordinal))
                throw new NotSupportedException("Saved Net5Compat Random state does not match the current runtime implementation.");

            FieldInfo? prngField = implementationType.GetField("_prng", InstanceFields);
            object? prng = prngField?.GetValue(implementation);
            if (prng == null || prng.GetType().FullName != "System.Random+CompatPrng"
                || prngField == null || prngField.IsInitOnly)
                throw new NotSupportedException("Current Net5CompatSeedImpl has no writable CompatPrng state.");

            Type prngType = prng.GetType();
            if (!TryGetField(prngType, "_seedArray", typeof(int[]), out FieldInfo compatSeedArrayField)
                || !TryGetField(prngType, "_inext", typeof(int), out FieldInfo compatInextField)
                || !TryGetField(prngType, "_inextp", typeof(int), out FieldInfo compatInextpField))
                throw new NotSupportedException("Current CompatPrng fields do not match the saved .NET 9 state.");

            compatSeedArrayField.SetValue(prng, state.SeedArray.ToArray());
            compatInextField.SetValue(prng, state.Inext);
            compatInextpField.SetValue(prng, state.Inextp);
            prngField.SetValue(implementation, prng);
            return;
        }

        if (state.Algorithm == Xoshiro256Algorithm
            && TryGetXoshiroFields(implementationType, typeof(ulong), out FieldInfo[] state64Fields))
        {
            for (int i = 0; i < state64Fields.Length; i++)
                state64Fields[i].SetValue(implementation, state.State64[i]);
            return;
        }

        if (state.Algorithm == Xoshiro128Algorithm
            && TryGetXoshiroFields(implementationType, typeof(uint), out FieldInfo[] state32Fields))
        {
            for (int i = 0; i < state32Fields.Length; i++)
                state32Fields[i].SetValue(implementation, state.State32[i]);
            return;
        }

        throw new NotSupportedException("Saved random state algorithm does not match the current runtime implementation.");
    }

    public static void Validate(DungeonRandomStateDto state)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        if (state.Algorithm == LegacyAlgorithm || state.Algorithm == Net5CompatAlgorithm)
        {
            if (state.Inext < 0 || state.Inext >= 56 || state.Inextp < 0 || state.Inextp >= 56
                || state.SeedArray == null || state.SeedArray.Length != 56
                || state.SeedArray.Any(value => value < 0 || value >= LegacyMbig)
                || state.State64 == null || state.State64.Length != 0
                || state.State32 == null || state.State32.Length != 0)
                throw new InvalidOperationException("Invalid legacy System.Random state payload.");
            return;
        }

        if (state.Algorithm == Xoshiro256Algorithm)
        {
            if (state.Inext != -1 || state.Inextp != -1
                || state.SeedArray == null || state.SeedArray.Length != 0
                || state.State64 == null || state.State64.Length != 4
                || state.State64.All(value => value == 0)
                || state.State32 == null || state.State32.Length != 0)
                throw new InvalidOperationException("Invalid Xoshiro256 System.Random state payload.");
            return;
        }

        if (state.Algorithm == Xoshiro128Algorithm)
        {
            if (state.Inext != -1 || state.Inextp != -1
                || state.SeedArray == null || state.SeedArray.Length != 0
                || state.State32 == null || state.State32.Length != 4
                || state.State32.All(value => value == 0)
                || state.State64 == null || state.State64.Length != 0)
                throw new InvalidOperationException("Invalid Xoshiro128 System.Random state payload.");
            return;
        }

        throw new InvalidOperationException("Unsupported System.Random state algorithm: " + state.Algorithm);
    }

    private static bool AreEqual(DungeonRandomStateDto actual, DungeonRandomStateDto expected)
    {
        if (actual == null || expected == null || actual.Algorithm != expected.Algorithm
            || actual.Inext != expected.Inext || actual.Inextp != expected.Inextp)
            return false;
        return actual.SeedArray.SequenceEqual(expected.SeedArray)
            && actual.State64.SequenceEqual(expected.State64)
            && actual.State32.SequenceEqual(expected.State32);
    }

    private static bool TryGetXoshiroFields(Type implementationType, Type wordType, out FieldInfo[] fields)
    {
        string[] names = { "_s0", "_s1", "_s2", "_s3" };
        var found = new FieldInfo[4];
        for (int i = 0; i < names.Length; i++)
        {
            FieldInfo? field = implementationType.GetField(names[i], InstanceFields);
            if (field == null || field.FieldType != wordType || field.IsInitOnly)
            {
                fields = Array.Empty<FieldInfo>();
                return false;
            }
            found[i] = field;
        }
        fields = found;
        return true;
    }

    private static bool TryGetField(Type type, string name, Type fieldType, out FieldInfo field)
    {
        FieldInfo? found = type.GetField(name, InstanceFields);
        if (found == null || found.FieldType != fieldType || found.IsInitOnly)
        {
            field = null!;
            return false;
        }
        field = found;
        return true;
    }
}
