using QuickSave.Entity;

internal static class NetFieldsAuditTests
{
    public static void Run()
    {
        var owner = new Owner();
        var root = new FakeNode(owner);
        var child = new FakeNode(owner) { Changed = owner.OnChanged };
        root.Children.Add(child);
        string type = typeof(FakeNode).AssemblyQualifiedName!;
        var types = new[] { new NetNodeType(typeof(FakeNode), "fake") };
        var rules = new[]
        {
            new EntityFieldRule("root", type, "fake", Array.Empty<string>()),
            new EntityFieldRule("root/0", type, "fake", new[] { "Changed:owner-change" })
        };
        string? Review(object node, string field, Delegate callback) =>
            field == "Changed" && ReferenceEquals(callback.Target, owner)
                && callback.Method == typeof(Owner).GetMethod(nameof(Owner.OnChanged))
                ? "owner-change" : null;
        var observations = NetFieldsGraphAudit.Inspect(root, owner, types, rules, Review);
        if (observations.Count != 2) throw new Exception("Missing graph nodes.");
        child.Changed = new Owner().OnChanged;
        Reject(() => NetFieldsGraphAudit.Inspect(root, owner, types, rules, Review));
        child.Changed = owner.OnChanged;
        child.Children.Add(root);
        Reject(() => NetFieldsGraphAudit.Inspect(root, owner, types, rules, Review));
        Reject(() => NetFieldsGraphAudit.Inspect(root, new Owner(), types, rules, Review));
    }

    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Expected graph rejection.");
    }

    private sealed class Owner
    {
        public void OnChanged() { }
    }

    private sealed class FakeNode(Owner owner)
    {
        public Owner Owner { get; } = owner;
        public List<FakeNode> Children { get; } = new();
        public Action? Changed;
        public void Fire() => Changed?.Invoke();
        private void ForEachChild(Action<FakeNode> visit)
        {
            foreach (FakeNode child in Children) visit(child);
        }
    }
}
