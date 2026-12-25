using System.Reflection;
using System.Runtime.CompilerServices;
using System.Collections;
using xTile.Dimensions;
using xTile.Layers;
using xTile.Tiles;
using StardewValley;
using StardewValley.Objects;
using StardewValley.Locations;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void ProbeGeneratedFloorClassifier()
{
    Require(MineShaft.IsGeneratedLevel("UndergroundMine90"),
        "MineShaft did not classify a generated mine floor name.");
    Require(MineShaft.IsGeneratedLevel("UndergroundMine122"),
        "MineShaft did not classify a high generated mine floor name.");
    Require(!MineShaft.IsGeneratedLevel("Farm"),
        "MineShaft incorrectly classified an ordinary world location as a generated floor.");
    Require(VolcanoDungeon.IsGeneratedLevel("VolcanoDungeon0"),
        "VolcanoDungeon did not classify its first generated floor.");
    Require(VolcanoDungeon.IsGeneratedLevel("VolcanoDungeon1"),
        "VolcanoDungeon did not classify a later generated floor.");
    Require(!VolcanoDungeon.IsGeneratedLevel("Custom_HighlandsCavern"),
        "VolcanoDungeon incorrectly classified an SVE custom map as a generated volcano floor.");
    Console.WriteLine("PASS: exact Stardew 1.6.15.3 generated mine/volcano name classification; ordinary and SVE custom locations stay outside the generated-floor classifier");
}

static void ProbeVanillaFurniturePassThrough(Assembly quickSave)
{
    Type dtoType = quickSave.GetType("QuickSave.Core.DungeonEntityDto", throwOnError: true)!;
    Type factoryType = quickSave.GetType("QuickSave.Core.DungeonVanillaPassThroughAdapterFactory", throwOnError: true)!;
    MethodInfo create = factoryType.GetMethod("Create", BindingFlags.Static | BindingFlags.Public)!;
    Type listType = typeof(List<>).MakeGenericType(dtoType);
    IList entities = (IList)Activator.CreateInstance(listType)!;

    static void Set(object target, string name, object? value) =>
        target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(target, value);

    object vanillaFurniture = Activator.CreateInstance(dtoType, nonPublic: true)!;
    Set(vanillaFurniture, "Collection", "furniture");
    Set(vanillaFurniture, "TypeId", typeof(Furniture).AssemblyQualifiedName);
    Set(vanillaFurniture, "Key", "furniture:1");
    Set(vanillaFurniture, "PayloadFormat", "json");
    Set(vanillaFurniture, "Payload", "{}");
    entities.Add(vanillaFurniture);

    object moddedFurniture = Activator.CreateInstance(dtoType, nonPublic: true)!;
    Set(moddedFurniture, "Collection", "furniture");
    Set(moddedFurniture, "TypeId", "Modded.Furniture, ModdedAssembly");
    Set(moddedFurniture, "Key", "furniture:2");
    Set(moddedFurniture, "PayloadFormat", "json");
    Set(moddedFurniture, "Payload", "{}");
    entities.Add(moddedFurniture);

    object adapters = create.Invoke(null, new object[] { entities })!;
    int count = Convert.ToInt32(adapters.GetType().GetProperty("Count")!.GetValue(adapters),
        System.Globalization.CultureInfo.InvariantCulture);
    Require(count == 1, "Furniture pass-through factory must register only exact vanilla Furniture types.");
    object adapter = ((IEnumerable)adapters).Cast<object>().Single();
    string runtimeTypeId = Convert.ToString(adapter.GetType().GetProperty("RuntimeTypeId")!.GetValue(adapter),
        System.Globalization.CultureInfo.InvariantCulture)!;
    Require(runtimeTypeId == typeof(Furniture).AssemblyQualifiedName,
        "Furniture pass-through factory registered an unexpected runtime type.");
    Console.WriteLine("PASS: unchanged vanilla Furniture is allow-listed; unknown modded Furniture remains fail-closed");
}

static void ProbeXTileTileRestore(Assembly quickSave)
{
    var map = new xTile.Map("QuickSaveProbe");
    var sheet = new TileSheet("mine", map, "Maps/mine", new Size(4, 4), new Size(16, 16));
    map.AddTileSheet(sheet);
    var layer = new Layer("Back", map, new Size(2, 2), new Size(16, 16));
    map.AddLayer(layer);

    Type adapter = quickSave.GetType("QuickSave.Core.DungeonXTileRestoreAdapter", throwOnError: true)!;
    Type dtoType = quickSave.GetType("QuickSave.Core.DungeonTileDeltaDto", throwOnError: true)!;
    Type frameType = quickSave.GetType("QuickSave.Core.DungeonTileFrameDto", throwOnError: true)!;
    MethodInfo buildTile = adapter.GetMethod("BuildTile", BindingFlags.Static | BindingFlags.NonPublic)!;
    MethodInfo verifyTile = adapter.GetMethod("VerifyTile", BindingFlags.Static | BindingFlags.NonPublic)!;
    var sheets = new Dictionary<string, object>(StringComparer.Ordinal) { ["mine"] = sheet };

    static void Set(object target, string name, object? value) =>
        target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(target, value);
    static IDictionary Dictionary(object target, string name) =>
        (IDictionary)target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .GetValue(target)!;

    object dto = Activator.CreateInstance(dtoType, nonPublic: true)!;
    Set(dto, "TileType", "xTile.Tiles.StaticTile");
    Set(dto, "TileSheetId", "mine");
    Set(dto, "TileIndex", 1);
    Set(dto, "BlendMode", "Alpha");
    Dictionary(dto, "Properties")["NullAction"] = null;
    Dictionary(dto, "PropertyTypes")["NullAction"] = "System.String";

    object staticTile = buildTile.Invoke(null, new object?[]
        { dto, layer, sheets, typeof(StaticTile), typeof(AnimatedTile), typeof(xTile.ObjectModel.PropertyValue) })!;
    Require((bool)verifyTile.Invoke(null, new[] { staticTile, dto })!,
        "xTile StaticTile restore did not preserve a nullable string property.");
    Console.WriteLine("PASS: xTile StaticTile materialization and verification");

    Set(dto, "TileType", "xTile.Tiles.AnimatedTile");
    Set(dto, "FrameInterval", 100L);
    object frame = Activator.CreateInstance(frameType, nonPublic: true)!;
    Set(frame, "TileSheetId", "mine");
    Set(frame, "TileIndex", 2);
    Set(frame, "BlendMode", "Alpha");
    Dictionary(frame, "Properties")["NullFrame"] = null;
    Dictionary(frame, "PropertyTypes")["NullFrame"] = "System.String";
    ((IList)dtoType.GetProperty("Frames")!.GetValue(dto)!).Add(frame);

    object animatedTile = buildTile.Invoke(null, new object?[]
        { dto, layer, sheets, typeof(StaticTile), typeof(AnimatedTile), typeof(xTile.ObjectModel.PropertyValue) })!;
    Require((bool)verifyTile.Invoke(null, new[] { animatedTile, dto })!,
        "xTile AnimatedTile restore did not preserve nullable frame properties.");
    Console.WriteLine("PASS: xTile AnimatedTile materialization and verification");

    Set(dto, "TileType", "xTile.Tiles.StaticTile");
    Set(dto, "FrameInterval", 0L);
    ((IList)dtoType.GetProperty("Frames")!.GetValue(dto)!).Clear();

    var originalA = new StaticTile(layer, sheet, BlendMode.Alpha, 0);
    var originalB = new StaticTile(layer, sheet, BlendMode.Alpha, 3);
    layer.Tiles[0, 0] = originalA;
    layer.Tiles[1, 0] = originalB;

    Type changeType = adapter.GetNestedType("CellChange", BindingFlags.NonPublic)!;
    Type preparedType = adapter.GetNestedType("PreparedRestore", BindingFlags.NonPublic)!;
    Type changesType = typeof(List<>).MakeGenericType(changeType);
    PropertyInfo cellIndexer = layer.Tiles.GetType().GetProperty("Item",
        BindingFlags.Instance | BindingFlags.Public, null, null,
        new[] { typeof(int), typeof(int) }, null)
        ?? throw new MissingMemberException(layer.Tiles.GetType().FullName, "Item[Int32,Int32]");

    object CreateChange(int x, object before, object after)
    {
        object change = Activator.CreateInstance(changeType, nonPublic: true)!;
        Set(change, "Layer", layer);
        Set(change, "Tiles", layer.Tiles);
        Set(change, "Indexer", cellIndexer);
        Set(change, "X", x);
        Set(change, "Y", 0);
        Set(change, "Before", before);
        Set(change, "After", after);
        Set(change, "Expected", dto);
        return change;
    }

    object Prepare(params object[] changes)
    {
        IList list = (IList)Activator.CreateInstance(changesType)!;
        foreach (object change in changes) list.Add(change);
        ConstructorInfo constructor = preparedType.GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(string), changesType }, null)
            ?? throw new MissingMethodException(preparedType.FullName, ".ctor(String, List<CellChange>)");
        return constructor.Invoke(new object[] { "QuickSaveProbe", list });
    }

    MethodInfo applyPrepared = adapter.GetMethod("Apply", BindingFlags.Static | BindingFlags.Public,
        null, new[] { preparedType }, null)!;
    object brokenPrepared = Prepare(
        CreateChange(0, originalA, staticTile),
        CreateChange(1, originalB, "not-an-xTile-tile"));
    bool applyFailed = false;
    try
    {
        applyPrepared.Invoke(null, new[] { brokenPrepared });
    }
    catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
    {
        applyFailed = true;
    }
    Require(applyFailed, "xTile apply did not reject an invalid replacement tile.");
    Require(ReferenceEquals(layer.Tiles[0, 0], originalA)
        && ReferenceEquals(layer.Tiles[1, 0], originalB),
        "xTile apply failure did not roll back every touched cell reference.");
    Console.WriteLine("PASS: xTile partial apply failure restores exact original cell references");

    object successfulPrepared = Prepare(CreateChange(0, originalA, staticTile));
    applyPrepared.Invoke(null, new[] { successfulPrepared });
    Require(ReferenceEquals(layer.Tiles[0, 0], staticTile),
        "xTile apply did not install the prepared tile.");
    MethodInfo captureRollback = adapter.GetMethod("CaptureRollback",
        BindingFlags.Static | BindingFlags.Public, null, new[] { preparedType }, null)!;
    object rollback = captureRollback.Invoke(null, new[] { successfulPrepared })!;
    Type rollbackType = adapter.GetNestedType("RollbackSnapshot", BindingFlags.NonPublic)!;
    MethodInfo restoreRollback = adapter.GetMethod("RestoreRollback",
        BindingFlags.Static | BindingFlags.Public, null, new[] { rollbackType }, null)!;
    restoreRollback.Invoke(null, new[] { rollback });
    Require(ReferenceEquals(layer.Tiles[0, 0], originalA),
        "xTile explicit rollback did not restore the exact original cell reference.");
    Console.WriteLine("PASS: xTile successful apply and explicit rollback preserve exact cell references");
}

Assembly quickSave = Assembly.Load("QuickSave");
ProbeAndroidStorageCompatibility(quickSave);
ProbeGeneratedFloorClassifier();
ProbeLargeTerrainRuntimeShape();
ProbeNpcRuntimeShape();
ProbeDebrisCaptureFailsClosed(quickSave);
ProbeDebrisAndChunkShape();
ProbeDebrisChunkNetFieldsGraph(quickSave);
ProbeVanillaFurniturePassThrough(quickSave);
ProbeXTileTileRestore(quickSave);
Type propertyValueType = typeof(xTile.ObjectModel.PropertyValue);
ConstructorInfo stringPropertyConstructor = propertyValueType.GetConstructor(new[] { typeof(string) })
    ?? throw new MissingMethodException(propertyValueType.FullName, ".ctor(String)");
object nullStringProperty = stringPropertyConstructor.Invoke(new object?[] { null });
Type propertyCodec = quickSave.GetType("QuickSave.Core.XTilePropertyValueCodec", throwOnError: true)!;
MethodInfo unwrapPropertyValue = propertyCodec.GetMethod("Unwrap", BindingFlags.Static | BindingFlags.Public)!;
Require(unwrapPropertyValue.Invoke(null, new[] { nullStringProperty }) == null,
    "xTile PropertyValue did not preserve a null System.String value.");
Console.WriteLine("PASS: nullable xTile System.String PropertyValue round-trip");

Type codec = quickSave.GetType("QuickSave.Core.DungeonChestNetFieldsCodec", throwOnError: true)!;
Type adapter = quickSave.GetType("QuickSave.Core.DungeonChestRestoreAdapter", throwOnError: true)!;
MethodInfo capture = codec.GetMethod("Capture", BindingFlags.Static | BindingFlags.Public)!;
MethodInfo restore = codec.GetMethod("Restore", BindingFlags.Static | BindingFlags.Public)!;

var chest = new Chest();
FieldInfo lidFrame = typeof(Chest).GetField("currentLidFrame", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(Chest).FullName, "currentLidFrame");
lidFrame.SetValue(chest, chest.startingLidFrame.Value);
PropertyInfo itemsProperty = typeof(Chest).GetProperty("Items", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
    ?? throw new MissingMemberException(typeof(Chest).FullName, "Items");
object itemList = itemsProperty.GetValue(chest) ?? throw new InvalidOperationException("Chest item list is null.");
MethodInfo addItem = itemList.GetType().GetMethod("Add", BindingFlags.Instance | BindingFlags.Public)
    ?? throw new MissingMethodException(itemList.GetType().FullName, "Add");
addItem.Invoke(itemList, new object[] { new StardewValley.Object() });
FieldInfo openEventField = typeof(Chest).GetField("openChestEvent", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
FieldInfo mutexField = typeof(Chest).GetField("mutex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
object mutex = mutexField.GetValue(chest)!;
object? lockRequest = null;
for (Type? current = mutex.GetType(); current != null && lockRequest == null; current = current.BaseType)
{
    FieldInfo? requestField = current.GetField("lockRequest", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
    if (requestField != null)
        lockRequest = requestField.GetValue(mutex);
}
if (lockRequest == null) throw new MissingFieldException(mutex.GetType().FullName, "lockRequest");

static void ProbeNpcRuntimeShape()
{
    Type characterType = typeof(Game1).Assembly.GetType("StardewValley.Character", throwOnError: true)!;
    Type npcType = typeof(Game1).Assembly.GetType("StardewValley.NPC", throwOnError: true)!;
    Type farmAnimalType = typeof(Game1).Assembly.GetType("StardewValley.FarmAnimal", throwOnError: true)!;
    Type monsterType = typeof(Game1).Assembly.GetType("StardewValley.Monsters.Monster", throwOnError: true)!;
    Require(typeof(Character).IsAssignableFrom(npcType), "NPC must derive from Character.");
    Require(!monsterType.IsAssignableFrom(npcType), "NPC audit unexpectedly selected Monster.");

    static void RequirePlainField(Type type, string name)
    {
        FieldInfo? field = null;
        for (Type? current = type; current != null && field == null; current = current.BaseType)
            field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        Require(field != null, type.FullName + " is missing audited field " + name + ".");
        Require(field!.FieldType.FullName != null
            && !field.FieldType.FullName.StartsWith("Netcode.", StringComparison.Ordinal),
            type.FullName + "." + name + " unexpectedly resolves to a NetField.");
    }

    foreach (string name in new[]
        { "controller", "currentLocationRef", "cachedTile", "whoToFace", "xVelocity", "yVelocity" })
        RequirePlainField(characterType, name);
    foreach (string name in new[]
        { "schedule", "TemporaryDialogue", "temporaryController", "directionsToNewLocation",
          "textAboveHeadTimer", "currentScheduleDelay" })
        RequirePlainField(npcType, name);
    foreach (string name in new[]
        { "_followTarget", "foundGrass", "netHomeInterior", "pauseTimer", "hopOffset", "nextRipple" })
        RequirePlainField(farmAnimalType, name);
    Console.WriteLine("PASS: Stardew 1.6.15.3 NPC/Character/FarmAnimal state includes non-NetField references and runtime fields");
}

static void ProbeAndroidStorageCompatibility(Assembly quickSave)
{
    if (!OperatingSystem.IsAndroid())
    {
        Console.WriteLine("SKIP: Android private-storage FileOps probe requires an Android runtime");
        return;
    }

    Type storageResolver = quickSave.GetType("QuickSave.Core.StorageResolver", throwOnError: true)!;
    Type fileOps = quickSave.GetType("QuickSave.Core.FileOps", throwOnError: true)!;
    MethodInfo resolve = storageResolver.GetMethod("Resolve", BindingFlags.Static | BindingFlags.Public)!;
    MethodInfo writeDurable = fileOps.GetMethod("WriteAllBytesDurable", BindingFlags.Static | BindingFlags.Public)!;
    MethodInfo moveDirectory = fileOps.GetMethod("MoveDirectory", BindingFlags.Static | BindingFlags.Public)!;
    string root = Path.Combine(Path.GetTempPath(), "QuickSave-AndroidProbe-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        string modDirectory = Path.Combine(root, "mod");
        string savesRoot = Path.Combine(root, "saves");
        Directory.CreateDirectory(modDirectory);
        Directory.CreateDirectory(savesRoot);
        object primary = resolve.Invoke(null, new object[] { modDirectory, savesRoot })!;
        string primaryRoot = (string)primary.GetType().GetProperty("Root")!.GetValue(primary)!;
        bool primaryFallback = (bool)primary.GetType().GetProperty("IsFallback")!.GetValue(primary)!;
        Require(!primaryFallback && primaryRoot == Path.Combine(modDirectory, "QuickSaveData"),
            "Android StorageResolver did not select writable mod-private storage.");

        string target = Path.Combine(primaryRoot, "durable.bin");
        byte[] first = new byte[] { 1, 2, 3, 4 };
        byte[] second = new byte[] { 9, 8, 7, 6, 5 };
        writeDurable.Invoke(null, new object[] { target, first });
        writeDurable.Invoke(null, new object[] { target, second });
        Require(File.ReadAllBytes(target).SequenceEqual(second),
            "Android durable write/overwrite did not preserve the replacement bytes.");

        string moveSource = Path.Combine(root, "move-source");
        string moveTarget = Path.Combine(root, "move-target");
        Directory.CreateDirectory(moveSource);
        File.WriteAllBytes(Path.Combine(moveSource, "marker.bin"), second);
        moveDirectory.Invoke(null, new object[] { moveSource, moveTarget });
        Require(!Directory.Exists(moveSource)
            && File.ReadAllBytes(Path.Combine(moveTarget, "marker.bin")).SequenceEqual(second),
            "Android same-volume directory move did not preserve its contents.");

        string blockedModDirectory = Path.Combine(root, "blocked-mod");
        Directory.CreateDirectory(blockedModDirectory);
        File.WriteAllBytes(Path.Combine(blockedModDirectory, "QuickSaveData"), first);
        string fallbackSavesRoot = Path.Combine(root, "fallback-saves");
        object fallback = resolve.Invoke(null, new object[] { blockedModDirectory, fallbackSavesRoot })!;
        string fallbackRoot = (string)fallback.GetType().GetProperty("Root")!.GetValue(fallback)!;
        bool usedFallback = (bool)fallback.GetType().GetProperty("IsFallback")!.GetValue(fallback)!;
        Require(usedFallback && fallbackRoot == Path.Combine(fallbackSavesRoot, "QuickSaveAndroidData"),
            "Android StorageResolver did not use its dedicated saves-root fallback.");
        Console.WriteLine("PASS: Android private storage, durable overwrite, directory move, and fallback APIs");
    }
    finally
    {
        try { Directory.Delete(root, recursive: true); }
        catch (Exception ex) { Console.WriteLine("WARN: Android storage probe cleanup failed: " + ex.Message); }
    }
}

static void ProbeLargeTerrainRuntimeShape()
{
    Assembly gameAssembly = typeof(Game1).Assembly;
    Type fruitTreeType = gameAssembly.GetType("StardewValley.TerrainFeatures.FruitTree", throwOnError: true)!;
    Type giantCropType = gameAssembly.GetType("StardewValley.TerrainFeatures.GiantCrop", throwOnError: true)!;
    Type resourceClumpType = gameAssembly.GetType("StardewValley.TerrainFeatures.ResourceClump", throwOnError: true)!;
    Type terrainFeatureType = gameAssembly.GetType("StardewValley.TerrainFeatures.TerrainFeature", throwOnError: true)!;
    Require(resourceClumpType.IsAssignableFrom(giantCropType), "GiantCrop must retain its ResourceClump inheritance.");

    static FieldInfo RequireField(Type type, string name)
    {
        FieldInfo? field = null;
        for (Type? current = type; current != null && field == null; current = current.BaseType)
            field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        return field ?? throw new MissingFieldException(type.FullName, name);
    }
    static void RequirePlainField(Type type, string name)
    {
        FieldInfo field = RequireField(type, name);
        Require(field.FieldType.FullName != null
            && !field.FieldType.FullName.StartsWith("Netcode.", StringComparison.Ordinal),
            type.FullName + "." + name + " unexpectedly resolves to a NetField.");
    }
    static void RequireNetField(Type type, string name)
    {
        FieldInfo field = RequireField(type, name);
        Require(field.FieldType.FullName != null
            && field.FieldType.FullName.StartsWith("Netcode.", StringComparison.Ordinal),
            type.FullName + "." + name + " was expected to be a NetField.");
    }

    foreach (string name in new[]
        { "alpha", "destroy", "leaves", "maxShake", "shakeRotation", "shakeTimer", "texture" })
        RequirePlainField(fruitTreeType, name);
    RequirePlainField(terrainFeatureType, "_needsUpdate");
    RequirePlainField(terrainFeatureType, "isTemporarilyInvisible");
    RequirePlainField(resourceClumpType, "lastToolHitTicker");
    RequirePlainField(resourceClumpType, "shakeTimer");
    RequirePlainField(resourceClumpType, "texture");
    RequireNetField(giantCropType, "netId");
    Console.WriteLine("PASS: Stardew 1.6.15.3 FruitTree/GiantCrop audit confirms non-NetField state and GiantCrop inheritance");
}

static void ProbeDebrisCaptureFailsClosed(Assembly quickSave)
{
    Type debrisType = typeof(Game1).Assembly.GetType("StardewValley.Debris", throwOnError: true)!;
    object debris = RuntimeHelpers.GetUninitializedObject(debrisType);
    Type captureType = quickSave.GetType("QuickSave.Core.DungeonStateCapture", throwOnError: true)!;
    MethodInfo serialize = captureType.GetMethod("CaptureEntityPayloadJson",
        BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(captureType.FullName, "CaptureEntityPayloadJson");
    bool rejected = false;
    try
    {
        serialize.Invoke(null, new[] { debris });
    }
    catch (TargetInvocationException ex) when (ex.InnerException is NotSupportedException unsupported
        && unsupported.Message.Contains("Debris.Chunks", StringComparison.Ordinal))
    {
        rejected = true;
    }
    Require(rejected, "Debris payload serializer did not fail closed for an uninitialized/incomplete Debris object.");
    Console.WriteLine("PASS: entity payload serializer rejects uninitialized Debris before emitting an incomplete CLR/NetFields payload");
}

static void ProbeDebrisAndChunkShape()
{
    Version? gameVersion = typeof(Game1).Assembly.GetName().Version;
    Require(gameVersion == new Version(1, 6, 15, 3),
        "Debris runtime audit must run against Stardew Valley 1.6.15.3 references.");
    Type debrisType = typeof(Game1).Assembly.GetType("StardewValley.Debris", throwOnError: true)!;
    Type chunkType = typeof(Game1).Assembly.GetType("StardewValley.Chunk", throwOnError: true)!;

    static void DumpRuntimeShape(Type type)
    {
        for (Type? current = type; current != null; current = current.BaseType)
        {
            foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(field => field.Name, StringComparer.Ordinal))
                Console.WriteLine("AUDIT_FIELD " + current.FullName + "." + field.Name + " : "
                    + (field.FieldType.AssemblyQualifiedName ?? field.FieldType.FullName ?? field.FieldType.Name));
        }
        foreach (ConstructorInfo constructor in type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            Console.WriteLine("AUDIT_CTOR " + type.FullName + "(" + string.Join(", ", constructor.GetParameters()
                .Select(parameter => parameter.ParameterType.FullName + " " + parameter.Name)) + ")");
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(property => property.GetIndexParameters().Length == 0).OrderBy(property => property.Name, StringComparer.Ordinal))
            Console.WriteLine("AUDIT_PROPERTY " + type.FullName + "." + property.Name + " : "
                + (property.PropertyType.AssemblyQualifiedName ?? property.PropertyType.FullName ?? property.PropertyType.Name));
    }

    static void RequireField(Type type, string name, Type expectedType)
    {
        FieldInfo? field = null;
        for (Type? current = type; current != null && field == null; current = current.BaseType)
            field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        Require(field != null, type.FullName + " is missing required state field " + name + ".");
        Require(field!.FieldType == expectedType, type.FullName + "." + name
            + " has unexpected type " + field.FieldType.FullName + ".");
        Require(!field.FieldType.FullName!.StartsWith("Netcode.", StringComparison.Ordinal),
            type.FullName + "." + name + " was expected to be ordinary CLR state, not a NetField.");
    }

    DumpRuntimeShape(debrisType);
    DumpRuntimeShape(chunkType);
    RequireField(debrisType, "animationTimer", typeof(float));
    RequireField(debrisType, "isFishable", typeof(bool));
    RequireField(debrisType, "movingFinalYLevel", typeof(bool));
    RequireField(debrisType, "movingUp", typeof(bool));
    RequireField(debrisType, "relativeXPosition", typeof(float));
    RequireField(debrisType, "timeBeforeReturnToDroppingPlayer", typeof(int));
    RequireField(debrisType, "timeSinceDoneBouncing", typeof(float));
    RequireField(debrisType, "toHover", typeof(Character));

    RequireField(chunkType, "bob", typeof(float));
    RequireField(chunkType, "bounces", typeof(int));
    RequireField(chunkType, "hitWall", typeof(bool));
    RequireField(chunkType, "rotation", typeof(float));
    RequireField(chunkType, "rotationVelocity", typeof(float));
    PropertyInfo randomOffset = chunkType.GetProperty("randomOffset", BindingFlags.Instance
        | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingMemberException(chunkType.FullName, "randomOffset");
    Require(randomOffset.PropertyType == typeof(int),
        "Chunk.randomOffset has an unexpected runtime type.");
    Console.WriteLine("PASS: Stardew 1.6.15.3 Debris/Chunk audit confirms gameplay state outside NetFields");
}

static void ProbeDebrisChunkNetFieldsGraph(Assembly quickSave)
{
    if (!OperatingSystem.IsAndroid())
    {
        Console.WriteLine("SKIP: Debris/Chunk live NetFields graph requires the Android game runtime");
        return;
    }
    Type debrisType = typeof(Game1).Assembly.GetType("StardewValley.Debris", throwOnError: true)!;
    Type chunkType = typeof(Game1).Assembly.GetType("StardewValley.Chunk", throwOnError: true)!;
    Type serializableType = typeof(Game1).Assembly.GetType("Netcode.INetSerializable", throwOnError: true)!;

    static void Audit(object root, string label, Type serializable)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<(object Node, int Depth)>();
        queue.Enqueue((root, 0));
        int nodeCount = 0;
        int delegateCount = 0;
        while (queue.Count > 0)
        {
            var (node, depth) = queue.Dequeue();
            if (!visited.Add(node))
                throw new InvalidOperationException(label + " NetFields graph contains a shared or cyclic node.");
            if (++nodeCount > 512 || depth > 32)
                throw new InvalidOperationException(label + " NetFields graph exceeds audit bounds.");

            Type nodeType = node.GetType();
            Console.WriteLine("NETGRAPH_NODE " + label + " depth=" + depth + " type="
                + (nodeType.FullName ?? nodeType.Name));

            for (Type? current = nodeType; current != null; current = current.BaseType)
            {
                foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public
                    | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.GetValue(node) is not Delegate callbacks) continue;
                    foreach (Delegate callback in callbacks.GetInvocationList())
                    {
                        delegateCount++;
                        Console.WriteLine("NETGRAPH_CALLBACK " + label + " node="
                            + (nodeType.FullName ?? nodeType.Name) + " field=" + field.Name
                            + " target=" + (callback.Method.DeclaringType?.FullName ?? "unknown")
                            + "." + callback.Method.Name);
                    }
                }
            }

            MethodInfo? childrenMethod = null;
            for (Type? current = nodeType; current != null && childrenMethod == null; current = current.BaseType)
                childrenMethod = current.GetMethod("ForEachChild", BindingFlags.Instance
                    | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (childrenMethod == null) continue;
            var children = new List<object>();
            try
            {
                Type callbackType = childrenMethod.GetParameters().Single().ParameterType;
                Type childType = callbackType.GetGenericArguments().Single();
                var parameter = System.Linq.Expressions.Expression.Parameter(childType, "child");
                MethodInfo add = typeof(List<object>).GetMethod(nameof(List<object>.Add))!;
                var body = System.Linq.Expressions.Expression.Call(
                    System.Linq.Expressions.Expression.Constant(children),
                    add,
                    System.Linq.Expressions.Expression.Convert(parameter, typeof(object)));
                Delegate visitor = System.Linq.Expressions.Expression.Lambda(
                    callbackType, body, parameter).Compile();
                childrenMethod.Invoke(node, new object[] { visitor });
            }
            catch (TargetInvocationException ex)
            {
                throw new InvalidOperationException(label + " NetFields child enumeration failed.",
                    ex.InnerException ?? ex);
            }

            foreach (object child in children)
            {
                if (!serializable.IsInstanceOfType(child))
                    throw new InvalidOperationException(label + " NetFields child is not INetSerializable: "
                        + child.GetType().FullName);
                queue.Enqueue((child, depth + 1));
            }
        }
        Console.WriteLine("NETGRAPH_SUMMARY " + label + " nodes=" + nodeCount
            + " callbacks=" + delegateCount);
    }

    Type vectorType = Type.GetType("Microsoft.Xna.Framework.Vector2, MonoGame.Framework", throwOnError: true)!;
    ConstructorInfo debrisCtor = debrisType.GetConstructor(new[]
    {
        typeof(int), typeof(int), vectorType, vectorType, typeof(float)
    }) ?? throw new MissingMethodException(debrisType.FullName,
        ".ctor(Int32, Int32, Vector2, Vector2, Single)");
    object origin = Activator.CreateInstance(vectorType)!;
    object playerPosition = Activator.CreateInstance(vectorType)!;
    object debris = debrisCtor.Invoke(new[] { (object)0, 2, origin, playerPosition, 1f });
    FieldInfo toHover = debrisType.GetField("toHover", BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic) ?? throw new MissingFieldException(debrisType.FullName, "toHover");
    if (typeof(StardewValley.NPC).IsAbstract)
        throw new InvalidOperationException("NPC must remain concrete for the isolated Debris reference probe.");
    object hoverCharacter = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(
        typeof(StardewValley.NPC));
    Require(toHover.FieldType.IsInstanceOfType(hoverCharacter),
        "The isolated hover reference is not assignable to Debris.toHover.");
    toHover.SetValue(debris, hoverCharacter);
    Require(ReferenceEquals(toHover.GetValue(debris), hoverCharacter),
        "Debris.toHover did not retain the supplied Character reference.");

    PropertyInfo netFields = debrisType.GetProperty("NetFields", BindingFlags.Instance | BindingFlags.Public)!;
    PropertyInfo chunkNetFields = chunkType.GetProperty("NetFields", BindingFlags.Instance | BindingFlags.Public)!;
    object? chunks = debrisType.GetField("chunks", BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic)!.GetValue(debris);
    object[] actualChunks = chunks is IEnumerable chunkEntries
        ? chunkEntries.Cast<object?>().Where(entry => entry != null).Cast<object>().ToArray()
        : Array.Empty<object>();
    Require(actualChunks.Length == 2,
        "Debris constructor did not materialize the expected two nested Chunk objects; observed " + actualChunks.Length);
    Require(actualChunks.All(chunkType.IsInstanceOfType),
        "Debris.chunks contains an unexpected runtime type.");
    Require(!ReferenceEquals(actualChunks[0], actualChunks[1]),
        "Debris.chunks unexpectedly reuses the same Chunk instance.");
    Console.WriteLine("NETGRAPH_REFERENCE Debris.toHover target="
        + hoverCharacter.GetType().AssemblyQualifiedName);
    Console.WriteLine("NETGRAPH_CHUNKS Debris count=" + actualChunks.Length);
    Audit(netFields.GetValue(debris)!, "Debris", serializableType);
    for (int i = 0; i < actualChunks.Length; i++)
    {
        object chunk = actualChunks[i];
        Audit(chunkNetFields.GetValue(chunk)!, "Debris.Chunk[" + i + "]", serializableType);
    }

    Type captureType = quickSave.GetType("QuickSave.Core.DungeonStateCapture", throwOnError: true)!;
    MethodInfo captureClrPayload = captureType.GetMethod("CaptureEntityPayloadJson",
        BindingFlags.Static | BindingFlags.NonPublic)
        ?? throw new MissingMethodException(captureType.FullName, "CaptureEntityPayloadJson");
    string clrPayload = (string)captureClrPayload.Invoke(null, new[] { debris })!;
    Type clrCodec = quickSave.GetType("QuickSave.Core.DungeonDebrisClrStateCodec", throwOnError: true)!;
    MethodInfo deserializeClr = clrCodec.GetMethod("Deserialize", BindingFlags.Static | BindingFlags.Public)!;
    _ = deserializeClr.Invoke(null, new object[] { clrPayload })
        ?? throw new InvalidOperationException("Debris CLR payload could not be deserialized.");
    Console.WriteLine("PASS: Debris versioned CLR DTO capture and toHover token validation");

    Type debrisCodec = quickSave.GetType("QuickSave.Core.DungeonDebrisNetFieldsCodec", throwOnError: true)!;
    MethodInfo captureDebris = debrisCodec.GetMethod("Capture", BindingFlags.Static | BindingFlags.Public)
        ?? throw new MissingMethodException(debrisCodec.FullName, "Capture");
    MethodInfo restoreDebris = debrisCodec.GetMethod("Restore", BindingFlags.Static | BindingFlags.Public)
        ?? throw new MissingMethodException(debrisCodec.FullName, "Restore");
    Type randomAdapter = quickSave.GetType("QuickSave.Core.DungeonRandomStateAdapter", throwOnError: true)!;
    MethodInfo captureRandom = randomAdapter.GetMethod("Capture", BindingFlags.Static | BindingFlags.Public)!;
    MethodInfo verifyRandom = randomAdapter.GetMethod("Verify", BindingFlags.Static | BindingFlags.Public)!;

    void RoundTripDebrisNetFields(object source, string label)
    {
        object savedNetFields = captureDebris.Invoke(null, new[] { source })
            ?? throw new InvalidOperationException(label + " NetFields capture returned null.");
        object target = Activator.CreateInstance(debrisType)
            ?? throw new InvalidOperationException("Default Debris constructor returned null.");
        object savedRandom = captureRandom.Invoke(null, new object[] { Game1.random })!;
        Random? recentRandom = Game1.recentMultiplayerRandom;
        object? savedRecentRandom = recentRandom == null
            ? null
            : captureRandom.Invoke(null, new object[] { recentRandom });
        restoreDebris.Invoke(null, new[] { target, savedNetFields });
        Require((bool)verifyRandom.Invoke(null, new[] { Game1.random, savedRandom })!,
            label + " NetFields restore changed Game1.random.");
        Require(ReferenceEquals(Game1.recentMultiplayerRandom, recentRandom),
            label + " NetFields restore changed Game1.recentMultiplayerRandom reference.");
        if (recentRandom != null)
            Require((bool)verifyRandom.Invoke(null, new[] { recentRandom, savedRecentRandom })!,
                label + " NetFields restore changed Game1.recentMultiplayerRandom state.");

        object roundTrip = captureDebris.Invoke(null, new[] { target })
            ?? throw new InvalidOperationException(label + " round-trip capture returned null.");
        string savedSchema = (string)savedNetFields.GetType().GetProperty("Schema")!.GetValue(savedNetFields)!;
        string savedPayload = (string)savedNetFields.GetType().GetProperty("Payload")!.GetValue(savedNetFields)!;
        string savedSha256 = (string)savedNetFields.GetType().GetProperty("Sha256")!.GetValue(savedNetFields)!;
        string roundTripSchema = (string)roundTrip.GetType().GetProperty("Schema")!.GetValue(roundTrip)!;
        string roundTripPayload = (string)roundTrip.GetType().GetProperty("Payload")!.GetValue(roundTrip)!;
        string roundTripSha256 = (string)roundTrip.GetType().GetProperty("Sha256")!.GetValue(roundTrip)!;
        Require(savedSchema == roundTripSchema && savedPayload == roundTripPayload
            && savedSha256 == roundTripSha256,
            label + " NetFields payload did not survive a full read/write round-trip.");

        object restoredChunkList = debrisType.GetField("chunks", BindingFlags.Instance
            | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(target)!;
        object restoredArray = restoredChunkList.GetType().GetField("array", BindingFlags.Instance
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!.GetValue(restoredChunkList)!;
        FieldInfo appendPositionField = restoredArray.GetType().GetField("appendPosition",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!;
        int appendPosition = (int)appendPositionField.GetValue(restoredArray)!;
        int physicalCount = (int)restoredArray.GetType().GetProperty("Count",
            BindingFlags.Instance | BindingFlags.Public)!.GetValue(restoredArray)!;
        Require(appendPosition == physicalCount,
            label + " NetArray appendPosition was not normalized to the physical slot count.");

        object firstChunk = ((IEnumerable)restoredChunkList).Cast<object>().First();
        object randomBeforeAppend = captureRandom.Invoke(null, new object[] { Game1.random })!;
        try
        {
            object extraChunk = Activator.CreateInstance(chunkType)!;
            MethodInfo addChunk = restoredChunkList.GetType().GetMethod("Add",
                BindingFlags.Instance | BindingFlags.Public, null, new[] { chunkType }, null)
                ?? throw new MissingMethodException(restoredChunkList.GetType().FullName, "Add(Chunk)");
            addChunk.Invoke(restoredChunkList, new[] { extraChunk });
            object[] afterAdd = ((IEnumerable)restoredChunkList).Cast<object>().ToArray();
            Require(afterAdd.Length == actualChunks.Length + 1 && ReferenceEquals(afterAdd[0], firstChunk),
                label + " adding a Chunk after restore overwrote an existing slot.");
            MethodInfo removeChunk = restoredChunkList.GetType().GetMethod("RemoveAt",
                BindingFlags.Instance | BindingFlags.Public, null, new[] { typeof(int) }, null)
                ?? throw new MissingMethodException(restoredChunkList.GetType().FullName, "RemoveAt(Int32)");
            removeChunk.Invoke(restoredChunkList, new object[] { afterAdd.Length - 1 });
        }
        finally
        {
            MethodInfo restoreRandom = randomAdapter.GetMethod("Restore", BindingFlags.Static | BindingFlags.Public)!;
            restoreRandom.Invoke(null, new[] { Game1.random, randomBeforeAppend });
        }
        Console.WriteLine("PASS: " + label + " Debris NetFields full round-trip, both RNG streams, and Chunk append cursor");
    }

    RoundTripDebrisNetFields(debris, "resource-debris");

    // Exercise the dynamic NetRef<Item> target graph as well as the variable Chunk collection.
    try
    {
        Type itemRegistry = typeof(Game1).Assembly.GetType("StardewValley.ItemRegistry", throwOnError: true)!;
        MethodInfo createItem = itemRegistry.GetMethods(BindingFlags.Static | BindingFlags.Public)
            .First(method => method.Name == "Create" && method.GetParameters().Length > 0
                && method.GetParameters()[0].ParameterType == typeof(string));
        ParameterInfo[] createParameters = createItem.GetParameters();
        object?[] createArguments = new object?[createParameters.Length];
        createArguments[0] = "(O)388";
        for (int i = 1; i < createParameters.Length; i++)
            createArguments[i] = createParameters[i].HasDefaultValue
                ? createParameters[i].DefaultValue
                : createParameters[i].ParameterType.IsValueType
                    ? Activator.CreateInstance(createParameters[i].ParameterType) : null;
        object item = createItem.Invoke(null, createArguments)
            ?? throw new InvalidOperationException("ItemRegistry.Create returned null for (O)388.");
        ConstructorInfo itemDebrisConstructor = debrisType.GetConstructor(new[]
            { typeof(Item), vectorType, vectorType })
            ?? throw new MissingMethodException(debrisType.FullName, ".ctor(Item, Vector2, Vector2)");
        object itemDebris = itemDebrisConstructor.Invoke(new[] { item, origin, playerPosition });
        RoundTripDebrisNetFields(itemDebris, "item-debris");
        string itemClrPayload = (string)captureClrPayload.Invoke(null, new[] { itemDebris })!;
        _ = deserializeClr.Invoke(null, new object[] { itemClrPayload })
            ?? throw new InvalidOperationException("Item Debris CLR payload could not be deserialized.");
        Console.WriteLine("PASS: item Debris versioned CLR DTO capture and validation");
    }
    catch (Exception ex)
    {
        Console.WriteLine("DEBRIS_ITEM_NETREF_PROBE_FAILED " + ex.GetType().FullName + ": " + ex.Message);
        throw;
    }

    var guidCollection = new Netcode.NetCollection<StardewValley.Debris>();
    FieldInfo elementsField = guidCollection.GetType().GetField("elements",
        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        ?? throw new MissingFieldException(guidCollection.GetType().FullName, "elements");
    object elements = elementsField.GetValue(guidCollection)!;
    MethodInfo addWithGuid = elements.GetType().GetMethod("Add",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
        null, new[] { typeof(Guid), debrisType }, null)
        ?? throw new MissingMethodException(elements.GetType().FullName, "Add(Guid, Debris)");
    Guid firstGuid = Guid.ParseExact("11111111111141118111111111111111", "N");
    Guid secondGuid = Guid.ParseExact("22222222222242228222222222222222", "N");
    object firstDebris = Activator.CreateInstance(debrisType)!;
    object secondDebris = Activator.CreateInstance(debrisType)!;
    MethodInfo dictionaryCount = elements.GetType().GetMethod("Count",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
        null, Type.EmptyTypes, null)
        ?? throw new MissingMethodException(elements.GetType().FullName, "Count()");
    Require(dictionaryCount.ReturnType == typeof(int)
        && (int)dictionaryCount.Invoke(elements, null)! == 0,
        "NetGuidDictionary must expose an integer Count() method and start empty.");
    addWithGuid.Invoke(elements, new[] { (object)firstGuid, firstDebris });
    addWithGuid.Invoke(elements, new[] { (object)secondGuid, secondDebris });
    Require((int)dictionaryCount.Invoke(elements, null)! == 2,
        "NetGuidDictionary.Count must track GUID-keyed additions.");
    Require(guidCollection.Count == 2
        && ReferenceEquals(guidCollection[0], firstDebris)
        && ReferenceEquals(guidCollection[1], secondDebris)
        && guidCollection.GuidOf((StardewValley.Debris)firstDebris) == firstGuid
        && guidCollection.GuidOf((StardewValley.Debris)secondDebris) == secondGuid,
        "NetCollection must preserve supplied GUIDs and insertion order.");
    guidCollection.Remove(secondGuid);
    guidCollection.Remove(firstGuid);
    Require(guidCollection.Count == 0
        && (int)dictionaryCount.Invoke(elements, null)! == 0
        && !guidCollection.ContainsGuid(firstGuid)
        && !guidCollection.ContainsGuid(secondGuid),
        "NetCollection rollback by GUID must restore the original empty membership.");
    Console.WriteLine("PASS: Debris NetCollection preserves supplied GUIDs, order, and rollback");
}


MethodInfo hasPending = adapter.GetMethod("HasPendingNetEvent", BindingFlags.Static | BindingFlags.NonPublic)!;
Require(!(bool)hasPending.Invoke(null, new[] { openEventField.GetValue(chest)! })!,
    "fresh Chest open event unexpectedly has pending work");
Require(!(bool)hasPending.Invoke(null, new[] { lockRequest })!,
    "fresh Chest mutex event unexpectedly has pending work");

Console.WriteLine("PROBE: before Chest NetFields capture");
object snapshot = capture.Invoke(null, new object[] { chest })
    ?? throw new InvalidOperationException("Chest NetFields capture returned null.");
Console.WriteLine("PROBE: after Chest NetFields capture");
MethodInfo computeSchema = codec.GetMethod("ComputeSchema", BindingFlags.Static | BindingFlags.NonPublic)!;
PropertyInfo netFieldsProperty = typeof(Chest).GetProperty("NetFields", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
    ?? throw new MissingMemberException(typeof(Chest).FullName, "NetFields");
var emptyChest = new Chest();
lidFrame.SetValue(emptyChest, emptyChest.startingLidFrame.Value);
Console.WriteLine("PROBE: before empty Chest schema");
object?[] emptySchemaArgs = { netFieldsProperty.GetValue(emptyChest)!, null };
string emptySchema = Convert.ToString(computeSchema.Invoke(null, emptySchemaArgs),
    System.Globalization.CultureInfo.InvariantCulture)!;
Require(emptySchemaArgs[1] is HashSet<string>,
    "Chest schema probe did not receive the allowed NetField type set.");
Console.WriteLine("PROBE: after empty Chest schema");
Require(Read(snapshot, "Schema") == emptySchema,
    "Chest NetFields schema depends on variable inventory contents.");
Console.WriteLine("PROBE: before Chest NetFields restore");
var copy = new Chest();
try
{
    restore.Invoke(null, new[] { copy, snapshot });
}
catch (TargetInvocationException ex) when (IsMissingMonoAndroid(ex))
{
    // NetField callbacks can touch Game1, whose Android assembly attributes require
    // Mono.Android. The desktop CI probe may validate capture/schema, but it cannot
    // execute this game-runtime restore path without the Android runtime assemblies.
    Console.WriteLine("SKIP: Chest NetFields restore requires the Android runtime (Mono.Android); capture/schema checks passed.");
    return;
}
Console.WriteLine("PROBE: after Chest NetFields restore");
lidFrame.SetValue(copy, lidFrame.GetValue(chest));
object copyItemList = itemsProperty.GetValue(copy) ?? throw new InvalidOperationException("Restored Chest item list is null.");
object? itemCount = copyItemList.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public)?.GetValue(copyItemList);
if (itemCount == null)
    itemCount = copyItemList.GetType().GetMethod("Count", BindingFlags.Instance | BindingFlags.Public)?.Invoke(copyItemList, null);
Require(Convert.ToInt32(itemCount, System.Globalization.CultureInfo.InvariantCulture) == 1,
    "Chest item list was not restored from NetFields.");
object restoredSnapshot = capture.Invoke(null, new object[] { copy })
    ?? throw new InvalidOperationException("Restored Chest NetFields capture returned null.");
Console.WriteLine("PROBE: after restored Chest NetFields capture");

string Read(object value, string property) =>
    Convert.ToString(value.GetType().GetProperty(property)!.GetValue(value),
        System.Globalization.CultureInfo.InvariantCulture)!;

Require(Read(snapshot, "Schema") == Read(restoredSnapshot, "Schema"), "Chest NetFields schema changed after round-trip.");
Require(Read(snapshot, "Payload") == Read(restoredSnapshot, "Payload"), "Chest NetFields payload changed after round-trip.");
Require(Read(snapshot, "Sha256") == Read(restoredSnapshot, "Sha256"), "Chest NetFields hash changed after round-trip.");

Console.WriteLine("PASS: exact vanilla Chest NetFields capture/restore round-trip");


static bool IsMissingMonoAndroid(Exception exception)
{
    for (Exception? current = exception; current != null; current = current.InnerException)
    {
        if (current is FileNotFoundException missing
            && (missing.FileName?.StartsWith("Mono.Android", StringComparison.OrdinalIgnoreCase) == true
                || missing.Message.Contains("Mono.Android", StringComparison.OrdinalIgnoreCase)))
            return true;
    }
    return false;
}