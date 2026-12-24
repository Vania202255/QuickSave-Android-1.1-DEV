using System;
using System.Collections.Generic;

namespace Microsoft.Xna.Framework
{
    internal struct Vector2 : IEquatable<Vector2>
    {
        public float X { get; }
        public float Y { get; }
        public Vector2(float x, float y) { X = x; Y = y; }
        public bool Equals(Vector2 other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object? obj) => obj is Vector2 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y);
    }
}

namespace StardewValley
{
    internal class Object { }

    internal sealed class TestNetObjectDictionary
    {
        private readonly Dictionary<Microsoft.Xna.Framework.Vector2, Object> values = new();
        public bool TryGetValue(Microsoft.Xna.Framework.Vector2 key, out Object value) => values.TryGetValue(key, out value!);
        public bool ContainsKey(Microsoft.Xna.Framework.Vector2 key) => values.ContainsKey(key);
        public void Add(Microsoft.Xna.Framework.Vector2 key, Object value) => values.Add(key, value);
        public bool Remove(Microsoft.Xna.Framework.Vector2 key) => values.Remove(key);
    }

    internal sealed class TestOverlaidDictionary
    {
        private readonly GameLocation location;
        public TestOverlaidDictionary(GameLocation location) => this.location = location;
        public bool ContainsKey(Microsoft.Xna.Framework.Vector2 key) =>
            location.overlayObjects.ContainsKey(key) || location.netObjects.ContainsKey(key);
        public bool Remove(Microsoft.Xna.Framework.Vector2 key) =>
            location.overlayObjects.ContainsKey(key)
                ? location.overlayObjects.Remove(key)
                : location.netObjects.Remove(key);
    }

    internal sealed class GameLocation
    {
        public readonly TestNetObjectDictionary netObjects = new();
        public readonly Dictionary<Microsoft.Xna.Framework.Vector2, Object> overlayObjects = new();
        public TestOverlaidDictionary Objects { get; }
        public GameLocation() => Objects = new TestOverlaidDictionary(this);
    }
}
