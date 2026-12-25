using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace Netcode
{
    internal interface INetSerializable
    {
        void WriteFull(BinaryWriter writer);
        void ReadFull(BinaryReader reader, NetVersion version);
    }

    internal abstract class AbstractNetSerializable : INetSerializable
    {
        protected virtual void ForEachChild(Action<INetSerializable> childAction) { }
        public virtual void MarkClean() { }
        public abstract void WriteFull(BinaryWriter writer);
        public abstract void ReadFull(BinaryReader reader, NetVersion version);
    }

    internal interface INetRoot
    {
        NetClock Clock { get; }
    }

    internal sealed class NetClock
    {
        public NetVersion netVersion { get; } = new NetVersion();
    }

    internal struct NetVersion { }

    internal sealed class NetFields : AbstractNetSerializable
    {
        private readonly List<INetSerializable> fields = new List<INetSerializable>();
        public INetRoot? Root { get; set; }
        public void AddFields(params INetSerializable[] values) => fields.AddRange(values);
        public override void WriteFull(BinaryWriter writer)
        {
            foreach (INetSerializable field in fields)
                field.WriteFull(writer);
        }
        public override void ReadFull(BinaryReader reader, NetVersion version)
        {
            foreach (INetSerializable field in fields)
                field.ReadFull(reader, version);
        }
        protected override void ForEachChild(Action<INetSerializable> childAction)
        {
            foreach (INetSerializable field in fields)
                childAction(field);
        }
    }

    internal abstract class NetFieldBase<T, TSelf> : AbstractNetSerializable
        where TSelf : NetFieldBase<T, TSelf>
    {
        private Delegate? fieldChangeEvent;
        private Delegate? fieldChangeVisibleEvent;
        public T Value { get; set; } = default!;
        public void AddVisibleHandler(Delegate handler) => fieldChangeVisibleEvent = Delegate.Combine(fieldChangeVisibleEvent, handler);
        public void AddHiddenHandler(Delegate handler) => fieldChangeEvent = Delegate.Combine(fieldChangeEvent, handler);
    }

    internal abstract class NetRefBase<T, TSelf> : NetFieldBase<T, TSelf>
        where T : class
        where TSelf : NetRefBase<T, TSelf>
    {
        public XmlSerializer? Serializer;
        private Delegate? OnConflictResolve;
        public void AddConflictHandler(Delegate handler) => OnConflictResolve = Delegate.Combine(OnConflictResolve, handler);
    }

    internal sealed class NetInt : NetFieldBase<int, NetInt>
    {
        public NetInt(int value) => Value = value;
        public override void WriteFull(BinaryWriter writer) => writer.Write(Value);
        public override void ReadFull(BinaryReader reader, NetVersion version) => Value = reader.ReadInt32();
    }

    internal sealed class FakeNetRef : NetRefBase<FakeNetRefTarget, FakeNetRef>
    {
        public FakeNetRef(FakeNetRefTarget? value) => Value = value!;
        public override void WriteFull(BinaryWriter writer) => writer.Write(Value?.GetType().FullName ?? string.Empty);
        public override void ReadFull(BinaryReader reader, NetVersion version)
        {
            string typeName = reader.ReadString();
            Value = string.IsNullOrEmpty(typeName) ? null! : (FakeNetRefTarget)Activator.CreateInstance(Type.GetType(typeName, throwOnError: true)!)!;
        }
    }

    public sealed class FakeNetRefTarget { }
}

namespace StardewValley.Monsters
{
    internal class Monster : StardewValley.NPC
    {
        public Netcode.NetFields NetFields { get; } = new Netcode.NetFields();
        public Netcode.NetInt health = new Netcode.NetInt(10);
        public Monster() => NetFields.AddFields(health);
    }
}

namespace StardewValley.Network
{
    internal sealed class NetLocationRef
    {
        private void OnLocationNameChanged() { }
        private void OnStructureValueChanged() { }
    }
}
