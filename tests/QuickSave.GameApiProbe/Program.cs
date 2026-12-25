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
chest.items.Add(new StardewValley.Object());

object snapshot = captureForSave.Invoke(null, new object[] { chest })
    ?? throw new InvalidOperationException("Chest save capture returned null.");
var copy = new Chest();
restore.Invoke(null, new[] { copy, snapshot });
lidFrame.SetValue(copy, lidFrame.GetValue(chest));
Require(copy.items.Count == 1, "Chest item list was not restored from NetFields.");
object restoredSnapshot = captureForSave.Invoke(null, new object[] { copy })
    ?? throw new InvalidOperationException("Restored Chest capture returned null.");

string Read(object value, string property) =>
    Convert.ToString(value.GetType().GetProperty(property)!.GetValue(value),
        System.Globalization.CultureInfo.InvariantCulture)!;

Require(Read(snapshot, "Schema") == Read(restoredSnapshot, "Schema"), "Chest NetFields schema changed after round-trip.");
Require(Read(snapshot, "Payload") == Read(restoredSnapshot, "Payload"), "Chest NetFields payload changed after round-trip.");
Require(Read(snapshot, "Sha256") == Read(restoredSnapshot, "Sha256"), "Chest NetFields hash changed after round-trip.");

Console.WriteLine("PASS: exact vanilla Chest NetFields capture/restore round-trip");
