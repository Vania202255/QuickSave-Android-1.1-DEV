using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace Netcode
{
    internal interface INetSerializable
    {
        string Name { get; set; }
        void WriteFull(BinaryWriter writer);
        void ReadFull(BinaryReader reader, NetVersion version);
    }

    internal abstract class AbstractNetSerializable : INetSerializable
    {
        public string Name { get; set; } = string.Empty;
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
        public NetFields(string name = "Monster") { Name = name; }
        public INetRoot? Root { get; set; }
        public object? Owner { get; private set; }
        public NetFields SetOwner(object owner) { Owner = owner; return this; }
        public NetFields AddField(INetSerializable field, string name)
        {
            field.Name = Name + ": " + name;
            fields.Add(field);
            return this;
        }
        public void AddFields(params INetSerializable[] values)
        {
            foreach (INetSerializable field in values)
                AddField(field, "extra-" + fields.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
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
        private T value = default!;
        public T Value
        {
            get => value;
            set
            {
                T oldValue = this.value;
                this.value = value;
                if (!EqualityComparer<T>.Default.Equals(oldValue, value))
                {
                    fieldChangeEvent?.DynamicInvoke((TSelf)this, oldValue, value);
                    fieldChangeVisibleEvent?.DynamicInvoke((TSelf)this, oldValue, value);
                }
            }
        }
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

    internal sealed class NetString : NetFieldBase<string, NetString>
    {
        public NetString(string value = "") => Value = value;
        public override void WriteFull(BinaryWriter writer) => writer.Write(Value ?? string.Empty);
        public override void ReadFull(BinaryReader reader, NetVersion version) => Value = reader.ReadString();
    }

    internal sealed class NetBool : NetFieldBase<bool, NetBool>
    {
        public NetBool(bool value = false) => Value = value;
        public override void WriteFull(BinaryWriter writer) => writer.Write(Value);
        public override void ReadFull(BinaryReader reader, NetVersion version) => Value = reader.ReadBoolean();
    }

    internal sealed class NetRef<T> : NetRefBase<T, NetRef<T>> where T : class
    {
        public NetRef(T? value = null) { Value = value!; }
        public override void WriteFull(BinaryWriter writer) =>
            writer.Write(Value?.GetType().FullName ?? string.Empty);
        public override void ReadFull(BinaryReader reader, NetVersion version)
        {
            string typeName = reader.ReadString();
            Value = string.IsNullOrEmpty(typeName) ? null! : (T)Activator.CreateInstance(typeof(T))!;
        }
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
        public Netcode.NetInt health = new Netcode.NetInt(10);
        public Monster()
        {
            NetFields.AddField(health, "health");
            sprite.Value = new StardewValley.AnimatedSprite();
        }
    }
}

namespace StardewValley.Network
{
    internal sealed class NetLocationRef
    {
        private bool _dirty = true;
        public readonly Netcode.NetString locationName = new Netcode.NetString();
        public readonly Netcode.NetBool isStructure = new Netcode.NetBool();
        public Netcode.NetFields NetFields { get; } = new Netcode.NetFields("NetLocationRef");
        public bool Dirty { get => _dirty; set => _dirty = value; }

        public NetLocationRef()
        {
            NetFields.SetOwner(this)
                .AddField(locationName, "locationName")
                .AddField(isStructure, "isStructure");
            locationName.AddVisibleHandler((Netcode.NetString field, string oldValue, string newValue) =>
            {
                _dirty = true;
            });
            isStructure.AddVisibleHandler((Netcode.NetBool field, bool oldValue, bool newValue) =>
            {
                _dirty = true;
            });
        }
    }
}
