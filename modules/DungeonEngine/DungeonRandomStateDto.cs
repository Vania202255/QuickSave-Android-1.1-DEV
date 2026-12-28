using System;
using System.Linq;

namespace QuickSave.DungeonEngine;

/// <summary>
/// Version-stable value contract for a consumed per-floor System.Random stream.
/// It stores the complete algorithm state, never just the original seed.
/// </summary>
public sealed class DungeonRandomStateDto
{
    public const string MonoLegacyAlgorithm = "mono-legacy-subtractive-v1";
    public const string Net5CompatAlgorithm = "dotnet-net5-compat-subtractive-v1";
    public const string Xoshiro256Algorithm = "dotnet-xoshiro256**-v1";
    public const string Xoshiro128Algorithm = "dotnet-xoshiro128**-v1";

    public string Algorithm { get; set; } = string.Empty;
    public int Inext { get; set; } = -1;
    public int Inextp { get; set; } = -1;
    public int[] SeedArray { get; set; } = Array.Empty<int>();
    public ulong[] State64 { get; set; } = Array.Empty<ulong>();
    public uint[] State32 { get; set; } = Array.Empty<uint>();

    public void Validate()
    {
        if (Algorithm == MonoLegacyAlgorithm || Algorithm == Net5CompatAlgorithm)
        {
            if (Inext < 0 || Inext >= 56 || Inextp < 0 || Inextp >= 56
                || SeedArray == null || SeedArray.Length != 56
                || SeedArray.Any(value => value < 0 || value >= int.MaxValue)
                || State64 == null || State64.Length != 0
                || State32 == null || State32.Length != 0)
                throw new InvalidOperationException("Invalid legacy/Net5Compat System.Random state payload.");
            return;
        }

        if (Algorithm == Xoshiro256Algorithm)
        {
            if (Inext != -1 || Inextp != -1
                || SeedArray == null || SeedArray.Length != 0
                || State64 == null || State64.Length != 4 || State64.All(value => value == 0)
                || State32 == null || State32.Length != 0)
                throw new InvalidOperationException("Invalid Xoshiro256 System.Random state payload.");
            return;
        }

        if (Algorithm == Xoshiro128Algorithm)
        {
            if (Inext != -1 || Inextp != -1
                || SeedArray == null || SeedArray.Length != 0
                || State32 == null || State32.Length != 4 || State32.All(value => value == 0)
                || State64 == null || State64.Length != 0)
                throw new InvalidOperationException("Invalid Xoshiro128 System.Random state payload.");
            return;
        }

        throw new InvalidOperationException("Unsupported System.Random state algorithm: " + Algorithm);
    }
    /// <summary>Returns an independent copy so callers cannot mutate a validated snapshot through shared arrays.</summary>
    public DungeonRandomStateDto DeepClone()
    {
        Validate();
        return new DungeonRandomStateDto
        {
            Algorithm = Algorithm,
            Inext = Inext,
            Inextp = Inextp,
            SeedArray = SeedArray.ToArray(),
            State64 = State64.ToArray(),
            State32 = State32.ToArray()
        };
    }
}
