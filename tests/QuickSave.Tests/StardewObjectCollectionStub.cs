#pragma warning disable CS0649 // Runtime-shaped test fields are intentionally set through reflection.
using System;
using System.Collections;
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

namespace StardewValley.Objects
{
    internal class Chest : StardewValley.Object { }
}

namespace StardewValley.TerrainFeatures
{
    internal class TerrainFeature
    {
        public StardewValley.GameLocation? currentLocation;
        public Microsoft.Xna.Framework.Vector2 currentTileLocation;
        public int AddedCallbacks { get; set; }
        public int RemovedCallbacks { get; set; }
        public virtual void OnAddedToLocation(StardewValley.GameLocation location, Microsoft.Xna.Framework.Vector2 tile) { }
    }

    internal abstract class LargeTerrainFeature : TerrainFeature { }

    internal class Bush : LargeTerrainFeature { }
    internal class ResourceClump : TerrainFeature { }
}

namespace StardewValley
{
    internal sealed class AnimatedSprite
    {
        public Character? Owner { get; private set; }
        public void SetOwner(Character owner) => Owner = owner;
    }

    internal class Character
    {
        public string Name { get; set; } = "Character";
        public Microsoft.Xna.Framework.Vector2 DefaultPosition { get; set; }
        public Netcode.NetFields NetFields { get; }
        public Netcode.NetRef<AnimatedSprite> sprite = new Netcode.NetRef<AnimatedSprite>(new AnimatedSprite());
        public int ClearCachedPositionCalls { get; private set; }

        public Character()
        {
            NetFields = new Netcode.NetFields("Character (Monster)");
            initNetFields();
        }

        private void initNetFields()
        {
            NetFields.SetOwner(this).AddField(sprite, "sprite");
            sprite.AddHiddenHandler((Netcode.NetRef<AnimatedSprite> field,
                AnimatedSprite value, AnimatedSprite newValue) =>
            {
                newValue?.SetOwner(this);
                ClearCachedPosition();
            });
        }

        private void ClearCachedPosition() => ClearCachedPositionCalls++;

        public void AddUnsafeSpriteCallback() => sprite.AddHiddenHandler(UnsafeSpriteCallback);

        private void UnsafeSpriteCallback(Netcode.NetRef<AnimatedSprite> field,
            AnimatedSprite value, AnimatedSprite newValue)
        {
            newValue?.SetOwner(this);
            ClearCachedPosition();
        }
    }

    internal class NPC : Character
    {
        public GameLocation? currentLocation { get; set; }
        public virtual void Removed() { }
    }

    // Exact CLR field shape used by DungeonDebrisClrStateCodec tests. NetFields are
    // deliberately tested by the separate runtime probe and are not represented here.
    internal class Debris
    {
        public float relativeXPosition;
        public float timeSinceDoneBouncing;
        public bool movingUp;
        public bool isFishable;
        public bool movingFinalYLevel;
        public float animationTimer;
        public int timeBeforeReturnToDroppingPlayer = 1200;
        public Character? toHover;
        public List<Chunk> Chunks { get; } = new List<Chunk>();
    }

    internal class Chunk
    {
        public int bounces;
        public float bob;
        public bool hitWall;
        public float rotation;
        public float rotationVelocity;
    }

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

    internal sealed class TestTerrainFeatureDictionary
    {
        private readonly GameLocation location;
        private readonly Dictionary<Microsoft.Xna.Framework.Vector2, StardewValley.TerrainFeatures.TerrainFeature> values = new();
        public TestTerrainFeatureDictionary(GameLocation location) => this.location = location;
        public bool TryGetValue(Microsoft.Xna.Framework.Vector2 key, out StardewValley.TerrainFeatures.TerrainFeature value) => values.TryGetValue(key, out value!);
        public bool ContainsKey(Microsoft.Xna.Framework.Vector2 key) => values.ContainsKey(key);
        public void Add(Microsoft.Xna.Framework.Vector2 key, StardewValley.TerrainFeatures.TerrainFeature value)
        {
            values.Add(key, value);
            value.currentLocation = location;
            value.AddedCallbacks++;
        }
        public bool Remove(Microsoft.Xna.Framework.Vector2 key)
        {
            if (!values.Remove(key, out StardewValley.TerrainFeatures.TerrainFeature? value)) return false;
            value.currentLocation = null;
            value.RemovedCallbacks++;
            return true;
        }
    }

    internal sealed class TestCharacterCollection : IList<NPC>
    {
        private readonly List<NPC> values = new();
        public NPC this[int index] { get => values[index]; set => values[index] = value; }
        public int Count => values.Count;
        public int RemovalCallbacks { get; private set; }
        public bool IsReadOnly => false;
        public void Add(NPC item) => values.Add(item);
        public void Clear() => values.Clear();
        public bool Contains(NPC item) => values.Contains(item);
        public void CopyTo(NPC[] array, int arrayIndex) => values.CopyTo(array, arrayIndex);
        public IEnumerator<NPC> GetEnumerator() => values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public int IndexOf(NPC item) => values.IndexOf(item);
        public void Insert(int index, NPC item) => values.Insert(index, item);
        public bool Remove(NPC item)
        {
            int index = values.IndexOf(item);
            if (index < 0) return false;
            RemoveAt(index);
            return true;
        }
        public void RemoveAt(int index)
        {
            NPC item = values[index];
            values.RemoveAt(index);
            RemovalCallbacks++;
            item.Removed();
        }
    }

    internal sealed class TestLargeTerrainFeatureCollection : IList<StardewValley.TerrainFeatures.LargeTerrainFeature>
    {
        private readonly GameLocation location;
        private readonly List<StardewValley.TerrainFeatures.LargeTerrainFeature> values = new();
        public TestLargeTerrainFeatureCollection(GameLocation location) => this.location = location;
        public StardewValley.TerrainFeatures.LargeTerrainFeature this[int index] { get => values[index]; set => values[index] = value; }
        public int Count => values.Count;
        public bool IsReadOnly => false;
        public void Add(StardewValley.TerrainFeatures.LargeTerrainFeature item)
        {
            values.Add(item);
            location.OnTerrainFeatureAdded(item, item.currentTileLocation);
        }
        public void Clear() => values.Clear();
        public bool Contains(StardewValley.TerrainFeatures.LargeTerrainFeature item) => values.Contains(item);
        public void CopyTo(StardewValley.TerrainFeatures.LargeTerrainFeature[] array, int arrayIndex) => values.CopyTo(array, arrayIndex);
        public IEnumerator<StardewValley.TerrainFeatures.LargeTerrainFeature> GetEnumerator() => values.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        public int IndexOf(StardewValley.TerrainFeatures.LargeTerrainFeature item) => values.IndexOf(item);
        public void Insert(int index, StardewValley.TerrainFeatures.LargeTerrainFeature item)
        {
            values.Insert(index, item);
            location.OnTerrainFeatureAdded(item, item.currentTileLocation);
        }
        public bool Remove(StardewValley.TerrainFeatures.LargeTerrainFeature item)
        {
            int index = values.IndexOf(item);
            if (index < 0) return false;
            RemoveAt(index);
            return true;
        }
        public void RemoveAt(int index)
        {
            var item = values[index];
            values.RemoveAt(index);
            location.OnTerrainFeatureRemoved(item);
        }
    }

    internal class GameLocation
    {
        public string NameOrUniqueName { get; set; } = "TestLocation";
        public readonly TestNetObjectDictionary netObjects = new();
        public readonly Dictionary<Microsoft.Xna.Framework.Vector2, Object> overlayObjects = new();
        public TestOverlaidDictionary Objects { get; }
        public TestTerrainFeatureDictionary terrainFeatures { get; }
        public TestCharacterCollection characters { get; } = new();
        public TestLargeTerrainFeatureCollection largeTerrainFeatures { get; }
        public List<StardewValley.TerrainFeatures.ResourceClump> resourceClumps { get; } = new();
        public GameLocation()
        {
            Objects = new TestOverlaidDictionary(this);
            terrainFeatures = new TestTerrainFeatureDictionary(this);
            largeTerrainFeatures = new TestLargeTerrainFeatureCollection(this);
        }
        public virtual void OnTerrainFeatureAdded(StardewValley.TerrainFeatures.TerrainFeature feature, Microsoft.Xna.Framework.Vector2 tile)
        {
            feature.currentLocation = this;
            feature.currentTileLocation = tile;
            feature.AddedCallbacks++;
            feature.OnAddedToLocation(this, tile);
        }
        public virtual void OnTerrainFeatureRemoved(StardewValley.TerrainFeatures.TerrainFeature feature)
        {
            feature.currentLocation = null;
            feature.RemovedCallbacks++;
        }
    }
}

#pragma warning restore CS0649
