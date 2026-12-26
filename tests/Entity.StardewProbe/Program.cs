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
