using System.Reflection;
using StardewValley;
using StardewValley.Objects;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

Assembly quickSave = Assembly.Load("QuickSave");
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

object snapshot = capture.Invoke(null, new object[] { chest })
    ?? throw new InvalidOperationException("Chest NetFields capture returned null.");
MethodInfo computeSchema = codec.GetMethod("ComputeSchema", BindingFlags.Static | BindingFlags.NonPublic)!;
PropertyInfo netFieldsProperty = typeof(Chest).GetProperty("NetFields", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
    ?? throw new MissingMemberException(typeof(Chest).FullName, "NetFields");
var emptyChest = new Chest();
lidFrame.SetValue(emptyChest, emptyChest.startingLidFrame.Value);
string emptySchema = Convert.ToString(computeSchema.Invoke(null,
    new[] { netFieldsProperty.GetValue(emptyChest)! }),
    System.Globalization.CultureInfo.InvariantCulture)!;
Require(Read(snapshot, "Schema") == emptySchema,
    "Chest NetFields schema depends on variable inventory contents.");
var copy = new Chest();
restore.Invoke(null, new[] { copy, snapshot });
lidFrame.SetValue(copy, lidFrame.GetValue(chest));
object copyItemList = itemsProperty.GetValue(copy) ?? throw new InvalidOperationException("Restored Chest item list is null.");
object? itemCount = copyItemList.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public)?.GetValue(copyItemList);
if (itemCount == null)
    itemCount = copyItemList.GetType().GetMethod("Count", BindingFlags.Instance | BindingFlags.Public)?.Invoke(copyItemList, null);
Require(Convert.ToInt32(itemCount, System.Globalization.CultureInfo.InvariantCulture) == 1,
    "Chest item list was not restored from NetFields.");
object restoredSnapshot = capture.Invoke(null, new object[] { copy })
    ?? throw new InvalidOperationException("Restored Chest NetFields capture returned null.");

string Read(object value, string property) =>
    Convert.ToString(value.GetType().GetProperty(property)!.GetValue(value),
        System.Globalization.CultureInfo.InvariantCulture)!;

Require(Read(snapshot, "Schema") == Read(restoredSnapshot, "Schema"), "Chest NetFields schema changed after round-trip.");
Require(Read(snapshot, "Payload") == Read(restoredSnapshot, "Payload"), "Chest NetFields payload changed after round-trip.");
Require(Read(snapshot, "Sha256") == Read(restoredSnapshot, "Sha256"), "Chest NetFields hash changed after round-trip.");

Console.WriteLine("PASS: exact vanilla Chest NetFields capture/restore round-trip");
