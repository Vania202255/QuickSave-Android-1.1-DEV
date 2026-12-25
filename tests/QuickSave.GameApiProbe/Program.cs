using System.Reflection;
using System.Collections;
using xTile.Dimensions;
using xTile.Layers;
using xTile.Tiles;
using System.Reflection.Emit;
using StardewValley;
using StardewValley.Objects;
using Netcode;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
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

static void DumpCallbackIl(MethodInfo method)
{
    byte[] il = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
    var opcodes = new Dictionary<short, OpCode>();
    foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
    {
        if (field.FieldType == typeof(OpCode))
        {
            OpCode opcode = (OpCode)field.GetValue(null)!;
            opcodes[opcode.Value] = opcode;
        }
    }
    Console.WriteLine("Callback IL: " + method);
    int position = 0;
    while (position < il.Length)
    {
        int instructionOffset = position;
        int firstByte = il[position++];
        short value = firstByte == 0xFE
            ? (short)(0xFE00 | il[position++])
            : (short)firstByte;
        OpCode opcode = opcodes[value];
        string operand = string.Empty;
        int operandSize = 0;
        switch (opcode.OperandType)
        {
            case OperandType.InlineMethod:
            case OperandType.InlineField:
            case OperandType.InlineType:
            case OperandType.InlineTok:
            case OperandType.InlineSig:
            case OperandType.InlineString:
                int token = BitConverter.ToInt32(il, position);
                operandSize = 4;
                try
                {
                    if (opcode.OperandType == OperandType.InlineString)
                        operand = method.Module.ResolveString(token);
                    else
                        operand = method.Module.ResolveMember(token,
                            method.DeclaringType?.GetGenericArguments(),
                            method.IsGenericMethod ? method.GetGenericArguments() : null)?.ToString() ?? token.ToString("X8");
                }
                catch { operand = token.ToString("X8"); }
                break;
            case OperandType.InlineI:
            case OperandType.InlineBrTarget:
            case OperandType.ShortInlineR:
                operandSize = 4;
                operand = BitConverter.ToInt32(il, position).ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case OperandType.InlineI8:
            case OperandType.InlineR:
                operandSize = 8;
                break;
            case OperandType.ShortInlineI:
            case OperandType.ShortInlineBrTarget:
            case OperandType.ShortInlineVar:
                operandSize = 1;
                operand = il[position].ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case OperandType.InlineVar:
                operandSize = 2;
                operand = BitConverter.ToUInt16(il, position).ToString(System.Globalization.CultureInfo.InvariantCulture);
                break;
            case OperandType.InlineSwitch:
                int count = BitConverter.ToInt32(il, position);
                operandSize = 4 + count * 4;
                operand = "switch[" + count.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
                break;
        }
        Console.WriteLine(instructionOffset.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)
            + " " + opcode.Name + (operand.Length == 0 ? string.Empty : " " + operand));
        position += operandSize;
    }
}

static void DumpCallbacks(INetSerializable node, HashSet<object> visited)
{
    if (!visited.Add(node))
        return;
    string nodeName = Convert.ToString(node.GetType().GetProperty("Name",
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(node),
        System.Globalization.CultureInfo.InvariantCulture) ?? "<unnamed>";
    for (Type? current = node.GetType(); current != null; current = current.BaseType)
    {
        foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            if (field.Name != "fieldChangeEvent" && field.Name != "fieldChangeVisibleEvent")
                continue;
            if (field.GetValue(node) is Delegate callbacks)
            {
                foreach (Delegate callback in callbacks.GetInvocationList())
                {
                    Console.WriteLine("NETFIELD CALLBACK: " + node.GetType().FullName + "["
                        + nodeName + "]." + field.Name + " -> " + callback.Method.DeclaringType?.FullName
                        + "." + callback.Method.Name);
                    DumpCallbackIl(callback.Method);
                }
            }
        }
    }
    MethodInfo? forEach = null;
    for (Type? current = node.GetType(); current != null && forEach == null; current = current.BaseType)
        forEach = current.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .FirstOrDefault(method => method.Name == "ForEachChild"
                && method.GetParameters().Length == 1
                && method.GetParameters()[0].ParameterType == typeof(Action<INetSerializable>));
    if (forEach != null)
        forEach.Invoke(node, new object[] { new Action<INetSerializable>(child => DumpCallbacks(child, visited)) });
}

static void DumpMembers(object value, string label)
{
    Console.WriteLine(label + " type: " + value.GetType().FullName);
    for (Type? current = value.GetType(); current != null; current = current.BaseType)
    {
        Console.WriteLine(label + " " + current.FullName + " fields: "
            + string.Join(", ", current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Select(field => field.Name)));
        Console.WriteLine(label + " " + current.FullName + " properties: "
            + string.Join(", ", current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Select(property => property.Name)));
    }
}
FieldInfo openEventField = typeof(Chest).GetField("openChestEvent", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
FieldInfo mutexField = typeof(Chest).GetField("mutex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
DumpMembers(openEventField.GetValue(chest)!, "openChestEvent");
foreach (Type nested in typeof(Item).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
{
    MethodInfo? callback = nested.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        .FirstOrDefault(method => method.Name == "<initNetFields>b__56_1");
    if (callback != null)
        DumpCallbackIl(callback);
}
MethodInfo? itemIdCallback = typeof(Item).GetMethod("<initNetFields>b__56_0",
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
if (itemIdCallback != null)
    DumpCallbackIl(itemIdCallback);
MethodInfo? qualityCallback = typeof(Item).GetMethod("<initNetFields>b__56_2",
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
if (qualityCallback != null)
    DumpCallbackIl(qualityCallback);
foreach (MethodInfo callback in typeof(StardewValley.Object).GetMethods(
    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
    .Where(method => method.Name.StartsWith("<initNetFields>b__246_", StringComparison.Ordinal)))
    DumpCallbackIl(callback);
DumpCallbacks(chest.NetFields, new HashSet<object>());
object mutex = mutexField.GetValue(chest)!;
DumpMembers(mutex, "mutex");
object? lockRequest = null;
for (Type? current = mutex.GetType(); current != null && lockRequest == null; current = current.BaseType)
{
    FieldInfo? requestField = current.GetField("lockRequest", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
    if (requestField != null)
        lockRequest = requestField.GetValue(mutex);
}
if (lockRequest == null) throw new MissingFieldException(mutex.GetType().FullName, "lockRequest");
DumpMembers(lockRequest, "lockRequest");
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
