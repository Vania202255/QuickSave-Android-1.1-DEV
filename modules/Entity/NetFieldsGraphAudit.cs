using System.Reflection;

namespace QuickSave.Entity;

public sealed record NetNodeType(Type RuntimeType, string Codec);

/// <summary>
/// Read-only traversal for a reviewed NetFields graph. The caller supplies exact
/// runtime types, the expected ordered paths and a callback reviewer for its runtime version.
/// </summary>
public static class NetFieldsGraphAudit
{
    public static IReadOnlyList<EntityFieldObservation> Inspect(object root, object owner,
        IReadOnlyList<NetNodeType> types, IReadOnlyList<EntityFieldRule> rules,
        Func<object, string, Delegate, string?> reviewCallback)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(reviewCallback);
        PropertyInfo? ownerProperty = root.GetType().GetProperty("Owner", BindingFlags.Public | BindingFlags.Instance);
        if (ownerProperty is null || !ReferenceEquals(ownerProperty.GetValue(root), owner))
            throw new InvalidDataException("NetFields root owner mismatch.");
        var allowed = new Dictionary<Type, string>();
        foreach (NetNodeType type in types)
            if (type is null || type.RuntimeType is null || string.IsNullOrWhiteSpace(type.Codec)
                || !allowed.TryAdd(type.RuntimeType, type.Codec))
                throw new InvalidDataException("Invalid NetFields type registration.");
        var expected = new Dictionary<string, EntityFieldRule>(StringComparer.Ordinal);
        foreach (EntityFieldRule rule in rules)
            if (rule is null || !expected.TryAdd(rule.Name, rule))
                throw new InvalidDataException("Duplicate NetFields path.");

        var observed = new List<EntityFieldObservation>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(root, "root", 0);
        EntityFieldCoverage.Validate(rules, observed);
        return observed.AsReadOnly();

        void Visit(object node, string path, int depth)
        {
            if (depth > 64 || observed.Count >= 10_000 || !visited.Add(node))
                throw new InvalidDataException("NetFields graph exceeds limits or contains shared nodes.");
            Type type = node.GetType();
            if (!allowed.TryGetValue(type, out string? codec) || !expected.TryGetValue(path, out EntityFieldRule? rule)
                || rule.Codec != codec)
                throw new InvalidDataException("Unreviewed NetFields node at " + path);

            var callbacks = new List<string>();
            for (Type? current = type; current is not null; current = current.BaseType)
            {
                foreach (FieldInfo field in current.GetFields(BindingFlags.Instance | BindingFlags.Public
                             | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.Name == "Serializer" && field.GetValue(node) is not null)
                        throw new InvalidDataException("Unsupported NetRef serializer at " + path);
                    if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) continue;
                    if (field.GetValue(node) is not Delegate callback) continue;
                    foreach (Delegate entry in callback.GetInvocationList())
                    {
                        string? token = reviewCallback(node, field.Name, entry);
                        if (string.IsNullOrWhiteSpace(token))
                            throw new InvalidDataException("Unreviewed NetFields callback at " + path);
                        callbacks.Add(field.Name + ":" + token);
                    }
                }
            }
            string wireType = type.AssemblyQualifiedName ?? throw new InvalidDataException("Unnamed NetFields type.");
            observed.Add(new EntityFieldObservation(path, wireType, callbacks));

            MethodInfo? each = FindChildren(type);
            if (each is null) return;
            ParameterInfo[] parameters = each.GetParameters();
            if (each.ReturnType != typeof(void) || parameters.Length != 1
                || !parameters[0].ParameterType.IsGenericType
                || parameters[0].ParameterType.GetGenericTypeDefinition() != typeof(Action<>))
                throw new InvalidDataException("Unsupported NetFields traversal signature.");
            var children = new List<object>();
            Action<object> collect = child =>
            {
                if (child is null || children.Count >= 10_000)
                    throw new InvalidDataException("Invalid NetFields child.");
                children.Add(child);
            };
            if (!parameters[0].ParameterType.IsInstanceOfType(collect))
                throw new InvalidDataException("Unsupported NetFields child type.");
            try { each.Invoke(node, new object[] { collect }); }
            catch (TargetInvocationException error)
            {
                throw new InvalidDataException("NetFields traversal failed.", error.InnerException ?? error);
            }
            for (int i = 0; i < children.Count; i++)
                Visit(children[i], path + "/" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), depth + 1);
        }
    }

    private static MethodInfo? FindChildren(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType)
        {
            MethodInfo? method = current.GetMethod("ForEachChild", BindingFlags.Instance | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly);
            if (method is not null) return method;
        }
        return null;
    }
}
