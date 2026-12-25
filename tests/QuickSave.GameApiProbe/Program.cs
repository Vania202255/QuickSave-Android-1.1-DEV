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
MethodInfo captureForSave = adapter.GetMethod("CaptureForSave", BindingFlags.Static | BindingFlags.NonPublic)!;
MethodInfo restore = codec.GetMethod("Restore", BindingFlags.Static | BindingFlags.Public)!;
MethodInfo capture = codec.GetMethod("Capture", BindingFlags.Static | BindingFlags.Public)!;

var chest = new Chest();
FieldInfo lidFrame = typeof(Chest).GetField("currentLidFrame", BindingFlags.Instance | BindingFlags.NonPublic)
    ?? throw new MissingFieldException(typeof(Chest).FullName, "currentLidFrame");
lidFrame.SetValue(chest, chest.startingLidFrame.Value);
FieldInfo? itemsField = null;
for (Type? current = typeof(Chest); current != null && itemsField == null; current = current.BaseType)
    itemsField = current.GetField("items", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
if (itemsField == null)
{
    for (Type? current = typeof(Chest); current != null; current = current.BaseType)
    {
        Console.WriteLine(current.FullName + " fields: " + string.Join(", ", current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Select(field => field.Name)));
        Console.WriteLine(current.FullName + " properties: " + string.Join(", ", current.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Select(property => property.Name)));
    }
    throw new MissingFieldException(typeof(Chest).FullName, "items");
}
object itemList = itemsField.GetValue(chest) ?? throw new InvalidOperationException("Chest item list is null.");
MethodInfo addItem = itemList.GetType().GetMethod("Add", BindingFlags.Instance | BindingFlags.Public)
    ?? throw new MissingMethodException(itemList.GetType().FullName, "Add");
addItem.Invoke(itemList, new object[] { new StardewValley.Object() });

object snapshot = captureForSave.Invoke(null, new object[] { chest })
    ?? throw new InvalidOperationException("Chest save capture returned null.");
var copy = new Chest();
restore.Invoke(null, new[] { copy, snapshot });
lidFrame.SetValue(copy, lidFrame.GetValue(chest));
object copyItemList = itemsField.GetValue(copy) ?? throw new InvalidOperationException("Restored Chest item list is null.");
object? itemCount = copyItemList.GetType().GetProperty("Count", BindingFlags.Instance | BindingFlags.Public)?.GetValue(copyItemList);
if (itemCount == null)
    itemCount = copyItemList.GetType().GetMethod("Count", BindingFlags.Instance | BindingFlags.Public)?.Invoke(copyItemList, null);
Require(Convert.ToInt32(itemCount, System.Globalization.CultureInfo.InvariantCulture) == 1,
    "Chest item list was not restored from NetFields.");
object restoredSnapshot = captureForSave.Invoke(null, new object[] { copy })
    ?? throw new InvalidOperationException("Restored Chest capture returned null.");

string Read(object value, string property) =>
    Convert.ToString(value.GetType().GetProperty(property)!.GetValue(value),
        System.Globalization.CultureInfo.InvariantCulture)!;

Require(Read(snapshot, "Schema") == Read(restoredSnapshot, "Schema"), "Chest NetFields schema changed after round-trip.");
Require(Read(snapshot, "Payload") == Read(restoredSnapshot, "Payload"), "Chest NetFields payload changed after round-trip.");
Require(Read(snapshot, "Sha256") == Read(restoredSnapshot, "Sha256"), "Chest NetFields hash changed after round-trip.");

Console.WriteLine("PASS: exact vanilla Chest NetFields capture/restore round-trip");
