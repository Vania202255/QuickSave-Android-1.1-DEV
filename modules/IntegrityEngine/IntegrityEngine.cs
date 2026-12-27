using System.Security.Cryptography;

namespace QuickSave.Integrity;

public static class IntegrityContract
{
    public const string ModuleId = "integrity";
    public const int CurrentSchema = 1;
    public const int MaxPayloadBytes = 64 * 1024 * 1024;
    public const long MaxTotalPayloadBytes = 256L * 1024 * 1024;
    public const int MaxCollectionItems = 100_000;
}

public sealed record IntegrityIdentity(long SaveUniqueId, string SaveName, string PlayerName, string FarmName);
public sealed record IntegrityVersion(string Product, string Version);
public sealed record IntegrityVersionRule(string Product, string MinimumVersion, string MaximumVersion, string TargetVersion);
public sealed record IntegrityPayload(string Component, byte[] Content, long DeclaredSize, string Sha256);
public sealed record EntityCoverage(string Kind, IReadOnlyList<string> ExpectedIds, IReadOnlyList<string> CapturedIds, IReadOnlyList<string> UnsupportedIds);
public sealed record LocationIdentity(string Name, string RuntimeType, string MapPath, bool MapLoaded, string LoadedMapPath, string MapFingerprint, bool IsGeneratedFloor);
public sealed record ModOwnership(IReadOnlyList<string> InstalledOwners, IReadOnlyList<string> ActiveOwners, IReadOnlyList<string> CapturedOwners);
public sealed record IntegritySnapshot(
    int SchemaVersion,
    string SnapshotId,
    IntegrityIdentity Identity,
    IReadOnlyList<IntegrityVersion> Versions,
    IReadOnlyList<string> RequiredComponents,
    IReadOnlyList<IntegrityPayload> Payloads,
    IReadOnlyList<EntityCoverage> EntityCoverage,
    IReadOnlyList<LocationIdentity> Locations,
    LocationIdentity? CurrentGeneratedFloor,
    ModOwnership ModOwnership);
public sealed record IntegrityPolicy(IReadOnlyList<IntegrityVersionRule> VersionRules, IReadOnlyList<string> AllowedComponents);
public sealed record IntegrityRestoreTarget(
    IntegrityIdentity Identity,
    IReadOnlyList<IntegrityVersion> RuntimeVersions,
    IReadOnlyList<LocationIdentity> Locations,
    IReadOnlyList<EntityCoverage> EntityCoverage,
    LocationIdentity? CurrentGeneratedFloor,
    IReadOnlyList<string> ActiveModOwners);
public sealed record IntegrityRestoredState(
    IntegrityIdentity Identity,
    IReadOnlyList<IntegrityVersion> RuntimeVersions,
    IReadOnlyList<LocationIdentity> Locations,
    IReadOnlyList<EntityCoverage> EntityCoverage,
    LocationIdentity? CurrentGeneratedFloor,
    IReadOnlyList<string> ActiveModOwners,
    IReadOnlyList<string> RestoredModOwners);

public sealed record IntegrityFinding(string Code, string Message);

public sealed class IntegrityValidationResult
{
    public IntegrityValidationResult(IEnumerable<IntegrityFinding> findings)
    {
        Findings = findings?.ToArray() ?? throw new ArgumentNullException(nameof(findings));
    }
    public IReadOnlyList<IntegrityFinding> Findings { get; }
    public bool IsValid => Findings.Count == 0;
}

public sealed class IntegrityPreflightResult
{
    internal IntegrityPreflightResult(IntegrityRestorePlan? plan, IEnumerable<IntegrityFinding> findings)
    {
        Plan = plan;
        Findings = findings.ToArray();
    }
    public IntegrityRestorePlan? Plan { get; }
    public IReadOnlyList<IntegrityFinding> Findings { get; }
    public bool IsAccepted => Plan is not null && Findings.Count == 0;
}

public sealed class IntegrityRestorePlan
{
    internal IntegrityRestorePlan(IntegritySnapshot snapshot, IntegrityRestoreTarget target)
    {
        Snapshot = IntegrityCloner.Clone(snapshot);
        Target = IntegrityCloner.Clone(target);
    }
    internal IntegritySnapshot Snapshot { get; }
    internal IntegrityRestoreTarget Target { get; }
}

internal static class IntegrityRules
{
    internal static bool Text(string? value, int max = 512) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= max
        && value == value.Trim() && !value.Any(char.IsControl);

    internal static bool Sha256(string? value) => value is { Length: 64 }
        && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    internal static bool UniqueTexts(IReadOnlyList<string>? values, int max = IntegrityContract.MaxCollectionItems) =>
        values is not null && values.Count <= max
        && values.All(v => Text(v)) && values.Distinct(StringComparer.Ordinal).Count() == values.Count;

    internal static bool IdentityValid(IntegrityIdentity? identity) => identity is not null
        && identity.SaveUniqueId != 0 && Text(identity.SaveName) && Text(identity.PlayerName) && Text(identity.FarmName);

    internal static bool VersionValid(string? value) => Version.TryParse(value, out _);

    internal static Version ParseVersion(string value) => Version.Parse(value);

    internal static bool SameIdentity(IntegrityIdentity? left, IntegrityIdentity? right) =>
        left is not null && right is not null && left.SaveUniqueId == right.SaveUniqueId
        && left.SaveName == right.SaveName && left.PlayerName == right.PlayerName && left.FarmName == right.FarmName;

    internal static bool SameVersions(IReadOnlyList<IntegrityVersion>? left, IReadOnlyList<IntegrityVersion>? right)
    {
        if (left is null || right is null || left.Count != right.Count
            || left.Any(x => x is null || !Text(x.Product) || !VersionValid(x.Version))
            || right.Any(x => x is null || !Text(x.Product) || !VersionValid(x.Version))
            || left.Select(x => x.Product).Distinct(StringComparer.Ordinal).Count() != left.Count
            || right.Select(x => x.Product).Distinct(StringComparer.Ordinal).Count() != right.Count) return false;
        var map = left.ToDictionary(x => x.Product, x => x.Version, StringComparer.Ordinal);
        return right.All(x => map.TryGetValue(x.Product, out string? version) && version == x.Version);
    }

    internal static bool SameLocations(IReadOnlyList<LocationIdentity>? left, IReadOnlyList<LocationIdentity>? right)
    {
        if (left is null || right is null || left.Count != right.Count
            || left.Any(x => x is null) || right.Any(x => x is null)
            || left.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != left.Count
            || right.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != right.Count) return false;
        var map = left.ToDictionary(x => x.Name, StringComparer.Ordinal);
        return right.All(x => map.TryGetValue(x.Name, out LocationIdentity? other) && other == x);
    }

    internal static bool SameFloor(LocationIdentity? left, LocationIdentity? right) => left == right;

    internal static bool SameCoverage(IReadOnlyList<EntityCoverage>? left, IReadOnlyList<EntityCoverage>? right)
    {
        if (left is null || right is null || left.Count != right.Count
            || left.Any(x => x is null || !Text(x.Kind))
            || right.Any(x => x is null || !Text(x.Kind))
            || left.Select(x => x.Kind).Distinct(StringComparer.Ordinal).Count() != left.Count
            || right.Select(x => x.Kind).Distinct(StringComparer.Ordinal).Count() != right.Count) return false;
        var map = left.ToDictionary(x => x.Kind, StringComparer.Ordinal);
        return right.All(x => map.TryGetValue(x.Kind, out EntityCoverage? other)
            && SetEqual(x.ExpectedIds, other.ExpectedIds)
            && SetEqual(x.CapturedIds, other.CapturedIds)
            && SetEqual(x.UnsupportedIds, other.UnsupportedIds));
    }

    internal static bool SetEqual(IReadOnlyList<string>? left, IReadOnlyList<string>? right) =>
        left is not null && right is not null && left.Count == right.Count
        && left.ToHashSet(StringComparer.Ordinal).SetEquals(right);
}

public static class SnapshotSchemaValidator
{
    public static IReadOnlyList<IntegrityFinding> Validate(IntegritySnapshot? snapshot, IReadOnlyList<string>? allowedComponents)
    {
        var findings = new List<IntegrityFinding>();
        void Add(string code, string message) => findings.Add(new(code, message));
        if (snapshot is null) { Add("snapshot.missing", "Snapshot is null."); return findings; }
        if (snapshot.SchemaVersion != IntegrityContract.CurrentSchema) Add("schema.unsupported", "Snapshot schema is not supported.");
        if (!IntegrityRules.Text(snapshot.SnapshotId, 128)) Add("snapshot.id.invalid", "Snapshot ID is invalid.");
        if (!IntegrityRules.IdentityValid(snapshot.Identity)) Add("identity.invalid", "Save identity is incomplete or invalid.");
        if (snapshot.Versions is null || snapshot.Versions.Count == 0 || snapshot.Versions.Count > 64
            || snapshot.Versions.Any(v => v is null || !IntegrityRules.Text(v.Product) || !IntegrityRules.VersionValid(v.Version))
            || snapshot.Versions.Select(v => v.Product).Distinct(StringComparer.Ordinal).Count() != snapshot.Versions.Count)
            Add("versions.invalid", "Version evidence is empty, malformed, or duplicated.");
        if (allowedComponents is null || !IntegrityRules.UniqueTexts(allowedComponents, 128) || allowedComponents.Count == 0)
            Add("components.policy.invalid", "Allowed component policy is empty, invalid, or duplicated.");
        if (!IntegrityRules.UniqueTexts(snapshot.RequiredComponents, 128) || snapshot.RequiredComponents.Count == 0)
            Add("components.required.invalid", "Required component inventory is empty, invalid, or duplicated.");
        else if (allowedComponents is not null && !snapshot.RequiredComponents.All(
            component => allowedComponents.Contains(component, StringComparer.Ordinal)))
            Add("components.unknown", "Snapshot contains a component not explicitly allowed by policy.");
        if (snapshot.Payloads is null || snapshot.Payloads.Count > 128
            || snapshot.Payloads.Any(p => p is null || !IntegrityRules.Text(p.Component, 128))
            || snapshot.Payloads.Select(p => p.Component).Distinct(StringComparer.Ordinal).Count() != snapshot.Payloads.Count)
            Add("payload.inventory.invalid", "Payload inventory is malformed or duplicated.");
        else if (snapshot.RequiredComponents is not null
            && !IntegrityRules.SetEqual(snapshot.RequiredComponents, snapshot.Payloads.Select(p => p.Component).ToArray()))
            Add("payload.inventory.incomplete", "Payload components do not exactly match the required component inventory.");
        if (snapshot.EntityCoverage is null || snapshot.EntityCoverage.Count > 256)
            Add("entity.coverage.invalid", "Entity coverage inventory is missing or too large.");
        if (snapshot.Locations is null || snapshot.Locations.Count == 0 || snapshot.Locations.Count > 10_000)
            Add("location.inventory.invalid", "Ordinary location inventory is empty or too large.");
        if (snapshot.ModOwnership is null) Add("mod.ownership.missing", "Mod ownership evidence is missing.");
        return findings;
    }
}

public static class SnapshotHashValidator
{
    public static IReadOnlyList<IntegrityFinding> Validate(IntegritySnapshot? snapshot)
    {
        var findings = new List<IntegrityFinding>();
        if (snapshot?.Payloads is null) return new[] { new IntegrityFinding("hash.payloads.missing", "Payload inventory is missing.") };
        long totalBytes = 0;
        foreach (IntegrityPayload? payload in snapshot.Payloads)
            if (payload?.Content is not null) totalBytes += payload.Content.LongLength;
        if (totalBytes > IntegrityContract.MaxTotalPayloadBytes)
            return new[] { new IntegrityFinding("hash.total-size.exceeded", "Combined payload bytes exceed the snapshot size limit.") };
        foreach (IntegrityPayload? payload in snapshot.Payloads)
        {
            if (payload is null || payload.Content is null || payload.Content.Length == 0
                || payload.Content.Length > IntegrityContract.MaxPayloadBytes)
            {
                findings.Add(new("hash.payload.invalid", "Payload bytes are missing or exceed the size limit."));
                continue;
            }
            if (payload.DeclaredSize != payload.Content.LongLength)
                findings.Add(new("hash.size.mismatch", "Payload declared size differs from its byte length."));
            if (!IntegrityRules.Sha256(payload.Sha256))
            {
                findings.Add(new("hash.format.invalid", "Payload SHA-256 is not lowercase hexadecimal."));
                continue;
            }
            byte[] actual = SHA256.HashData(payload.Content);
            byte[] expected = Convert.FromHexString(payload.Sha256);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                findings.Add(new("hash.mismatch", "Payload SHA-256 verification failed for component " + payload.Component + "."));
        }
        return findings;
    }
}

public static class EntityCoverageValidator
{
    public static IReadOnlyList<IntegrityFinding> Validate(IReadOnlyList<EntityCoverage>? coverage)
    {
        var findings = new List<IntegrityFinding>();
        if (coverage is null || coverage.Count > 256)
            return new[] { new IntegrityFinding("entity.coverage.missing", "Entity coverage is missing or exceeds limits.") };
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        long totalEntityIds = 0;
        foreach (EntityCoverage? group in coverage)
        {
            if (group is null || !IntegrityRules.Text(group.Kind) || !kinds.Add(group.Kind)
                || !IntegrityRules.UniqueTexts(group.ExpectedIds) || !IntegrityRules.UniqueTexts(group.CapturedIds)
                || !IntegrityRules.UniqueTexts(group.UnsupportedIds))
            {
                findings.Add(new("entity.coverage.malformed", "Entity coverage group is malformed or duplicated."));
                continue;
            }
            totalEntityIds += Math.Max(group.ExpectedIds.Count, group.CapturedIds.Count) + group.UnsupportedIds.Count;
            if (totalEntityIds > IntegrityContract.MaxCollectionItems)
            {
                findings.Add(new("entity.coverage.limit-exceeded", "Combined entity identity inventory exceeds the global limit."));
                break;
            }
            if (group.UnsupportedIds.Count != 0)
                findings.Add(new("entity.unsupported", "Unsupported entities are present in kind " + group.Kind + "."));
            if (!IntegrityRules.SetEqual(group.ExpectedIds, group.CapturedIds))
                findings.Add(new("entity.coverage.incomplete", "Captured entity IDs do not exactly match expected IDs for kind " + group.Kind + "."));
        }
        return findings;
    }
}

public static class LocationIdentityValidator
{
    public static IReadOnlyList<IntegrityFinding> ValidateSnapshot(
        IReadOnlyList<LocationIdentity>? locations, LocationIdentity? currentGeneratedFloor)
    {
        var findings = new List<IntegrityFinding>();
        if (locations is null || locations.Count == 0 || locations.Count > 10_000)
            return new[] { new IntegrityFinding("location.inventory.invalid", "Ordinary location inventory is empty or exceeds limits.") };
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (LocationIdentity? location in locations)
        {
            if (!Valid(location) || LooksGenerated(location!) || !names.Add(location!.Name))
                findings.Add(new("location.identity.invalid", "Ordinary location identity is invalid, duplicated, or contains a generated floor."));
        }
        if (currentGeneratedFloor is not null && (!Valid(currentGeneratedFloor)
            || !currentGeneratedFloor.IsGeneratedFloor || !LooksGenerated(currentGeneratedFloor)))
            findings.Add(new("location.current-floor.invalid", "Current generated floor identity is invalid."));
        return findings;
    }

    public static IReadOnlyList<IntegrityFinding> Compare(
        IReadOnlyList<LocationIdentity>? expected, IReadOnlyList<LocationIdentity>? actual,
        LocationIdentity? expectedFloor, LocationIdentity? actualFloor)
    {
        var findings = new List<IntegrityFinding>(ValidateSnapshot(actual, actualFloor));
        if (!IntegrityRules.SameLocations(expected, actual))
            findings.Add(new("location.identity.mismatch", "Restored ordinary location identities differ from the snapshot."));
        if (!IntegrityRules.SameFloor(expectedFloor, actualFloor))
            findings.Add(new("location.current-floor.mismatch", "Current generated floor identity differs from the snapshot."));
        return findings;
    }

    private static bool LooksGenerated(LocationIdentity value) => value.IsGeneratedFloor
        || value.Name.StartsWith("UndergroundMine", StringComparison.Ordinal)
        || value.Name.StartsWith("VolcanoDungeon", StringComparison.Ordinal)
        || value.RuntimeType.Contains("MineShaft", StringComparison.Ordinal)
        || value.RuntimeType.Contains("VolcanoDungeon", StringComparison.Ordinal);

    private static bool Valid(LocationIdentity? value)
    {
        if (value is null || !IntegrityRules.Text(value.Name) || !IntegrityRules.Text(value.RuntimeType)
            || !IntegrityRules.Text(value.MapPath)) return false;
        if (value.MapLoaded)
            return IntegrityRules.Text(value.LoadedMapPath) && IntegrityRules.Sha256(value.MapFingerprint);
        return string.IsNullOrEmpty(value.LoadedMapPath) && string.IsNullOrEmpty(value.MapFingerprint);
    }
}

public static class ModOwnershipValidator
{
    public static IReadOnlyList<IntegrityFinding> ValidateSnapshot(ModOwnership? ownership)
    {
        if (ownership is null || !IntegrityRules.UniqueTexts(ownership.InstalledOwners, 4096)
            || !IntegrityRules.UniqueTexts(ownership.ActiveOwners, 4096)
            || !IntegrityRules.UniqueTexts(ownership.CapturedOwners, 4096))
            return new[] { new IntegrityFinding("mod.ownership.invalid", "Mod owner inventory is malformed or duplicated.") };
        var installed = ownership.InstalledOwners.ToHashSet(StringComparer.Ordinal);
        if (!ownership.ActiveOwners.All(installed.Contains))
            return new[] { new IntegrityFinding("mod.owner.not-installed", "An active mod owner has no matching installed manifest.") };
        if (!IntegrityRules.SetEqual(ownership.ActiveOwners, ownership.CapturedOwners))
            return new[] { new IntegrityFinding("mod.owner.capture-incomplete", "Captured sidecar owners do not exactly match active runtime owners.") };
        return Array.Empty<IntegrityFinding>();
    }

    public static IReadOnlyList<IntegrityFinding> ValidateRestored(
        IReadOnlyList<string>? expectedActiveOwners, IReadOnlyList<string>? actualActiveOwners,
        IReadOnlyList<string>? restoredOwners)
    {
        if (!IntegrityRules.UniqueTexts(expectedActiveOwners, 4096)
            || !IntegrityRules.UniqueTexts(actualActiveOwners, 4096)
            || !IntegrityRules.UniqueTexts(restoredOwners, 4096))
            return new[] { new IntegrityFinding("mod.owner.restore-invalid", "Restored mod owner evidence is malformed.") };
        if (!IntegrityRules.SetEqual(expectedActiveOwners, actualActiveOwners)
            || !IntegrityRules.SetEqual(expectedActiveOwners, restoredOwners))
            return new[] { new IntegrityFinding("mod.owner.restore-incomplete", "Active and restored mod owners do not exactly match the captured owner set.") };
        return Array.Empty<IntegrityFinding>();
    }
}

public static class VersionCompatibilityValidator
{
    public static IReadOnlyList<IntegrityFinding> Validate(
        IReadOnlyList<IntegrityVersion>? sourceVersions,
        IReadOnlyList<IntegrityVersion>? runtimeVersions,
        IntegrityPolicy? policy)
    {
        var findings = new List<IntegrityFinding>();
        if (sourceVersions is null || sourceVersions.Count == 0 || runtimeVersions is null
            || policy?.VersionRules is null || policy.VersionRules.Count == 0)
            return new[] { new IntegrityFinding("version.policy.missing", "Source, runtime, or compatibility policy is missing.") };
        if (sourceVersions.Any(v => v is null || !IntegrityRules.Text(v.Product) || !IntegrityRules.VersionValid(v.Version))
            || sourceVersions.Select(v => v.Product).Distinct(StringComparer.Ordinal).Count() != sourceVersions.Count
            || runtimeVersions.Any(v => v is null || !IntegrityRules.Text(v.Product) || !IntegrityRules.VersionValid(v.Version))
            || runtimeVersions.Select(v => v.Product).Distinct(StringComparer.Ordinal).Count() != runtimeVersions.Count)
            return new[] { new IntegrityFinding("version.evidence.invalid", "Version evidence is malformed or duplicated.") };
        if (policy.VersionRules.Any(r => r is null || !IntegrityRules.Text(r.Product)
                || !IntegrityRules.VersionValid(r.MinimumVersion) || !IntegrityRules.VersionValid(r.MaximumVersion)
                || !IntegrityRules.VersionValid(r.TargetVersion))
            || policy.VersionRules.Select(r => r.Product).Distinct(StringComparer.Ordinal).Count() != policy.VersionRules.Count)
            return new[] { new IntegrityFinding("version.rules.invalid", "Compatibility rules are malformed or duplicated.") };

        var runtime = runtimeVersions.ToDictionary(v => v.Product, v => v.Version, StringComparer.Ordinal);
        var rules = policy.VersionRules.ToDictionary(r => r.Product, StringComparer.Ordinal);
        foreach (IntegrityVersion source in sourceVersions)
        {
            if (!rules.TryGetValue(source.Product, out IntegrityVersionRule? rule)
                || !runtime.TryGetValue(source.Product, out string? actualTarget))
            {
                findings.Add(new("version.rule.missing", "No explicit compatibility rule or runtime version exists for " + source.Product + "."));
                continue;
            }
            Version min = IntegrityRules.ParseVersion(rule.MinimumVersion);
            Version max = IntegrityRules.ParseVersion(rule.MaximumVersion);
            Version captured = IntegrityRules.ParseVersion(source.Version);
            if (min > max || captured < min || captured > max)
                findings.Add(new("version.source.incompatible", "Source version is outside the approved range for " + source.Product + "."));
            if (actualTarget != rule.TargetVersion)
                findings.Add(new("version.target.mismatch", "Runtime version does not match the policy target for " + source.Product + "."));
        }
        if (runtime.Count != sourceVersions.Count || runtime.Keys.Any(k => !rules.ContainsKey(k)))
            findings.Add(new("version.runtime.inventory.mismatch", "Runtime version inventory does not match the explicit policy."));
        return findings;
    }

    public static IReadOnlyList<IntegrityFinding> ValidateSnapshotSource(
        IReadOnlyList<IntegrityVersion>? sourceVersions, IntegrityPolicy? policy) =>
        Validate(sourceVersions, policy?.VersionRules.Select(r => new IntegrityVersion(r.Product, r.TargetVersion)).ToArray(), policy);
}

public static class RestorePreflightValidator
{
    public static IReadOnlyList<IntegrityFinding> Validate(
        IntegritySnapshot snapshot, IntegrityRestoreTarget? target, IntegrityPolicy policy)
    {
        var findings = new List<IntegrityFinding>();
        if (target is null) return new[] { new IntegrityFinding("restore.target.missing", "Restore target is missing.") };
        if (!IntegrityRules.SameIdentity(snapshot.Identity, target.Identity))
            findings.Add(new("restore.identity.mismatch", "Snapshot belongs to a different save slot or player."));
        findings.AddRange(VersionCompatibilityValidator.Validate(snapshot.Versions, target.RuntimeVersions, policy));
        findings.AddRange(LocationIdentityValidator.Compare(snapshot.Locations, target.Locations,
            snapshot.CurrentGeneratedFloor, target.CurrentGeneratedFloor));
        findings.AddRange(EntityCoverageValidator.Validate(target.EntityCoverage));
        if (!IntegrityRules.SameCoverage(snapshot.EntityCoverage, target.EntityCoverage))
            findings.Add(new("restore.entity-coverage.mismatch", "Restore target entity coverage differs from captured evidence."));
        if (!IntegrityRules.UniqueTexts(target.ActiveModOwners, 4096)
            || !IntegrityRules.SetEqual(snapshot.ModOwnership.ActiveOwners, target.ActiveModOwners))
            findings.Add(new("restore.mod-owners.mismatch", "Active mod owners differ from captured sidecar owners."));
        return findings;
    }
}

public static class PostRestoreValidator
{
    public static IReadOnlyList<IntegrityFinding> Validate(IntegrityRestorePlan? plan, IntegrityRestoredState? actual)
    {
        if (plan is null || actual is null)
            return new[] { new IntegrityFinding("restore.observation.missing", "Restore plan or observed state is missing.") };
        var expected = plan.Snapshot;
        var target = plan.Target;
        var findings = new List<IntegrityFinding>();
        if (!IntegrityRules.SameIdentity(expected.Identity, actual.Identity))
            findings.Add(new("post-restore.identity.mismatch", "Restored save identity differs from the snapshot."));
        if (!IntegrityRules.SameVersions(target.RuntimeVersions, actual.RuntimeVersions))
            findings.Add(new("post-restore.versions.mismatch", "Observed runtime versions differ from preflight."));
        findings.AddRange(LocationIdentityValidator.Compare(expected.Locations, actual.Locations,
            expected.CurrentGeneratedFloor, actual.CurrentGeneratedFloor));
        findings.AddRange(EntityCoverageValidator.Validate(actual.EntityCoverage));
        if (!IntegrityRules.SameCoverage(expected.EntityCoverage, actual.EntityCoverage))
            findings.Add(new("post-restore.entity-coverage.mismatch", "Restored entity coverage differs from the snapshot."));
        findings.AddRange(ModOwnershipValidator.ValidateRestored(expected.ModOwnership.ActiveOwners,
            actual.ActiveModOwners, actual.RestoredModOwners));
        return findings;
    }
}

public sealed class IntegrityEngine
{
    private readonly IntegrityPolicy policy;

    public IntegrityEngine(IntegrityPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        this.policy = policy with
        {
            VersionRules = policy.VersionRules?.ToArray() ?? Array.Empty<IntegrityVersionRule>(),
            AllowedComponents = policy.AllowedComponents?.ToArray() ?? Array.Empty<string>()
        };
    }

    public IntegrityValidationResult ValidateSnapshot(IntegritySnapshot snapshot)
    {
        var findings = new List<IntegrityFinding>();
        findings.AddRange(SnapshotSchemaValidator.Validate(snapshot, policy.AllowedComponents));
        findings.AddRange(SnapshotHashValidator.Validate(snapshot));
        if (snapshot is not null)
        {
            findings.AddRange(EntityCoverageValidator.Validate(snapshot.EntityCoverage));
            findings.AddRange(LocationIdentityValidator.ValidateSnapshot(snapshot.Locations, snapshot.CurrentGeneratedFloor));
            findings.AddRange(ModOwnershipValidator.ValidateSnapshot(snapshot.ModOwnership));
            findings.AddRange(VersionCompatibilityValidator.ValidateSnapshotSource(snapshot.Versions, policy));
        }
        return new IntegrityValidationResult(findings);
    }

    public IntegrityPreflightResult PrepareRestore(IntegritySnapshot snapshot, IntegrityRestoreTarget target)
    {
        IntegrityValidationResult validation = ValidateSnapshot(snapshot);
        var findings = new List<IntegrityFinding>(validation.Findings);
        if (snapshot is not null && validation.IsValid)
            findings.AddRange(RestorePreflightValidator.Validate(snapshot, target, policy));
        return findings.Count == 0 && snapshot is not null && target is not null
            ? new IntegrityPreflightResult(new IntegrityRestorePlan(snapshot, target), findings)
            : new IntegrityPreflightResult(null, findings);
    }

    public IntegrityValidationResult CompleteRestore(IntegrityRestorePlan plan, IntegrityRestoredState actual) =>
        new(PostRestoreValidator.Validate(plan, actual));
}

internal static class IntegrityCloner
{
    internal static IntegritySnapshot Clone(IntegritySnapshot value) => value with
    {
        Versions = value.Versions.ToArray(),
        RequiredComponents = value.RequiredComponents.ToArray(),
        Payloads = value.Payloads.Select(p => p with { Content = (byte[])p.Content.Clone() }).ToArray(),
        EntityCoverage = value.EntityCoverage.Select(Clone).ToArray(),
        Locations = value.Locations.ToArray(),
        ModOwnership = value.ModOwnership with
        {
            InstalledOwners = value.ModOwnership.InstalledOwners.ToArray(),
            ActiveOwners = value.ModOwnership.ActiveOwners.ToArray(),
            CapturedOwners = value.ModOwnership.CapturedOwners.ToArray()
        }
    };

    internal static IntegrityRestoreTarget Clone(IntegrityRestoreTarget value) => value with
    {
        RuntimeVersions = value.RuntimeVersions.ToArray(),
        Locations = value.Locations.ToArray(),
        EntityCoverage = value.EntityCoverage.Select(Clone).ToArray(),
        ActiveModOwners = value.ActiveModOwners.ToArray()
    };

    private static EntityCoverage Clone(EntityCoverage value) => value with
    {
        ExpectedIds = value.ExpectedIds.ToArray(),
        CapturedIds = value.CapturedIds.ToArray(),
        UnsupportedIds = value.UnsupportedIds.ToArray()
    };
}
