using System.Security.Cryptography;
using QuickSave.Integrity;

var tests = new (string Name, Action Run)[]
{
    ("valid snapshot passes every integrity gate", ValidSnapshot),
    ("unsupported schema fails closed", UnsupportedSchema),
    ("payload hash mismatch fails closed", HashMismatch),
    ("combined payload size is bounded", PayloadTotalLimit),
    ("missing required payload fails closed", MissingPayload),
    ("unknown payload component fails closed", UnknownComponent),
    ("entity coverage mismatch fails closed", EntityCoverageMismatch),
    ("combined entity coverage is bounded", EntityCoverageLimit),
    ("unsupported entity fails closed", UnsupportedEntity),
    ("duplicate location identity fails closed", DuplicateLocation),
    ("generated floor is isolated from ordinary locations", GeneratedFloorIsolation),
    ("active mod owner without installed manifest fails closed", MissingInstalledOwner),
    ("missing active-owner sidecar fails closed", MissingOwnerSidecar),
    ("source game patch is accepted only inside explicit compatibility range", VersionRange),
    ("source version outside policy fails closed", VersionRejected),
    ("restore preflight rejects a different save identity", IdentityMismatch),
    ("restore preflight rejects location drift", LocationMismatch),
    ("restore preflight rejects entity coverage drift", PreflightCoverageMismatch),
    ("restore preflight produces a read-only plan", PreflightAccepted),
    ("post-restore rejects location drift", PostRestoreLocationMismatch),
    ("post-restore requires every active mod owner", PostRestoreOwnerMismatch),
    ("post-restore accepts exact observed state", PostRestoreAccepted)
};
int failed = 0;
foreach (var test in tests)
{
    try { test.Run(); Console.WriteLine("PASS " + test.Name); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + test.Name + ": " + error); }
}
Console.WriteLine($"Integrity Engine tests: passed={tests.Length - failed}, failed={failed}");
return failed == 0 ? 0 : 1;

static void Check(bool value, string message = "assertion failed")
{
    if (!value) throw new Exception(message);
}
static void Reject(Func<IntegrityValidationResult> action)
{
    Check(!action().IsValid, "Expected fail-closed validation.");
}
static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
static (IntegrityEngine Engine, IntegritySnapshot Snapshot, IntegrityRestoreTarget Target, IntegrityRestoredState Restored) Fixture()
{
    var identity = new IntegrityIdentity(123456789L, "TestFarm_123456789", "Sam", "Test Farm");
    var sourceVersions = new[] { new IntegrityVersion("stardew", "1.6.15.2"), new IntegrityVersion("smapi", "4.3.2.5") };
    var runtimeVersions = new[] { new IntegrityVersion("stardew", "1.6.15.3"), new IntegrityVersion("smapi", "4.3.2.5") };
    var policy = new IntegrityPolicy(new[]
    {
        new IntegrityVersionRule("stardew", "1.6.15.0", "1.6.15.3", "1.6.15.3"),
        new IntegrityVersionRule("smapi", "4.3.2.5", "4.3.2.5", "4.3.2.5")
    }, new[] { "world-save", "ftm-integration", "dungeon", "entity" });
    byte[] world = System.Text.Encoding.UTF8.GetBytes("<SaveGame />");
    byte[] entities = System.Text.Encoding.UTF8.GetBytes("{\"entities\":[]}");
    var locations = new[]
    {
        new LocationIdentity("Farm", "StardewValley.Locations.Farm", "Maps/Farm", true, "Maps/Farm", new string('a', 64), false),
        new LocationIdentity("Custom_HighlandsCavern", "StardewValley.GameLocation", "Maps/Custom_HighlandsCavern", false, "", "", false)
    };
    var floor = new LocationIdentity("UndergroundMine95", "StardewValley.Locations.MineShaft", "Maps/Mines/mine", true, "Maps/Mines/mine", new string('b', 64), true);
    var coverage = new[] { new EntityCoverage("object", new[] { "object:1" }, new[] { "object:1" }, Array.Empty<string>()) };
    var owners = new ModOwnership(new[] { "Esca.FarmTypeManager", "FlashShifter.StardewValleyExpandedCP", "FlashShifter.GrandpasFarm" },
        new[] { "Esca.FarmTypeManager", "FlashShifter.StardewValleyExpandedCP", "FlashShifter.GrandpasFarm" },
        new[] { "Esca.FarmTypeManager", "FlashShifter.StardewValleyExpandedCP", "FlashShifter.GrandpasFarm" });
    var snapshot = new IntegritySnapshot(1, "snapshot-001", identity, sourceVersions,
        new[] { "world-save", "entity" },
        new[] { new IntegrityPayload("world-save", world, world.Length, Hash(world)), new IntegrityPayload("entity", entities, entities.Length, Hash(entities)) },
        coverage, locations, floor, owners);
    var target = new IntegrityRestoreTarget(identity, runtimeVersions, locations, coverage, floor, owners.ActiveOwners);
    var restored = new IntegrityRestoredState(identity, runtimeVersions, locations, coverage, floor, owners.ActiveOwners, owners.ActiveOwners);
    return (new IntegrityEngine(policy), snapshot, target, restored);
}
static void ValidSnapshot() { var (e,s,_,_) = Fixture(); Check(e.ValidateSnapshot(s).IsValid); }
static void UnsupportedSchema() { var (e,s,_,_) = Fixture(); Reject(() => e.ValidateSnapshot(s with { SchemaVersion = 99 })); }
static void HashMismatch() { var (e,s,_,_) = Fixture(); var p=s.Payloads[0] with { Content = new byte[] { 1,2,3 } }; Reject(() => e.ValidateSnapshot(s with { Payloads = new[] { p, s.Payloads[1] } })); }
static void PayloadTotalLimit()
{
    var (e,s,_,_) = Fixture();
    byte[] large = new byte[IntegrityContract.MaxPayloadBytes];
    string hash = Hash(large);
    var payloads = Enumerable.Range(0, 5)
        .Select(i => new IntegrityPayload("component-" + i, large, large.Length, hash)).ToArray();
    var snapshot = s with { RequiredComponents = payloads.Select(p => p.Component).ToArray(), Payloads = payloads };
    Check(SnapshotHashValidator.Validate(snapshot).Any(f => f.Code == "hash.total-size.exceeded"));
}
static void MissingPayload() { var (e,s,_,_) = Fixture(); Reject(() => e.ValidateSnapshot(s with { Payloads = new[] { s.Payloads[0] } })); }
static void UnknownComponent()
{
    var (e,s,_,_) = Fixture();
    byte[] bytes = System.Text.Encoding.UTF8.GetBytes("unregistered");
    var payload = new IntegrityPayload("rogue-component", bytes, bytes.Length, Hash(bytes));
    var changed = s with
    {
        RequiredComponents = new[] { "world-save", "entity", "rogue-component" },
        Payloads = s.Payloads.Append(payload).ToArray()
    };
    Check(e.ValidateSnapshot(changed).Findings.Any(f => f.Code == "components.unknown"));
}
static void EntityCoverageMismatch() { var (e,s,_,_) = Fixture(); var c=s.EntityCoverage[0] with { CapturedIds = Array.Empty<string>() }; Reject(() => e.ValidateSnapshot(s with { EntityCoverage = new[] { c } })); }
static void EntityCoverageLimit()
{
    string[] ids = Enumerable.Range(0, 50_001).Select(i => "id:" + i).ToArray();
    var coverage = new[]
    {
        new EntityCoverage("object", ids, ids, Array.Empty<string>()),
        new EntityCoverage("monster", ids, ids, Array.Empty<string>())
    };
    Check(EntityCoverageValidator.Validate(coverage).Any(f => f.Code == "entity.coverage.limit-exceeded"));
}
static void UnsupportedEntity() { var (e,s,_,_) = Fixture(); var c=s.EntityCoverage[0] with { UnsupportedIds = new[] { "modded:1" } }; Reject(() => e.ValidateSnapshot(s with { EntityCoverage = new[] { c } })); }
static void DuplicateLocation() { var (e,s,_,_) = Fixture(); Reject(() => e.ValidateSnapshot(s with { Locations = new[] { s.Locations[0], s.Locations[0] } })); }
static void GeneratedFloorIsolation() { var (e,s,_,_) = Fixture(); Reject(() => e.ValidateSnapshot(s with { Locations = new[] { s.Locations[0], s.CurrentGeneratedFloor! } })); }
static void MissingInstalledOwner() { var (e,s,_,_) = Fixture(); var m=s.ModOwnership with { InstalledOwners = new[] { "Esca.FarmTypeManager" } }; Reject(() => e.ValidateSnapshot(s with { ModOwnership = m })); }
static void MissingOwnerSidecar() { var (e,s,_,_) = Fixture(); var m=s.ModOwnership with { CapturedOwners = new[] { "Esca.FarmTypeManager" } }; Reject(() => e.ValidateSnapshot(s with { ModOwnership = m })); }
static void VersionRange() { var (e,s,_,_) = Fixture(); Check(e.ValidateSnapshot(s).IsValid); }
static void VersionRejected() { var (e,s,_,_) = Fixture(); var v=s.Versions[0] with { Version = "1.6.14.9" }; Reject(() => e.ValidateSnapshot(s with { Versions = new[] { v, s.Versions[1] } })); }
static void IdentityMismatch() { var (e,s,t,_) = Fixture(); var wrong=t with { Identity = t.Identity with { SaveUniqueId = 7 } }; Check(!e.PrepareRestore(s,wrong).IsAccepted); }
static void LocationMismatch() { var (e,s,t,_) = Fixture(); var changed=t.Locations[0] with { MapPath = "Maps/Other" }; Check(!e.PrepareRestore(s,t with { Locations = new[] { changed } }).IsAccepted); }
static void PreflightCoverageMismatch() { var (e,s,t,_) = Fixture(); var changed=t.EntityCoverage[0] with { CapturedIds = Array.Empty<string>() }; Check(!e.PrepareRestore(s,t with { EntityCoverage = new[] { changed } }).IsAccepted); }
static void PreflightAccepted() { var (e,s,t,_) = Fixture(); var result=e.PrepareRestore(s,t); Check(result.IsAccepted && result.Plan is not null); }
static void PostRestoreLocationMismatch() { var (e,s,t,r) = Fixture(); var plan=e.PrepareRestore(s,t).Plan!; var changed=r.Locations[0] with { MapFingerprint = new string('c',64) }; Check(!e.CompleteRestore(plan,r with { Locations = new[] { changed } }).IsValid); }
static void PostRestoreOwnerMismatch() { var (e,s,t,r) = Fixture(); var plan=e.PrepareRestore(s,t).Plan!; Check(!e.CompleteRestore(plan,r with { RestoredModOwners = new[] { "Esca.FarmTypeManager" } }).IsValid); }
static void PostRestoreAccepted() { var (e,s,t,r) = Fixture(); var plan=e.PrepareRestore(s,t).Plan!; Check(e.CompleteRestore(plan,r).IsValid); }
