using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Tracks generated dungeon floors and enforces the DTO migration safety boundary.
/// Complete MineShaft/VolcanoDungeon XML serialization is disabled because the XML
/// reader can invoke map-dependent callbacks before a factory-created map exists.
///
/// </summary>
internal static class DynamicLocationSnapshot
{
    public const string SerializationMode = GenerationFiles.DynamicSerializationMode;

    /// <summary>
    /// QuickSave captures exactly the generated floor occupied by the player. Other
    /// generated floors may exist in Stardew's caches, but are deliberately excluded.
    /// </summary>
    public static List<GameLocation> BuildLiveLocations()
    {
        GameLocation? current = Game1.currentLocation;
        GameLocation? playerLocation = Game1.player?.currentLocation;
        DungeonCurrentFloorContract.ValidateRuntimeLocationIdentity(
            current?.NameOrUniqueName,
            playerLocation?.NameOrUniqueName);
        if (!IsGeneratedLocation(current))
            return new List<GameLocation>();
        return new List<GameLocation> { current! };
    }

    /// <summary>
    /// Locations participating in the normal vanilla SaveGame graph, plus only the
    /// generated floor occupied by the player. The ordinary world must be audited and
    /// FTM-cleaned in full; generated MineShaft/VolcanoDungeon caches remain excluded
    /// except for the single current floor handled by the DTO sidecar.
    /// </summary>
    public static List<GameLocation> BuildSerializedLocations()
    {
        var result = BuildVanillaSaveLocations();
        foreach (GameLocation currentGenerated in BuildLiveLocations())
        {
            if (!result.Any(location => ReferenceEquals(location, currentGenerated)))
                result.Add(currentGenerated);
        }
        return result;
    }

    /// <summary>Only ordinary registered locations belong in Stardew's worker-thread XML graph.</summary>
    public static List<GameLocation> BuildVanillaSaveLocations()
    {
        return Game1.locations.Where(location => !IsGeneratedLocation(location)).ToList();
    }

    /// <summary>
    /// Capture generated dungeon floors into the versioned sidecar. Capture/serialization is
    /// independent from runtime restore coverage: the load path reconstructs vanilla floors,
    /// preflights every entity/scalar delta, and applies only registered transactional adapters.
    /// Unsupported state is reported as LOAD PARTIAL before any dungeon mutation, never treated
    /// as successfully restored.
    /// </summary>
    public static byte[] SerializeSidecar(IEnumerable<GameLocation> liveLocations)
    {
        if (liveLocations == null)
            throw new ArgumentNullException(nameof(liveLocations));

        List<GameLocation> generated = liveLocations.Where(IsGeneratedLocation).ToList();
        if (generated.Count == 0)
            return Array.Empty<byte>();
        if (generated.Count != 1 || Game1.currentLocation == null
            || !ReferenceEquals(generated[0], Game1.currentLocation))
            throw new InvalidOperationException("QuickSave dungeon sidecar must contain exactly the player's current generated floor.");

        DungeonStateDocument document = DungeonStateCapture.Capture(generated);
        DungeonCurrentFloorContract.ValidateSingleFloor(
            document.Floors.Select(floor => floor.Name).ToArray(),
            Game1.currentLocation.NameOrUniqueName,
            "captured dungeon DTO");

        // Do not commit a generation whose current-floor sidecar contains entity types
        // that the exact restore allow-list cannot safely apply. Without this save-time
        // gate, the save could succeed and only discover the missing adapter on QuickLoad,
        // after the generated floor has already been excluded from vanilla XML.
        DungeonEntityAdapterRegistry captureRegistry = CreateCaptureEntityAdapterRegistry(document);
        IReadOnlyList<DungeonEntityDto> capturedEntities = document.Floors
            .SelectMany(floor => floor.Collections).ToArray();
        IReadOnlyList<string> unsupportedCaptureTypes =
            DungeonEntityCoverageReport.FindUnsupported(capturedEntities, captureRegistry);
        if (unsupportedCaptureTypes.Count > 0)
            throw new NotSupportedException("QuickSave refused to snapshot the current generated floor because restore coverage is incomplete: "
                + DungeonEntityCoverageReport.Format(unsupportedCaptureTypes));

        byte[] dtoBytes = document.Serialize();
        int tileRecords = document.Floors.Sum(floor => floor.TileDeltas.Count);
        int entityRecords = document.Floors.Sum(floor => floor.Collections.Count);
        string entityTypes = DungeonEntityCoverageReport.DescribeEntityTypes(
            document.Floors.SelectMany(floor => floor.Collections));
        ModLog.Info("Generated dungeon DTO sidecar serialized: floors="
            + document.Floors.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", tiles=" + tileRecords.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", entities=" + entityRecords.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", entityTypes=[" + entityTypes + "]"
            + ", bytes=" + dtoBytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", restore=TRANSACTIONAL_PREFLIGHT_ON_LOAD.");
        return dtoBytes;
    }

    /// <summary>
    /// Builds the same exact allow-list used by the restore path for save-time coverage
    /// validation. This intentionally rejects uncaptured vanilla Monster NetFields and
    /// all modded entity types instead of producing a generation which cannot restore.
    /// </summary>
    private static DungeonEntityAdapterRegistry CreateCaptureEntityAdapterRegistry(DungeonStateDocument document)
    {
        var adapters = new List<IDungeonEntityRestoreAdapter>
        {
            new DungeonObjectRestoreAdapter(),
            new DungeonHoeDirtRestoreAdapter(),
            new DungeonExactPassThroughEntityAdapter("doors", typeof(string)),
            new DungeonInteriorDoorRestoreAdapter(),
            new DungeonWarpRestoreAdapter(),
            new DungeonResourceClumpRestoreAdapter(),
            new DungeonGrassRestoreAdapter(),
            new DungeonExactPassThroughEntityAdapter("terrainFeatures", typeof(StardewValley.TerrainFeatures.Flooring)),
            new DungeonTreeRestoreAdapter(),
            new DungeonExactPassThroughEntityAdapter("terrainFeatures", typeof(StardewValley.TerrainFeatures.CosmeticPlant)),
            new DungeonBushRestoreAdapter(),
            new DungeonBreakableContainerRestoreAdapter(),
            new DungeonDwarfGatePassThroughAdapter()
        };

        static bool HasCompleteNetworkState(DungeonEntityDto entity)
        {
            return string.Equals(entity.NetworkStateFormat, DungeonNetFieldsPayloadContract.CurrentFormat, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(entity.NetworkStateSchema)
                && !string.IsNullOrWhiteSpace(entity.NetworkStatePayload)
                && !string.IsNullOrWhiteSpace(entity.NetworkStateSha256);
        }

        string debrisTypeId = typeof(StardewValley.Debris).AssemblyQualifiedName
            ?? throw new InvalidOperationException("Vanilla Debris has no assembly-qualified identity.");
        DungeonEntityDto[] debrisEntities = document.Floors
            .SelectMany(floor => floor.Collections)
            .Where(entity => string.Equals(entity.Collection, "debris", StringComparison.Ordinal)
                && string.Equals(entity.TypeId, debrisTypeId, StringComparison.Ordinal))
            .ToArray();
        if (debrisEntities.Length > 0 && debrisEntities.All(HasCompleteNetworkState))
            adapters.Add(new DungeonDebrisRestoreAdapter());

        string chestTypeId = typeof(StardewValley.Objects.Chest).AssemblyQualifiedName
            ?? throw new InvalidOperationException("Vanilla Chest has no assembly-qualified identity.");
        DungeonEntityDto[] chestEntities = document.Floors
            .SelectMany(floor => floor.Collections)
            .Where(entity => string.Equals(entity.Collection, "objects", StringComparison.Ordinal)
                && string.Equals(entity.TypeId, chestTypeId, StringComparison.Ordinal))
            .ToArray();
        if (chestEntities.Length > 0 && chestEntities.All(HasCompleteNetworkState))
            adapters.Add(new DungeonChestRestoreAdapter());

        foreach (DungeonFloorDto floor in document.Floors)
        {
            foreach (IGrouping<string, DungeonEntityDto> group in floor.Collections
                .Where(entity => string.Equals(entity.Collection, "characters", StringComparison.Ordinal))
                .GroupBy(entity => entity.TypeId, StringComparer.Ordinal))
            {
                Type? runtimeType = Type.GetType(group.Key, throwOnError: false, ignoreCase: false);
                if (runtimeType == null
                    || !typeof(StardewValley.Monsters.Monster).IsAssignableFrom(runtimeType)
                    || runtimeType.Assembly != typeof(StardewValley.Monsters.Monster).Assembly
                    || !group.All(HasCompleteNetworkState))
                    continue;

                adapters.Add(new DungeonMonsterNetFieldsRestoreAdapter(runtimeType, floor.Name));
            }
        }

        adapters.AddRange(DungeonVanillaPassThroughAdapterFactory.Create(
            document.Floors.SelectMany(floor => floor.Collections)));

        return new DungeonEntityAdapterRegistry(adapters);
    }

    /// <summary>
    /// DTO migration safety gate. Do not deserialize full generated-location objects.
    /// This method remains as a compatibility seam for the load pipeline, but refuses
    /// all legacy XML sidecars before constructing any MineShaft/VolcanoDungeon object.
    /// </summary>
    public static DynamicLocationRestoreResult RestoreFromSidecar(string sidecarPath, string expectedCurrentFloorName)
    {
        if (Game1.gameMode != 6)
            throw new InvalidOperationException("generated dungeon DTO validation must run inside Stardew's loading mode");
        if (SaveGame.loaded == null)
            throw new InvalidOperationException("SaveGame.loaded is unavailable at SaveLoadedLocations");
        if (string.IsNullOrWhiteSpace(sidecarPath) || !File.Exists(sidecarPath))
            throw new FileNotFoundException("generated dungeon DTO sidecar is missing", sidecarPath);

        DungeonStateDocument document = DungeonStateDocument.Deserialize(File.ReadAllBytes(sidecarPath));
        if (document.SaveUniqueId != (long)Game1.uniqueIDForThisGame)
            throw new InvalidDataException("generated dungeon DTO belongs to a different save slot");
        if (!string.Equals(document.GameVersion, Game1.version, StringComparison.Ordinal))
            throw new InvalidDataException("generated dungeon DTO game version mismatch: saved="
                + document.GameVersion + ", current=" + Game1.version);

        DungeonCurrentFloorContract.ValidateSingleFloor(
            document.Floors.Select(floor => floor.Name).ToArray(),
            expectedCurrentFloorName,
            "loaded dungeon DTO");

        foreach (DungeonFloorDto floor in document.Floors)
        {
            bool validName = floor.Kind == "mine"
                ? MineShaft.IsGeneratedLevel(floor.Name)
                : VolcanoDungeon.IsGeneratedLevel(floor.Name);
            if (!validName)
                throw new InvalidDataException("generated dungeon DTO floor identity does not match its kind: " + floor.Name);
            if (string.IsNullOrWhiteSpace(floor.MapPath) || floor.MapWidth <= 0 || floor.MapHeight <= 0)
                throw new InvalidDataException("generated dungeon DTO has incomplete map identity: " + floor.Name);
            if (floor.Kind == "mine" && floor.MineRandomState == null)
                throw new InvalidDataException("generated mine DTO is missing its consumed Random state: " + floor.Name);
            if (floor.Kind == "volcano" && floor.VolcanoRandomState == null)
                throw new InvalidDataException("generated Volcano DTO is missing its consumed generationRandom state: " + floor.Name);
        }

        List<DungeonFloorDto> orderedFloors = DungeonFloorOrdering.InFactoryOrder(document.Floors);
        int factorySeed = unchecked((int)(document.SaveUniqueId ^ (long)orderedFloors[0].Level));
        return DungeonFactoryTransaction.Execute(factorySeed, () =>
        {
            var targets = new List<(GameLocation Location, DungeonFloorDto Saved)>();
            foreach (DungeonFloorDto floor in orderedFloors)
            {
                // The game's own router dispatches generated names to MineShaft.GetMine
                // and VolcanoDungeon.GetLevel and registers the resulting instances.
                GameLocation? location = Game1.getLocationFromNameInLocationsList(floor.Name);
                if (location == null
                    || (floor.Kind == "mine" && location is not MineShaft)
                    || (floor.Kind == "volcano" && location is not VolcanoDungeon))
                    throw new InvalidOperationException("Vanilla factory did not create the expected generated floor: " + floor.Name);
                targets.Add((location, floor));
            }

            // GameLocation.addCharacter only inserts into the NetCollection; the character's
            // NetLocationRef is assigned on its first update tick. QuickLoad may restore before
            // that tick, so bind factory-created characters to this floor before NetFields capture.
            foreach (var target in targets)
                DungeonCharacterLocationContext.BindFactoryCharacters(target.Location);

            // Build the fixed adapter allow-list, then register an exact adapter for each
            // vanilla Monster type present in either the saved snapshot or factory output.
            // This also validates factory-only monsters which may have been killed in the snapshot.
            var entityAdapters = new List<IDungeonEntityRestoreAdapter>
            {
                new DungeonObjectRestoreAdapter(),
                new DungeonChestRestoreAdapter(),
                new DungeonHoeDirtRestoreAdapter(),
                new DungeonExactPassThroughEntityAdapter("doors", typeof(string)),
                new DungeonInteriorDoorRestoreAdapter(),
                new DungeonWarpRestoreAdapter(),
                new DungeonResourceClumpRestoreAdapter(),
                new DungeonGrassRestoreAdapter(),
                new DungeonExactPassThroughEntityAdapter("terrainFeatures", typeof(StardewValley.TerrainFeatures.Flooring)),
                new DungeonTreeRestoreAdapter(),
                new DungeonExactPassThroughEntityAdapter("terrainFeatures", typeof(StardewValley.TerrainFeatures.CosmeticPlant)),
                new DungeonBushRestoreAdapter(),
                new DungeonBreakableContainerRestoreAdapter(),
                new DungeonDwarfGatePassThroughAdapter(),
                new DungeonDebrisRestoreAdapter()
            };
            var registeredMonsterTypes = new HashSet<string>(StringComparer.Ordinal);
            var entityPlans = new Dictionary<string, IReadOnlyList<DungeonEntityRestoreOperation>>(StringComparer.Ordinal);
            var runtimeEntitiesByFloor = new Dictionary<string, IReadOnlyList<DungeonEntityRuntimeRecord>>(StringComparer.Ordinal);
            var membershipPlans = new Dictionary<string, DungeonEntityCollectionDeltaPlan>(StringComparer.Ordinal);
            var allSavedEntities = new List<DungeonEntityDto>();
            foreach (var target in targets)
            {
                bool legacyCharacterIdentity =
                    document.SchemaVersion == DungeonStateDocument.LegacySchemaVersion;
                IReadOnlyList<DungeonEntityRuntimeRecord> records =
                    DungeonStateCapture.CaptureEntityRecords(target.Location, legacyCharacterIdentity);
                runtimeEntitiesByFloor.Add(target.Saved.Name, records);
                membershipPlans.Add(target.Saved.Name,
                    DungeonEntityCollectionDeltaPlanner.CreatePlan(target.Saved.Collections, records));
                allSavedEntities.AddRange(target.Saved.Collections);
            }
            foreach (var target in targets)
            {
                IEnumerable<DungeonEntityDto> floorCharacterEntities = target.Saved.Collections
                    .Concat(runtimeEntitiesByFloor[target.Saved.Name].Select(record => record.State));
                foreach (DungeonEntityDto entity in floorCharacterEntities)
                {
                    if (!string.Equals(entity.Collection, "characters", StringComparison.Ordinal))
                        continue;
                    Type? runtimeType = Type.GetType(entity.TypeId, throwOnError: false, ignoreCase: false);
                    if (runtimeType == null
                        || !typeof(StardewValley.Monsters.Monster).IsAssignableFrom(runtimeType)
                        || runtimeType.Assembly != typeof(StardewValley.Monsters.Monster).Assembly)
                        continue;
                    string typeId = runtimeType.AssemblyQualifiedName
                        ?? throw new InvalidOperationException("Vanilla Monster subtype has no assembly-qualified identity.");
                    string registrationKey = target.Saved.Name + "|" + typeId;
                    if (registeredMonsterTypes.Add(registrationKey)
                        && string.Equals(entity.NetworkStateFormat,
                            DungeonNetFieldsPayloadContract.CurrentFormat, StringComparison.Ordinal))
                    {
                        entityAdapters.Add(new DungeonMonsterNetFieldsRestoreAdapter(runtimeType, target.Saved.Name));
                    }
                }
            }
            entityAdapters.AddRange(DungeonVanillaPassThroughAdapterFactory.Create(
                allSavedEntities.Concat(runtimeEntitiesByFloor.Values
                    .SelectMany(records => records.Select(record => record.State)))));

            var entityRegistry = new DungeonEntityAdapterRegistry(entityAdapters);

            // Report the complete unsupported type surface in one pass instead of
            // failing on the first unknown entity and requiring repeated restore attempts.
            IReadOnlyList<string> unsupportedEntityTypes =
                DungeonEntityCoverageReport.FindUnsupported(allSavedEntities, entityRegistry);
            if (unsupportedEntityTypes.Count > 0)
                throw new NotSupportedException("Generated dungeon entity adapter coverage is incomplete: "
                    + DungeonEntityCoverageReport.Format(unsupportedEntityTypes));

            // Existing adapters cover the supported vanilla removals; Debris is the only
            // snapshot-only addition path, restored with its original NetCollection GUIDs.
            // All other additions, replacements, and collection mutations remain fail-closed.
            string[] unsupportedMembership = membershipPlans.Values
                .SelectMany(plan => plan.Entries)
                .Where(entry => entry.Change != DungeonEntityMembershipChange.Matched)
                .Where(entry =>
                {
                    string collection = entry.Saved?.Collection ?? entry.Generated?.State.Collection ?? string.Empty;
                    return !string.Equals(collection, "warps", StringComparison.Ordinal)
                        && !string.Equals(collection, "objects", StringComparison.Ordinal)
                        && !string.Equals(collection, "terrainFeatures", StringComparison.Ordinal)
                        && !string.Equals(collection, "characters", StringComparison.Ordinal)
                        && !string.Equals(collection, "largeTerrainFeatures", StringComparison.Ordinal)
                        && !string.Equals(collection, "resourceClumps", StringComparison.Ordinal)
                        && !string.Equals(collection, "debris", StringComparison.Ordinal);
                })
                .Select(entry => entry.Identity)
                .ToArray();
            if (unsupportedMembership.Length > 0)
                throw new NotSupportedException("Generated dungeon collection membership changes are unsupported for these collections: "
                    + string.Join("; ", unsupportedMembership.Take(12)));

            // Prepare map replacements before the InteriorDoor guard. A saved delta whose
            // live cell already matches is a no-op and must not block safe door restoration.
            var preparedMaps = targets
                .Select(target => DungeonXTileRestoreAdapter.Prepare(target.Location, target.Saved))
                .ToArray();
            for (int targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                var target = targets[targetIndex];
                IReadOnlyList<DungeonTileCellReplacement> cellReplacements =
                    DungeonXTileRestoreAdapter.DescribeCellReplacements(preparedMaps[targetIndex]);
                IReadOnlyList<string> doorTileConflicts =
                    DungeonInteriorDoorTileReferenceGuard.FindConflicts(
                        target.Saved.Collections, cellReplacements);
                if (doorTileConflicts.Count > 0)
                    throw new NotSupportedException("Generated dungeon restore would detach a retained InteriorDoor tile reference: "
                        + string.Join("; ", doorTileConflicts.Take(12)));
                IReadOnlyList<DungeonEntityRestoreOperation> floorEntityPlan =
                    DungeonEntityRestorePlanner.CreatePlan(target.Saved.Collections,
                        runtimeEntitiesByFloor[target.Saved.Name], entityRegistry,
                        allowMembershipChanges: true);
                entityPlans.Add(target.Saved.Name, floorEntityPlan);

                if (document.SchemaVersion == DungeonStateDocument.LegacySchemaVersion)
                {
                    bool legacyCharacterMembershipChanged = membershipPlans[target.Saved.Name].Entries.Any(entry =>
                        entry.Change != DungeonEntityMembershipChange.Matched
                        && string.Equals(entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                            "characters", StringComparison.Ordinal));
                    bool legacyCharacterPayloadChanged = floorEntityPlan.Any(operation =>
                        string.Equals(operation.Saved.Collection, "characters", StringComparison.Ordinal));
                    if (legacyCharacterMembershipChanged || legacyCharacterPayloadChanged)
                        throw new NotSupportedException(
                            "Schema 16 character list identities cannot safely restore monster membership or state deltas; "
                            + "the vanilla save can still load, but the generated dungeon sidecar is partial.");
                }
            }

            // Prepare Warp membership and ordering in the exact order persisted by the snapshot.
            // The adapter reuses factory-created objects and creates only validated vanilla Warps.
            var preparedWarpCollections = new List<DungeonWarpCollectionRestoreAdapter.PreparedRestore>();
            var preparedObjectCollections = new List<DungeonObjectsCollectionRestoreAdapter.PreparedRestore>();
            var preparedTerrainFeatureCollections = new List<DungeonTerrainFeaturesCollectionRestoreAdapter.PreparedRestore>();
            var preparedCharacterCollections = new List<DungeonCharactersCollectionRestoreAdapter.PreparedRestore>();
            var preparedLargeTerrainFeatureCollections = new List<DungeonLargeTerrainFeaturesCollectionRestoreAdapter.PreparedRestore>();
            var preparedResourceClumpCollections = new List<DungeonResourceClumpsCollectionRestoreAdapter.PreparedRestore>();
            var preparedDebrisCollections = new List<DungeonDebrisCollectionRestoreAdapter.PreparedRestore>();
            foreach (var target in targets)
            {
                DungeonEntityDto[] savedWarps = target.Saved.Collections
                    .Where(entity => string.Equals(entity.Collection, "warps", StringComparison.Ordinal))
                    .ToArray();
                DungeonWarpCollectionRestoreAdapter.PreparedRestore warpRestore =
                    DungeonWarpCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], savedWarps,
                        target.Saved.MapWidth, target.Saved.MapHeight);
                if (warpRestore.HasChanges)
                    preparedWarpCollections.Add(warpRestore);

                DungeonObjectsCollectionRestoreAdapter.PreparedRestore objectRestore =
                    DungeonObjectsCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], entityRegistry);
                if (objectRestore.HasChanges)
                    preparedObjectCollections.Add(objectRestore);

                DungeonTerrainFeaturesCollectionRestoreAdapter.PreparedRestore terrainFeatureRestore =
                    DungeonTerrainFeaturesCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], entityRegistry);
                if (terrainFeatureRestore.HasChanges)
                    preparedTerrainFeatureCollections.Add(terrainFeatureRestore);

                DungeonCharactersCollectionRestoreAdapter.PreparedRestore characterRestore =
                    DungeonCharactersCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], entityRegistry);
                if (characterRestore.HasChanges)
                    preparedCharacterCollections.Add(characterRestore);

                DungeonLargeTerrainFeaturesCollectionRestoreAdapter.PreparedRestore largeTerrainFeatureRestore =
                    DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], entityRegistry);
                if (largeTerrainFeatureRestore.HasChanges)
                    preparedLargeTerrainFeatureCollections.Add(largeTerrainFeatureRestore);

                DungeonResourceClumpsCollectionRestoreAdapter.PreparedRestore resourceClumpRestore =
                    DungeonResourceClumpsCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], entityRegistry);
                if (resourceClumpRestore.HasChanges)
                    preparedResourceClumpCollections.Add(resourceClumpRestore);

                DungeonDebrisCollectionRestoreAdapter.PreparedRestore debrisRestore =
                    DungeonDebrisCollectionRestoreAdapter.Prepare(target.Location,
                        membershipPlans[target.Saved.Name], entityRegistry,
                        runtimeEntitiesByFloor[target.Saved.Name]);
                if (debrisRestore.HasChanges)
                    preparedDebrisCollections.Add(debrisRestore);
            }

            // Factory output may contain incidental generated entities even when the DTO
            // has none. Compare persisted collection counts and scalars before map writes.
            List<DungeonLocationState> factoryStates = DungeonLocationState.Capture(targets.Select(target => target.Location));
            var factoryByName = factoryStates.ToDictionary(state => state.LocationName, StringComparer.Ordinal);
            foreach (var target in targets)
            {
                DungeonLocationState generated = factoryByName[target.Saved.Name];

                var savedCounts = target.Saved.Collections.GroupBy(entity => entity.Collection, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
                IReadOnlyList<string> countMismatches =
                    DungeonEntityCountCompatibility.FindMismatches(savedCounts, generated.Counts);
                string[] nonMutationCountMismatches = countMismatches
                    .Where(mismatch => !mismatch.StartsWith("warps:", StringComparison.Ordinal)
                        && !mismatch.StartsWith("objects:", StringComparison.Ordinal)
                        && !mismatch.StartsWith("terrainFeatures:", StringComparison.Ordinal)
                        && !mismatch.StartsWith("characters:", StringComparison.Ordinal)
                        && !mismatch.StartsWith("largeTerrainFeatures:", StringComparison.Ordinal)
                        && !mismatch.StartsWith("resourceClumps:", StringComparison.Ordinal)
                        && !mismatch.StartsWith("debris:", StringComparison.Ordinal))
                    .ToArray();
                if (nonMutationCountMismatches.Length > 0)
                    throw new InvalidOperationException("Factory-generated entity counts differ from saved DTO at "
                        + target.Saved.Name + ": " + string.Join("; ", nonMutationCountMismatches.Take(12))
                        + "; entity adapter coverage is required before restore.");

                DungeonEntityCollectionDeltaPlan membership = membershipPlans[target.Saved.Name];
                DungeonObjectsCollectionRestoreAdapter.PreparedRestore? objectCollection =
                    preparedObjectCollections.FirstOrDefault(prepared => ReferenceEquals(prepared.Location, target.Location));
                savedCounts.TryGetValue("objects", out int savedObjectCount);
                generated.Counts.TryGetValue("objects", out int generatedObjectCount);
                int plannedObjectCount = generatedObjectCount
                    - (objectCollection == null ? 0 : DungeonObjectsCollectionRestoreAdapter.CountRemovals(objectCollection));
                if (savedObjectCount != plannedObjectCount)
                    throw new InvalidOperationException("Planned object membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedObjectCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedObjectCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

                DungeonTerrainFeaturesCollectionRestoreAdapter.PreparedRestore? terrainFeatureCollection =
                    preparedTerrainFeatureCollections.FirstOrDefault(prepared => ReferenceEquals(prepared.Location, target.Location));
                savedCounts.TryGetValue("terrainFeatures", out int savedTerrainFeatureCount);
                generated.Counts.TryGetValue("terrainFeatures", out int generatedTerrainFeatureCount);
                int plannedTerrainFeatureCount = generatedTerrainFeatureCount
                    - (terrainFeatureCollection == null ? 0 : DungeonTerrainFeaturesCollectionRestoreAdapter.CountRemovals(terrainFeatureCollection));
                if (savedTerrainFeatureCount != plannedTerrainFeatureCount)
                    throw new InvalidOperationException("Planned terrain feature membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedTerrainFeatureCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedTerrainFeatureCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

                DungeonCharactersCollectionRestoreAdapter.PreparedRestore? characterCollection =
                    preparedCharacterCollections.FirstOrDefault(prepared => ReferenceEquals(prepared.Location, target.Location));
                savedCounts.TryGetValue("characters", out int savedCharacterCount);
                generated.Counts.TryGetValue("characters", out int generatedCharacterCount);
                int plannedCharacterCount = generatedCharacterCount
                    - (characterCollection == null ? 0 : DungeonCharactersCollectionRestoreAdapter.CountRemovals(characterCollection));
                if (savedCharacterCount != plannedCharacterCount)
                    throw new InvalidOperationException("Planned character membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedCharacterCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedCharacterCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

                DungeonLargeTerrainFeaturesCollectionRestoreAdapter.PreparedRestore? largeTerrainFeatureCollection =
                    preparedLargeTerrainFeatureCollections.FirstOrDefault(prepared => ReferenceEquals(prepared.Location, target.Location));
                savedCounts.TryGetValue("largeTerrainFeatures", out int savedLargeTerrainFeatureCount);
                generated.Counts.TryGetValue("largeTerrainFeatures", out int generatedLargeTerrainFeatureCount);
                int plannedLargeTerrainFeatureCount = generatedLargeTerrainFeatureCount
                    - (largeTerrainFeatureCollection == null ? 0 : DungeonLargeTerrainFeaturesCollectionRestoreAdapter.CountRemovals(largeTerrainFeatureCollection));
                if (savedLargeTerrainFeatureCount != plannedLargeTerrainFeatureCount)
                    throw new InvalidOperationException("Planned large terrain feature membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedLargeTerrainFeatureCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedLargeTerrainFeatureCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

                DungeonResourceClumpsCollectionRestoreAdapter.PreparedRestore? resourceClumpCollection =
                    preparedResourceClumpCollections.FirstOrDefault(prepared => ReferenceEquals(prepared.Location, target.Location));
                savedCounts.TryGetValue("resourceClumps", out int savedResourceClumpCount);
                generated.Counts.TryGetValue("resourceClumps", out int generatedResourceClumpCount);
                int plannedResourceClumpCount = generatedResourceClumpCount
                    - (resourceClumpCollection == null ? 0 : DungeonResourceClumpsCollectionRestoreAdapter.CountRemovals(resourceClumpCollection));
                if (savedResourceClumpCount != plannedResourceClumpCount)
                    throw new InvalidOperationException("Planned ResourceClump membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedResourceClumpCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedResourceClumpCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

                DungeonDebrisCollectionRestoreAdapter.PreparedRestore? debrisCollection =
                    preparedDebrisCollections.FirstOrDefault(prepared => ReferenceEquals(prepared.Location, target.Location));
                savedCounts.TryGetValue("debris", out int savedDebrisCount);
                generated.Counts.TryGetValue("debris", out int generatedDebrisCount);
                int plannedDebrisCount = generatedDebrisCount
                    + (debrisCollection == null ? 0 : DungeonDebrisCollectionRestoreAdapter.CountAdditions(debrisCollection))
                    - membership.Removals.Count(entry => string.Equals(
                        entry.Generated?.State.Collection, "debris", StringComparison.Ordinal));
                if (savedDebrisCount != plannedDebrisCount)
                    throw new InvalidOperationException("Planned Debris membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedDebrisCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedDebrisCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

                int matchedDebrisCount = membership.Entries.Count(entry =>
                    entry.Change == DungeonEntityMembershipChange.Matched
                    && string.Equals(entry.Saved?.Collection, "debris", StringComparison.Ordinal));
                int addedDebrisCount = debrisCollection == null
                    ? 0
                    : DungeonDebrisCollectionRestoreAdapter.CountAdditions(debrisCollection);
                if (savedDebrisCount > 0 || generatedDebrisCount > 0)
                    ModLog.Info("Generated-floor Debris preflight passed: location=" + target.Saved.Name
                        + ", saved=" + savedDebrisCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", factory=" + generatedDebrisCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", matched=" + matchedDebrisCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", additions=" + addedDebrisCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", removals=0.");

                savedCounts.TryGetValue("warps", out int savedWarpCount);
                generated.Counts.TryGetValue("warps", out int generatedWarpCount);
                int plannedWarpCount = generatedWarpCount
                    + membership.Additions.Count(entry => string.Equals(entry.Saved?.Collection, "warps", StringComparison.Ordinal))
                    - membership.Removals.Count(entry => string.Equals(entry.Generated?.State.Collection, "warps", StringComparison.Ordinal));
                if (savedWarpCount != plannedWarpCount)
                    throw new InvalidOperationException("Planned Warp membership does not match the saved count at "
                        + target.Saved.Name + ": saved=" + savedWarpCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", planned=" + plannedWarpCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
                IReadOnlyList<string> scalarMismatches = DungeonStateCapture.CompareScalarsWithRuntime(target.Saved, target.Location);
                if (scalarMismatches.Count > 0)
                    throw new InvalidOperationException("Factory-generated floor scalars differ from saved DTO at "
                        + target.Saved.Name + ": " + string.Join(",", scalarMismatches.Take(12))
                        + "; scalar restore adapters are required before restore.");
            }

            // Prepare mine mutable counters/pointers and volcano water/lava state before
            // any map or entity mutation. All dimensions and coordinates are validated here.
            var mineStatePlans = targets
                .Where(target => target.Location is MineShaft)
                .Select(target => DungeonMineMutableStateRestoreAdapter.Prepare(
                    (MineShaft)target.Location, target.Saved))
                .ToArray();
            var volcanoStatePlans = targets
                .Where(target => target.Location is VolcanoDungeon)
                .Select(target => DungeonVolcanoMutableStateRestoreAdapter.Prepare(
                    (VolcanoDungeon)target.Location, target.Saved))
                .ToArray();

            // Capture the exact original references for prepared replacement cells only.
            // PreparedRestore already excludes no-op cells, so rollback never reassigns them.
            var rollback = preparedMaps
                .Select(DungeonXTileRestoreAdapter.CaptureRollback)
                .ToArray();
            var entityRollback = targets
                .SelectMany(target => entityPlans[target.Saved.Name])
                .Select(operation => (Operation: operation, Snapshot: operation.Adapter.CaptureRollback(operation.Target)))
                .ToArray();
            var floorRandomRollback = targets
                .Select(target =>
                {
                    string memberName = target.Location is MineShaft ? "mineRandom" : "generationRandom";
                    object? randomValue = DungeonReflection.ReadMember(target.Location, memberName);
                    if (randomValue is not Random random)
                        throw new NotSupportedException("Generated floor Random instance is unavailable: " + target.Saved.Name);
                    return (Target: target, Random: random, State: DungeonRandomStateAdapter.Capture(random));
                }).ToArray();

            // Only enlist rollback for a mutation immediately before it starts. This avoids
            // running callbacks for untouched collections when an earlier step fails.
            var rollbackJournal = new DungeonRollbackJournal();
            try
            {
                for (int i = 0; i < preparedMaps.Length; i++)
                {
                    DungeonXTileRestoreAdapter.PreparedRestore preparedMap = preparedMaps[i];
                    var mapRollback = rollback[i];
                    rollbackJournal.Enlist("map cells[" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]",
                        () => DungeonXTileRestoreAdapter.RestoreRollback(mapRollback));
                    DungeonXTileRestoreAdapter.Apply(preparedMap);
                }

                // Remove missing terrain features before restoring retained feature payloads.
                // Flooring/HoeDirt removal callbacks update neighboring draw masks; applying
                // saved payloads afterwards re-establishes the exact snapshot state.
                foreach (DungeonTerrainFeaturesCollectionRestoreAdapter.PreparedRestore terrainFeatureCollection in preparedTerrainFeatureCollections)
                {
                    var prepared = terrainFeatureCollection;
                    rollbackJournal.Enlist("terrain feature collection", () =>
                        DungeonTerrainFeaturesCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonTerrainFeaturesCollectionRestoreAdapter.Apply(terrainFeatureCollection);
                    if (!DungeonTerrainFeaturesCollectionRestoreAdapter.Verify(terrainFeatureCollection))
                        throw new InvalidOperationException("Dungeon TerrainFeature collection membership verification failed.");
                }

                foreach (DungeonLargeTerrainFeaturesCollectionRestoreAdapter.PreparedRestore largeTerrainFeatureCollection in preparedLargeTerrainFeatureCollections)
                {
                    var prepared = largeTerrainFeatureCollection;
                    rollbackJournal.Enlist("large terrain feature collection", () =>
                        DungeonLargeTerrainFeaturesCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Apply(largeTerrainFeatureCollection);
                    if (!DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Verify(largeTerrainFeatureCollection))
                        throw new InvalidOperationException("Dungeon large terrain feature membership verification failed.");
                }

                foreach (DungeonResourceClumpsCollectionRestoreAdapter.PreparedRestore resourceClumpCollection in preparedResourceClumpCollections)
                {
                    var prepared = resourceClumpCollection;
                    rollbackJournal.Enlist("resource clump collection", () =>
                        DungeonResourceClumpsCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonResourceClumpsCollectionRestoreAdapter.Apply(resourceClumpCollection);
                    if (!DungeonResourceClumpsCollectionRestoreAdapter.Verify(resourceClumpCollection))
                        throw new InvalidOperationException("Dungeon ResourceClump collection membership verification failed.");
                }

                foreach (DungeonCharactersCollectionRestoreAdapter.PreparedRestore characterCollection in preparedCharacterCollections)
                {
                    var prepared = characterCollection;
                    rollbackJournal.Enlist("character collection", () =>
                        DungeonCharactersCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonCharactersCollectionRestoreAdapter.Apply(characterCollection);
                    if (!DungeonCharactersCollectionRestoreAdapter.Verify(characterCollection))
                        throw new InvalidOperationException("Dungeon Character collection membership verification failed.");
                }

                foreach (var entry in entityRollback)
                {
                    var rollbackEntry = entry;
                    rollbackJournal.Enlist("entity " + entry.Operation.Saved.Collection + "/" + entry.Operation.Saved.Key, () =>
                        rollbackEntry.Operation.Adapter.Rollback(rollbackEntry.Operation.Target, rollbackEntry.Snapshot));
                    entry.Operation.Adapter.Apply(entry.Operation.Target, entry.Operation.Saved);
                    if (!entry.Operation.Adapter.Verify(entry.Operation.Target, entry.Operation.Saved))
                        throw new InvalidOperationException("Dungeon entity restore verification failed at "
                            + entry.Operation.Saved.Collection + "/" + entry.Operation.Saved.Key);
                }

                // Restore the saved per-floor RNG stream after factory generation. Volcano's
                // stream is compared before mutation to prove deterministic GenerateLevel.
                foreach (var randomSnapshot in floorRandomRollback)
                {
                    DungeonRandomStateDto savedRandom = randomSnapshot.Target.Saved.Kind == "mine"
                        ? randomSnapshot.Target.Saved.MineRandomState
                            ?? throw new InvalidDataException("Saved mine Random state is missing: " + randomSnapshot.Target.Saved.Name)
                        : randomSnapshot.Target.Saved.VolcanoRandomState
                            ?? throw new InvalidDataException("Saved Volcano generationRandom state is missing: " + randomSnapshot.Target.Saved.Name);
                    if (randomSnapshot.Target.Location is VolcanoDungeon
                        && !DungeonRandomStateAdapter.Verify(randomSnapshot.Random, savedRandom))
                        throw new InvalidOperationException("Volcano generationRandom factory state mismatch: "
                            + randomSnapshot.Target.Saved.Name);
                    var captured = randomSnapshot;
                    rollbackJournal.Enlist("floor Random " + randomSnapshot.Target.Saved.Name, () =>
                        DungeonRandomStateAdapter.Restore(captured.Random, captured.State));
                    DungeonRandomStateAdapter.Restore(randomSnapshot.Random, savedRandom);
                    if (!DungeonRandomStateAdapter.Verify(randomSnapshot.Random, savedRandom))
                        throw new InvalidOperationException("Generated floor Random state verification failed: "
                            + randomSnapshot.Target.Saved.Name);
                }

                foreach (DungeonMineMutableStateRestoreAdapter.PreparedRestore mineState in mineStatePlans)
                {
                    var prepared = mineState;
                    rollbackJournal.Enlist("mine mutable state", () =>
                        DungeonMineMutableStateRestoreAdapter.RestoreRollback(prepared));
                    DungeonMineMutableStateRestoreAdapter.Apply(mineState);
                }

                foreach (DungeonVolcanoMutableStateRestoreAdapter.PreparedRestore volcanoState in volcanoStatePlans)
                {
                    var prepared = volcanoState;
                    rollbackJournal.Enlist("volcano mutable state", () =>
                        DungeonVolcanoMutableStateRestoreAdapter.RestoreRollback(prepared));
                    DungeonVolcanoMutableStateRestoreAdapter.Apply(volcanoState);
                }

                foreach (DungeonWarpCollectionRestoreAdapter.PreparedRestore warpCollection in preparedWarpCollections)
                {
                    var prepared = warpCollection;
                    rollbackJournal.Enlist("warp collection", () =>
                        DungeonWarpCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonWarpCollectionRestoreAdapter.Apply(warpCollection);
                    if (!DungeonWarpCollectionRestoreAdapter.Verify(warpCollection))
                        throw new InvalidOperationException("Dungeon Warp collection membership/order verification failed.");
                }

                foreach (DungeonObjectsCollectionRestoreAdapter.PreparedRestore objectCollection in preparedObjectCollections)
                {
                    var prepared = objectCollection;
                    rollbackJournal.Enlist("object collection", () =>
                        DungeonObjectsCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonObjectsCollectionRestoreAdapter.Apply(objectCollection);
                    if (!DungeonObjectsCollectionRestoreAdapter.Verify(objectCollection))
                        throw new InvalidOperationException("Dungeon Object collection membership verification failed.");
                }

                foreach (DungeonDebrisCollectionRestoreAdapter.PreparedRestore debrisCollection in preparedDebrisCollections)
                {
                    var prepared = debrisCollection;
                    rollbackJournal.Enlist("Debris collection", () =>
                        DungeonDebrisCollectionRestoreAdapter.RestoreRollback(prepared));
                    DungeonDebrisCollectionRestoreAdapter.Apply(debrisCollection);
                    if (!DungeonDebrisCollectionRestoreAdapter.Verify(debrisCollection))
                        throw new InvalidOperationException("Dungeon Debris collection membership/GUID/order verification failed.");
                    ModLog.Info("Generated-floor Debris collection applied: location="
                        + debrisCollection.Location.Name
                        + ", additions=" + debrisCollection.Entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + ", GUID/order verified.");
                }

                // Re-capture the complete DTO while rollback is still available. This validates
                // the final map, scalar, RNG and entity state together, not just adapter-local writes.
                DungeonStateDocument actualDocument = DungeonStateCapture.Capture(
                    targets.Select(target => target.Location));
                _ = actualDocument.Serialize();
                IReadOnlyList<string> postRestoreMismatches =
                    DungeonFloorRestoreVerification.FindMismatches(document.Floors, actualDocument.Floors);
                if (postRestoreMismatches.Count > 0)
                    throw new InvalidOperationException("Generated dungeon post-restore verification failed: "
                        + string.Join("; ", postRestoreMismatches.Take(12)));

                // Keep post-apply validation and result capture inside the rollback scope.
                // A failure after the final tile, entity, or volcano-state write must restore every floor.
                DynamicLocationRestoreResult restored = CaptureCurrentGeneratedLocations(expectedCurrentFloorName);
                ModLog.Info("Generated dungeon map and supported entity DTOs restored transactionally for "
                    + targets.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " floors. Unsupported entity types and deltas remain fail-closed.");
                return restored;
            }
            catch (Exception applyError)
            {
                IReadOnlyList<Exception> rollbackErrors = rollbackJournal.Rollback();
                if (rollbackErrors.Count > 0)
                    throw new AggregateException("Dungeon map restore failed and global map rollback was incomplete.",
                        new[] { applyError }.Concat(rollbackErrors));
                throw;
            }
        });
    }

    public static bool IsGeneratedLocationName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return MineShaft.IsGeneratedLevel(name) || VolcanoDungeon.IsGeneratedLevel(name);
    }

    private static void DisposeOnlyTargetContent(object location, FieldInfo? contentField, string targetFloorName)
    {
        if (contentField == null)
            throw new NotSupportedException("Exact mapContent field is unavailable for target floor " + targetFloorName + ".");
        object content = contentField.GetValue(location)
            ?? throw new NotSupportedException("Target floor mapContent is null: " + targetFloorName + ".");
        try
        {
            if (content is IDisposable disposable)
                disposable.Dispose();
            else
            {
                MethodInfo? dispose = content.GetType().GetMethod(
                    "Dispose", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null, types: Type.EmptyTypes, modifiers: null);
                if (dispose == null)
                    throw new NotSupportedException("Target floor mapContent has no exact parameterless Dispose method: " + targetFloorName + ".");
                dispose.Invoke(content, null);
            }
        }
        catch (Exception ex)
        {
            ModLog.Error("Unable to dispose only target generated floor cache '" + targetFloorName
                + "' without gameplay cleanup: " + ex.GetType().Name + ": " + ex.Message);
            throw;
        }
    }

    /// <summary>
    /// Remove only the generated floor being quick-loaded. Other cached floors and their
    /// content managers remain live and untouched.
    /// </summary>
    public static void ClearGeneratedCachesForLoad(string targetFloorName)
    {
        if (string.IsNullOrWhiteSpace(targetFloorName) || !IsGeneratedLocationName(targetFloorName))
            throw new ArgumentException("A generated current-floor name is required.", nameof(targetFloorName));

        MineShaft[] removedMineLevels = MineShaft.activeMines
            .Where(level => string.Equals(level.NameOrUniqueName, targetFloorName, StringComparison.Ordinal))
            .ToArray();
        VolcanoDungeon[] removedVolcanoLevels = VolcanoDungeon.activeLevels
            .Where(level => string.Equals(level.NameOrUniqueName, targetFloorName, StringComparison.Ordinal))
            .ToArray();
        GameLocation[] matches = Game1.locations
            .Where(location => IsGeneratedLocation(location)
                && string.Equals(location.NameOrUniqueName, targetFloorName, StringComparison.Ordinal))
            .ToArray();

        GameLocation? oldCurrentLocation = Game1.currentLocation;
        bool currentIsTarget = oldCurrentLocation != null && IsGeneratedLocation(oldCurrentLocation)
            && string.Equals(oldCurrentLocation.NameOrUniqueName, targetFloorName, StringComparison.Ordinal);
        GameLocation? safeCurrentLocation = null;
        if (currentIsTarget)
        {
            safeCurrentLocation = Game1.locations.FirstOrDefault(location => location != null
                && !IsGeneratedLocation(location)
                && !string.Equals(location.NameOrUniqueName, targetFloorName, StringComparison.Ordinal));
            if (safeCurrentLocation == null)
                throw new InvalidOperationException("Cannot detach the stale current generated floor because no non-target location is available.");

        }

        var targetInstances = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in matches) targetInstances.Add(location);
        foreach (MineShaft level in removedMineLevels) targetInstances.Add(level);
        foreach (VolcanoDungeon level in removedVolcanoLevels) targetInstances.Add(level);
        if (currentIsTarget && oldCurrentLocation != null) targetInstances.Add(oldCurrentLocation);

        FieldInfo? mineContentField = targetInstances.Any(location => location is MineShaft)
            ? typeof(MineShaft).GetField("mapContent", BindingFlags.Instance | BindingFlags.NonPublic)
            : null;
        FieldInfo? volcanoContentField = targetInstances.Any(location => location is VolcanoDungeon)
            ? typeof(VolcanoDungeon).GetField("mapContent", BindingFlags.Instance | BindingFlags.NonPublic)
            : null;

        // Dispose only exact target instances; unrelated floor maps and content managers remain live.
        foreach (GameLocation location in targetInstances)
        {
            if (location is MineShaft mine)
                DisposeOnlyTargetContent(mine, mineContentField, targetFloorName);
            else if (location is VolcanoDungeon volcano)
                DisposeOnlyTargetContent(volcano, volcanoContentField, targetFloorName);
        }

        foreach (GameLocation location in targetInstances)
            Game1.locations.Remove(location);
        foreach (MineShaft level in removedMineLevels)
            MineShaft.activeMines.Remove(level);
        foreach (VolcanoDungeon level in removedVolcanoLevels)
            VolcanoDungeon.activeLevels.Remove(level);

        int removedLookupEntries = DungeonLocationLookupCache.RemoveRuntimeTargetEntries(
            typeof(Game1), targetFloorName, targetInstances);
        if (currentIsTarget && safeCurrentLocation != null)
            Game1.currentLocation = safeCurrentLocation;

        ModLog.Info("QuickLoad cache invalidation scoped to current floor only: " + targetFloorName
            + "; removedLookupEntries=" + removedLookupEntries
            + "; detachedStaleCurrentLocation=" + currentIsTarget
            + "; other generated floors were retained.");
    }

    /// <summary>
    /// Resolve only the saved floor by its persisted identity. During SaveLoadedLocations,
    /// Stardew has restored location data but hasn't assigned the new currentLocation yet;
    /// using Game1.currentLocation at that stage would inspect the previous world instead.
    /// </summary>
    public static DynamicLocationRestoreResult CaptureCurrentGeneratedLocations(string expectedFloorName)
    {
        if (string.IsNullOrWhiteSpace(expectedFloorName) || !IsGeneratedLocationName(expectedFloorName))
            return new DynamicLocationRestoreResult(Array.Empty<MineShaft>(), Array.Empty<VolcanoDungeon>());

        if (MineShaft.IsGeneratedLevel(expectedFloorName))
        {
            var matches = new HashSet<MineShaft>(ReferenceEqualityComparer.Instance);
            foreach (MineShaft mine in Game1.locations.OfType<MineShaft>())
                if (string.Equals(mine.NameOrUniqueName, expectedFloorName, StringComparison.Ordinal))
                    matches.Add(mine);
            foreach (MineShaft mine in MineShaft.activeMines)
                if (string.Equals(mine.NameOrUniqueName, expectedFloorName, StringComparison.Ordinal))
                    matches.Add(mine);
            // During SaveLoadedLocations Game1.currentLocation can still point at the
            // previous-world instance that was just evicted. Use it only as a last resort
            // when the restored world collections contain no target instance.
            if (matches.Count == 0 && Game1.currentLocation is MineShaft currentMine
                && string.Equals(currentMine.NameOrUniqueName, expectedFloorName, StringComparison.Ordinal))
                matches.Add(currentMine);
            if (matches.Count != 1)
                throw new InvalidOperationException("Expected exactly one live instance of saved mine floor "
                    + expectedFloorName + "; found " + matches.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
            return new DynamicLocationRestoreResult(matches.ToArray(), Array.Empty<VolcanoDungeon>());
        }

        var volcanoMatches = new HashSet<VolcanoDungeon>(ReferenceEqualityComparer.Instance);
        foreach (VolcanoDungeon level in Game1.locations.OfType<VolcanoDungeon>())
            if (string.Equals(level.NameOrUniqueName, expectedFloorName, StringComparison.Ordinal))
                volcanoMatches.Add(level);
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
            if (string.Equals(level.NameOrUniqueName, expectedFloorName, StringComparison.Ordinal))
                volcanoMatches.Add(level);
        if (volcanoMatches.Count == 0 && Game1.currentLocation is VolcanoDungeon currentVolcano
            && string.Equals(currentVolcano.NameOrUniqueName, expectedFloorName, StringComparison.Ordinal))
            volcanoMatches.Add(currentVolcano);
        if (volcanoMatches.Count != 1)
            throw new InvalidOperationException("Expected exactly one live instance of saved volcano floor "
                + expectedFloorName + "; found " + volcanoMatches.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        return new DynamicLocationRestoreResult(Array.Empty<MineShaft>(), volcanoMatches.ToArray());
    }

    private static bool IsGeneratedLocation(GameLocation? location)
    {
        return location is MineShaft mine && IsGeneratedMine(mine)
            || location is VolcanoDungeon volcano && IsGeneratedVolcano(volcano);
    }

    private static bool IsGeneratedMine(MineShaft? mine)
    {
        return mine != null && MineShaft.IsGeneratedLevel(mine.NameOrUniqueName);
    }

    private static bool IsGeneratedVolcano(VolcanoDungeon? level)
    {
        return level != null && VolcanoDungeon.IsGeneratedLevel(level.NameOrUniqueName);
    }

    private static void Add(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
    {
        if (location != null && visited.Add(location))
            result.Add(location);
    }
}

internal sealed class DynamicLocationRestoreResult
{
    public DynamicLocationRestoreResult(IReadOnlyCollection<MineShaft> mines, IReadOnlyCollection<VolcanoDungeon> volcanoLevels)
    {
        this.MineCount = mines.Count;
        this.VolcanoCount = volcanoLevels.Count;
        this.MineNames = mines.Select(location => location.NameOrUniqueName).ToArray();
        this.VolcanoNames = volcanoLevels.Select(location => location.NameOrUniqueName).ToArray();
    }

    public int MineCount { get; }
    public int VolcanoCount { get; }
    public string[] MineNames { get; }
    public string[] VolcanoNames { get; }

    public string Describe()
    {
        return "mineLevels=" + this.MineCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " [" + string.Join(",", this.MineNames) + "]"
            + ", volcanoLevels=" + this.VolcanoCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " [" + string.Join(",", this.VolcanoNames) + "]";
    }
}
