using System.Reflection;
using System.Reflection.Emit;
using StardewValley;
using StardewValley.Monsters;

const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
var opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
    .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
    .ToDictionary(op => unchecked((ushort)op.Value));
var types = new[] { typeof(StardewValley.Object), typeof(NPC), typeof(Monster) };
Console.WriteLine("Assembly: " + typeof(NPC).Assembly.FullName);
foreach (Type type in types)
{
    Console.WriteLine("TYPE " + type.FullName);
    foreach (ConstructorInfo constructor in type.GetConstructors(Flags).OrderBy(c => c.ToString(), StringComparer.Ordinal))
    {
        Console.WriteLine("CTOR " + constructor);
        byte[]? il = constructor.GetMethodBody()?.GetILAsByteArray();
        if (il is null) { Console.WriteLine("  IL unavailable"); continue; }
        for (int offset = 0; offset < il.Length;)
        {
            int start = offset;
            ushort code = il[offset++];
            if (code == 0xfe) code = (ushort)(0xfe00 | il[offset++]);
            if (!opcodes.TryGetValue(code, out OpCode op))
                throw new InvalidDataException("Unknown IL opcode at " + start);
            int size = op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
                _ => 4
            };
            if (op.OperandType == OperandType.InlineMethod)
            {
                int token = BitConverter.ToInt32(il, offset);
                try { Console.WriteLine("  " + op.Name + " " + constructor.Module.ResolveMethod(token)); }
                catch (ArgumentException) { Console.WriteLine("  unresolved method " + token); }
            }
            offset += size;
        }
    }
    foreach (MemberInfo member in type.GetMembers(Flags).Where(m => m is FieldInfo || m is PropertyInfo)
                 .OrderBy(m => m.Name, StringComparer.Ordinal))
        Console.WriteLine("MEMBER " + member);
}
Console.WriteLine("PASS: metadata and constructor IL inspected without constructing game objects.");

Console.WriteLine("BEGIN isolated default-constructor probe (desktop API only)");
foreach (var entry in new (string Name, Func<object> Create)[]
{
    ("object", () => new StardewValley.Object()),
    ("npc", () => new NPC()),
    ("monster", () => new Monster())
})
{
    try
    {
        object first = entry.Create();
        object second = entry.Create();
        PropertyInfo property = first.GetType().GetProperty("NetFields", BindingFlags.Instance | BindingFlags.Public)
            ?? throw new MissingMemberException("NetFields");
        object a = property.GetValue(first) ?? throw new InvalidDataException("Missing NetFields.");
        object b = property.GetValue(second) ?? throw new InvalidDataException("Missing NetFields.");
        MethodInfo write = a.GetType().GetMethod("WriteFull", new[] { typeof(BinaryWriter) })
            ?? throw new MissingMethodException("WriteFull");
        byte[] Encode(object fields)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            write.Invoke(fields, new object[] { writer });
            writer.Flush();
            return stream.ToArray();
        }
        byte[] left = Encode(a), right = Encode(b);
        Console.WriteLine($"DEFAULT {entry.Name}: constructed; bytes={left.Length}; identical={left.SequenceEqual(right)}");
    }
    catch (Exception error)
    {
        Exception cause = error;
        while (cause.InnerException is not null) cause = cause.InnerException;
        Console.WriteLine($"DEFAULT {entry.Name}: unavailable {cause.GetType().FullName}: {cause.Message}");
    }
}

Console.WriteLine("BEGIN NetFields inventory");
foreach (var entry in new (string Name, Func<object> Create)[]
{
    ("object", () => new StardewValley.Object()),
    ("npc", () => new NPC()),
    ("monster", () => new Monster())
})
{
    try
    {
        object owner = entry.Create();
        object root = owner.GetType().GetProperty("NetFields")!.GetValue(owner)!;
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var nodeTypes = new SortedSet<string>(StringComparer.Ordinal);
        var callbacks = new SortedSet<string>(StringComparer.Ordinal);
        void Visit(object node, int depth)
        {
            if (depth > 64 || !seen.Add(node)) throw new InvalidDataException("Invalid graph.");
            Type type = node.GetType();
            nodeTypes.Add(type.FullName!);
            for (Type? t = type; t != null; t = t.BaseType)
                foreach (FieldInfo field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (typeof(Delegate).IsAssignableFrom(field.FieldType) && field.GetValue(node) is Delegate d)
                        foreach (Delegate callback in d.GetInvocationList())
                        {
                            MethodInfo m = callback.Method;
                            string il = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(m.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>()));
                            callbacks.Add($"{field.Name}|{m.DeclaringType?.FullName}|{m.Name}|{callback.Target?.GetType().FullName}|{ReferenceEquals(callback.Target, owner)}|{il}");
                        }
            MethodInfo? each = null;
            for (Type? t = type; t != null && each is null; t = t.BaseType)
                each = t.GetMethod("ForEachChild", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (each is null) return;
            var children = new List<object>();
            Action<object> add = x => children.Add(x);
            each.Invoke(node, new object[] { add });
            foreach (object child in children) Visit(child, depth + 1);
        }
        Visit(root, 0);
        foreach (string type in nodeTypes) Console.WriteLine($"NETTYPE {entry.Name} {type}");
        foreach (string callback in callbacks) Console.WriteLine($"NETCALL {entry.Name} {callback}");
        Console.WriteLine($"NETSUMMARY {entry.Name} nodes={seen.Count} types={nodeTypes.Count} callbacks={callbacks.Count}");
        for (Type? t = owner.GetType(); t != null && t != typeof(object); t = t.BaseType)
            foreach (FieldInfo field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                object? value = field.GetValue(owner);
                if (value is not null && !seen.Contains(value))
                    Console.WriteLine($"CLR {entry.Name} {t.FullName}.{field.Name} {value.GetType().FullName}");
            }
    }
    catch (Exception error)
    {
        Exception cause = error;
        while (cause.InnerException is not null) cause = cause.InnerException;
        Console.WriteLine($"INVENTORY {entry.Name} unavailable {cause.GetType().FullName}: {cause.Message}");
    }
}

Console.WriteLine("BEGIN fingerprint candidates");
foreach (var entry in new (string Name, Func<object> Create)[]
{
    ("object", () => new StardewValley.Object()),
    ("npc", () => new NPC()),
    ("monster", () => new Monster())
})
{
    try
    {
        var a = QuickSave.Entity.StardewAdapter.StardewEntityStateAudit.Inspect(entry.Create());
        var b = QuickSave.Entity.StardewAdapter.StardewEntityStateAudit.Inspect(entry.Create());
        Console.WriteLine($"FINGERPRINT {entry.Name} schema={a.Schema} net={a.Network} clr={a.Clr} identical={a == b}");
    }
    catch (Exception error)
    {
        Exception cause = error;
        while (cause.InnerException is not null) cause = cause.InnerException;
        Console.WriteLine($"FINGERPRINT {entry.Name} rejected {cause.GetType().FullName}: {cause.Message}");
    }
}

Console.WriteLine("BEGIN property metadata");
foreach (Type t in new[] { typeof(StardewValley.Object), typeof(NPC), typeof(Monster) })
    foreach (string name in new[] { "ItemId", "Stack", "Quality", "TileLocation", "Name", "Position", "Health" })
    {
        var prop = t.GetProperty(name);
        var field = t.GetField(name);
        Console.WriteLine($"PROPERTY {t.Name} {name} {prop?.PropertyType.FullName ?? field?.FieldType.FullName ?? "missing"} setter={prop?.SetMethod?.IsPublic} declaring={prop?.DeclaringType?.FullName ?? field?.DeclaringType?.FullName}");
    }
