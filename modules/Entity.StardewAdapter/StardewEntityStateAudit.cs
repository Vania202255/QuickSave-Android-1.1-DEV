using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Monsters;

namespace QuickSave.Entity.StardewAdapter;

public sealed record StardewStateFingerprint(string Schema, string Network, string Clr);

/// <summary>
/// Read-only audit for the exact supported base types. No game type is selected
/// from serialized data and no NetFields payload is read into an object.
/// </summary>
public static class StardewEntityStateAudit
{
    private static readonly Assembly Game = typeof(StardewValley.Object).Assembly;
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public
        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static StardewStateFingerprint Inspect(object owner)
    {
        Type ownerType = owner.GetType();
        if (ownerType != typeof(StardewValley.Object) && ownerType != typeof(NPC) && ownerType != typeof(Monster))
            throw new InvalidDataException("Unregistered Stardew entity type.");
        object root = ownerType.GetProperty("NetFields", BindingFlags.Public | BindingFlags.Instance)?.GetValue(owner)
            ?? throw new InvalidDataException("NetFields unavailable.");
        object? rootOwner = root.GetType().GetProperty("Owner", BindingFlags.Public | BindingFlags.Instance)?.GetValue(root);
        if (!ReferenceEquals(rootOwner, owner)) throw new InvalidDataException("NetFields owner mismatch.");

        object? held = ownerType == typeof(StardewValley.Object) ? StardewRawFields.HeldSlot((StardewValley.Object)owner) : null;
        if (owner is StardewValley.Object obj && ownerType == typeof(StardewValley.Object)) StardewRawFields.CheckHeldFlag(obj);
        var rootChildren = new List<object>();
        var nodes = new List<object>();
        var paths = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var shape = new List<(int Depth, int Children)>();
        Visit(root, 0);
        string schema = Hash(writer =>
        {
            writer.Write(ownerType.FullName!);
            writer.Write(nodes.Count);
            for (int index = 0; index < nodes.Count; index++)
            {
                object node = nodes[index];
                writer.Write(shape[index].Depth);
                writer.Write(shape[index].Children);
                Type type = node.GetType();
                writer.Write(TypeName(type));
                foreach (FieldInfo field in InstanceFields(type))
                {
                    object? value = field.GetValue(node);
                    if (field.Name == "Serializer" && value is not null)
                        throw new InvalidDataException("XML-backed NetRef is unsupported.");
                    if (!typeof(Delegate).IsAssignableFrom(field.FieldType) || value is not Delegate callback)
                        continue;
                    foreach (Delegate entry in callback.GetInvocationList())
                    {
                        MethodInfo method = entry.Method;
                        if (method.DeclaringType?.Assembly != Game)
                            throw new InvalidDataException("Non-vanilla NetFields callback.");
                        byte[] il = method.GetMethodBody()?.GetILAsByteArray()
                            ?? throw new InvalidDataException("Callback IL unavailable.");
                        writer.Write((field.DeclaringType?.FullName ?? "") + "." + field.Name);
                        writer.Write(TypeName(method.DeclaringType!));
                        writer.Write(method.Name);
                        writer.Write(Convert.ToHexString(SHA256.HashData(il)));
                        writer.Write(TargetDescription(entry.Target));
                    }
                }
                writer.Write("end-node");
            }
        });
        string network = Hash(writer =>
        {
            using var stream = new MemoryStream();
            using var binary = new BinaryWriter(stream, Encoding.UTF8, true);
            foreach (object child in rootChildren)
            {
                if (ReferenceEquals(child, held)) { binary.Write("held-object-reference"); continue; }
                if (StardewModData.IsNode(child))
                {
                    var entries = StardewModData.ReadNode(child);
                    binary.Write("mod-data"); binary.Write(entries.Count);
                    foreach (var entry in entries) { binary.Write(entry.Key); binary.Write(entry.Value); }
                    continue;
                }
                MethodInfo write = child.GetType().GetMethod("WriteFull", new[] { typeof(BinaryWriter) })
                    ?? throw new InvalidDataException("NetFields writer unavailable.");
                using var fieldStream = new MemoryStream();
                using (var fieldWriter = new BinaryWriter(fieldStream, Encoding.UTF8, true))
                    write.Invoke(child, new object[] { fieldWriter });
                if (fieldStream.Length > 4 * 1024 * 1024 || stream.Length + fieldStream.Length > 4 * 1024 * 1024)
                    throw new InvalidDataException("NetFields exceeds limit.");
                binary.Write((int)fieldStream.Length);
                binary.Write(fieldStream.ToArray());
            }
            writer.Write(stream.ToArray());
        });
        string clr = Hash(writer =>
        {
            foreach (FieldInfo field in InstanceFields(ownerType))
            {
                if (ownerType == typeof(StardewValley.Object) && field.DeclaringType == ownerType
                    && field.Name == "_hasHeldObject") continue; // Checked against the separately captured reference.
                writer.Write((field.DeclaringType?.FullName ?? "") + "." + field.Name);
                object? value = field.GetValue(owner);
                if (value is not null && paths.TryGetValue(value, out int index))
                    writer.Write("net:" + index.ToString(CultureInfo.InvariantCulture));
                else if (ReferenceEquals(value, owner)) writer.Write("owner");
                else writer.Write(Describe(value));
            }
        });
        return new StardewStateFingerprint(schema, network, clr);

        void Visit(object node, int depth)
        {
            if (depth > 64 || nodes.Count >= 10_000 || !paths.TryAdd(node, nodes.Count))
                throw new InvalidDataException("NetFields graph is cyclic, shared, or too large.");
            Type type = node.GetType();
            if (type.Assembly != Game) throw new InvalidDataException("Non-vanilla NetFields node.");
            int position = nodes.Count;
            nodes.Add(node);
            shape.Add((depth, 0));
            if (ReferenceEquals(node, held) || StardewModData.IsNode(node)) return; // Separately projected.
            MethodInfo? each = null;
            for (Type? t = type; t is not null && each is null; t = t.BaseType)
                each = t.GetMethod("ForEachChild", Fields);
            if (each is null) return;
            var children = new List<object>();
            Action<object> add = child => children.Add(child ?? throw new InvalidDataException("Null NetFields child."));
            ParameterInfo[] parameters = each.GetParameters();
            if (parameters.Length != 1 || !parameters[0].ParameterType.IsInstanceOfType(add))
                throw new InvalidDataException("Unsupported NetFields traversal.");
            each.Invoke(node, new object[] { add });
            if (depth == 0) rootChildren.AddRange(children);
            shape[position] = (depth, children.Count);
            foreach (object child in children) Visit(child, depth + 1);
        }

        string Describe(object? value, int depth = 0)
        {
            if (value is null) return "null";
            if (ReferenceEquals(value, owner)) return "owner";
            if (paths.TryGetValue(value, out int n)) return "net:" + n.ToString(CultureInfo.InvariantCulture);
            Type t = value.GetType();
            if (t.Assembly == Game && (t.FullName is "StardewValley.Network.NetPosition"
                    or "StardewValley.Network.NetLocationRef" or "StardewValley.Network.NetFarmerRef"))
            {
                if (depth >= 4) throw new InvalidDataException("Nested network wrapper is too deep.");
                var parts = new List<string> { TypeName(t) };
                foreach (FieldInfo field in InstanceFields(t))
                {
                    object? child = field.GetValue(value);
                    if (ReferenceEquals(child, value)) throw new InvalidDataException("Cyclic network wrapper.");
                    if (child is Delegate) throw new InvalidDataException("Unaudited wrapper callback: " + field.Name);
                    parts.Add(field.Name + "=" + Describe(child, depth + 1));
                }
                return string.Join("|", parts);
            }
            try { return Scalar(value); }
            catch (InvalidDataException error) { throw new InvalidDataException("Unmapped state: " + TypeName(t), error); }
        }

        string TargetDescription(object? target)
        {
            if (target is null) return "static";
            if (ReferenceEquals(target, owner)) return "owner";
            if (paths.TryGetValue(target, out int index)) return "net:" + index.ToString(CultureInfo.InvariantCulture);
            Type type = target.GetType();
            if (type.Assembly != Game) throw new InvalidDataException("Non-vanilla callback target.");
            // Compiler closures and NetPosition wrappers must bind only to this graph
            // or to scalar values. The resulting binding is part of the schema hash.
            var parts = new List<string> { TypeName(type) };
            foreach (FieldInfo field in InstanceFields(type))
            {
                object? value = field.GetValue(target);
                string binding = value is not null && paths.TryGetValue(value, out int n)
                    ? "net:" + n.ToString(CultureInfo.InvariantCulture)
                    : ReferenceEquals(value, owner) ? "owner" : Describe(value);
                parts.Add(field.Name + "=" + binding);
            }
            return string.Join("|", parts);
        }
    }

    private static IEnumerable<FieldInfo> InstanceFields(Type type)
    {
        for (Type? t = type; t is not null && t != typeof(object); t = t.BaseType)
            foreach (FieldInfo field in t.GetFields(Fields).OrderBy(f => f.Name, StringComparer.Ordinal))
                yield return field;
    }

    private static string Scalar(object? value)
    {
        if (value is null) return "null";
        Type t = value.GetType();
        if (value is string s) return "string:" + s;
        if (t.IsEnum) return TypeName(t) + ":" + Convert.ToString(value, CultureInfo.InvariantCulture);
        if (t.IsPrimitive || value is decimal || value is Guid)
            return TypeName(t) + ":" + Convert.ToString(value, CultureInfo.InvariantCulture);
        if (value is Vector2 v) return "vec:" + v.X.ToString("R", CultureInfo.InvariantCulture) + "," + v.Y.ToString("R", CultureInfo.InvariantCulture);
        if (value is Point p) return "point:" + p.X + "," + p.Y;
        if (value is Rectangle r) return "rect:" + r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        if (value is Color c) return "color:" + c.PackedValue.ToString(CultureInfo.InvariantCulture);
        if (t.IsArray && ((Array)value).Length == 0) return TypeName(t) + ":empty";
        if (t.IsGenericType && (t.GetGenericTypeDefinition() == typeof(List<>)
                || t.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                || t.GetGenericTypeDefinition() == typeof(HashSet<>)
                || t.GetGenericTypeDefinition() == typeof(Queue<>)
                || t.GetGenericTypeDefinition() == typeof(Stack<>)))
        {
            int count = (int)(t.GetProperty("Count")?.GetValue(value)
                ?? throw new InvalidDataException("Collection count unavailable."));
            if (count == 0) return TypeName(t) + ":empty";
        }
        throw new InvalidDataException("Unmapped CLR state: " + TypeName(t));
    }

    private static string TypeName(Type type) => type.IsGenericType
        ? (type.GetGenericTypeDefinition().FullName ?? type.Name) + "[" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + "]"
        : type.FullName ?? type.Name;

    private static string Hash(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, true)) write(writer);
        return Convert.ToHexString(SHA256.HashData(stream.ToArray())).ToLowerInvariant();
    }
}
