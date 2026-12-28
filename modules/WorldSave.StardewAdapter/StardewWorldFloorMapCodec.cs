using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StardewValley;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using xTile.Display;
using xTile.Tiles;
using xTile;
using xTile.Format;

namespace QuickSave.WorldSave.StardewAdapter;

/// <summary>Full xTile map serialization using the exact runtime's built-in tBIN writer.</summary>
public sealed class WorldFloorMapPayload
{
    public byte[] TbinBytes { get; init; } = Array.Empty<byte>();
    public byte[] AssetManifestBytes { get; init; } = Array.Empty<byte>();
    public long ElapsedTime { get; init; }
    public string MapFingerprint { get; init; } = string.Empty;
    public string TbinSha256 { get; init; } = string.Empty;
    public string AssetManifestSha256 { get; init; } = string.Empty;
}

public static class StardewWorldFloorMapCodec
{
    public static WorldFloorMapPayload Capture(GameLocation location, string mapFingerprint, IDictionary<Texture2D, string> textureHashCache)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        Map map = location.map ?? throw new InvalidOperationException("Generated floor has no already-loaded xTile map.");
        if (map.Layers.Count == 0) throw new InvalidDataException("Generated floor map has no layers.");

        using var stream = new MemoryStream();
        FormatManager.Instance.BinaryFormat.Store(map, stream);
        byte[] tbin = stream.ToArray();
        if (tbin.Length == 0) throw new InvalidDataException("xTile tBIN writer produced an empty map payload.");

        byte[] manifest = CaptureAssetManifest(map, mapFingerprint, textureHashCache);
        return new WorldFloorMapPayload
        {
            TbinBytes = tbin,
            AssetManifestBytes = manifest,
            ElapsedTime = map.ElapsedTime,
            MapFingerprint = mapFingerprint ?? string.Empty,
            TbinSha256 = Sha256(tbin),
            AssetManifestSha256 = Sha256(manifest)
        };
    }

    public static byte[] CaptureAssetManifestForLoadedMap(Map map, string mapFingerprint)
    {
        if (map == null) throw new ArgumentNullException(nameof(map));
        var cache = new Dictionary<Texture2D, string>(ReferenceEqualityComparer.Instance);
        return CaptureAssetManifest(map, mapFingerprint, cache);
    }

    public static bool VerifyRoundTrip(WorldFloorMapPayload payload)
    {
        if (payload == null) throw new ArgumentNullException(nameof(payload));
        Map decoded = Decode(payload.TbinBytes, payload.ElapsedTime);
        using var stream = new MemoryStream();
        FormatManager.Instance.BinaryFormat.Store(decoded, stream);
        return decoded.ElapsedTime == payload.ElapsedTime
            && stream.ToArray().SequenceEqual(payload.TbinBytes);
    }

    public static bool VerifyRoundTripAndAssets(WorldFloorMapPayload payload, IDictionary<Texture2D, string> textureHashCache)
    {
        if (!VerifyRoundTrip(payload))
            return false;
        Map decoded = Decode(payload.TbinBytes, payload.ElapsedTime);
        IDisplayDevice displayDevice = Game1.mapDisplayDevice;
        IDictionary<TileSheet, Texture2D> loadedBefore = GetLoadedTextureCache();
        var before = new Dictionary<TileSheet, Texture2D>(ReferenceEqualityComparer.Instance);
        foreach (KeyValuePair<TileSheet, Texture2D> pair in loadedBefore) before.Add(pair.Key, pair.Value);
        bool loaded = false;
        try
        {
            loaded = true;
            decoded.LoadTileSheets(displayDevice);
            byte[] actualManifest = CaptureAssetManifest(decoded, payload.MapFingerprint, textureHashCache);
            return actualManifest.SequenceEqual(payload.AssetManifestBytes);
        }
        finally
        {
            if (loaded)
                decoded.DisposeTileSheets(displayDevice);
            IDictionary<TileSheet, Texture2D> loadedAfter = GetLoadedTextureCache();
            if (loadedAfter.Count != before.Count
                || loadedAfter.Any(pair => !before.TryGetValue(pair.Key, out Texture2D? oldTexture) || !ReferenceEquals(oldTexture, pair.Value)))
                throw new InvalidOperationException("Temporary xTile texture binding changed the live display-device cache.");
        }
    }

    public static Map Decode(byte[] tbinBytes, long elapsedTime)
    {
        if (tbinBytes == null || tbinBytes.Length == 0)
            throw new InvalidDataException("xTile tBIN payload is empty.");
        using var stream = new MemoryStream(tbinBytes, writable: false);
        Map map = FormatManager.Instance.BinaryFormat.Load(stream);
        if (stream.Position != stream.Length)
            throw new InvalidDataException("xTile tBIN payload contains trailing bytes.");
        if (map.Layers.Count == 0)
            throw new InvalidDataException("Decoded xTile map has no layers.");
        map.ElapsedTime = elapsedTime;
        return map;
    }

    private static byte[] CaptureAssetManifest(Map map, string mapFingerprint, IDictionary<Texture2D, string> textureHashCache)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("mapId", map.Id);
            writer.WriteString("mapDescription", map.Description);
            writer.WriteString("mapFingerprint", mapFingerprint ?? string.Empty);
            writer.WriteNumber("elapsedTime", map.ElapsedTime);
            IDictionary<TileSheet, Texture2D> loadedTextures = GetLoadedTextureCache();
            writer.WriteStartArray("tileSheets");
            foreach (TileSheet sheet in map.TileSheets)
            {
                if (!loadedTextures.TryGetValue(sheet, out Texture2D? texture) || texture == null)
                    throw new InvalidDataException("Tile sheet texture is not loaded: " + sheet.Id + " (" + sheet.ImageSource + ")");
                if (!textureHashCache.TryGetValue(texture, out string? pixelHash) || pixelHash == null)
                {
                    pixelHash = HashTexturePixels(texture);
                    textureHashCache[texture] = pixelHash;
                }
                writer.WriteStartObject();
                writer.WriteString("id", sheet.Id);
                writer.WriteString("imageSource", sheet.ImageSource);
                writer.WriteNumber("sheetWidth", sheet.SheetSize.Width);
                writer.WriteNumber("sheetHeight", sheet.SheetSize.Height);
                writer.WriteNumber("tileWidth", sheet.TileSize.Width);
                writer.WriteNumber("tileHeight", sheet.TileSize.Height);
                writer.WriteNumber("marginWidth", sheet.MarginWidth);
                writer.WriteNumber("marginHeight", sheet.MarginHeight);
                writer.WriteNumber("spacingWidth", sheet.SpacingWidth);
                writer.WriteNumber("spacingHeight", sheet.SpacingHeight);
                writer.WriteNumber("textureWidth", texture.Width);
                writer.WriteNumber("textureHeight", texture.Height);
                writer.WriteString("texturePixelSha256", pixelHash);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("layers");
            foreach (xTile.Layers.Layer layer in map.Layers)
            {
                writer.WriteStartObject();
                writer.WriteString("id", layer.Id);
                writer.WriteNumber("width", layer.LayerWidth);
                writer.WriteNumber("height", layer.LayerHeight);
                writer.WriteNumber("tileWidth", layer.TileWidth);
                writer.WriteNumber("tileHeight", layer.TileHeight);
                writer.WriteBoolean("visible", layer.Visible);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }


    private static IDictionary<TileSheet, Texture2D> GetLoadedTextureCache()
    {
        if (Game1.mapDisplayDevice is not XnaDisplayDevice displayDevice)
            throw new NotSupportedException("Game1.mapDisplayDevice is not the expected xTile XnaDisplayDevice.");
        FieldInfo field = typeof(XnaDisplayDevice).GetField("m_tileSheetTextures",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(XnaDisplayDevice).FullName, "m_tileSheetTextures");
        return field.GetValue(displayDevice) as IDictionary<TileSheet, Texture2D>
            ?? throw new InvalidDataException("xTile display device has no loaded tile-sheet texture dictionary.");
    }

    private static string HashTexturePixels(Texture2D texture)
    {
        if (texture.Width <= 0 || texture.Height <= 0)
            throw new InvalidDataException("Texture has invalid dimensions.");
        long totalPixels = (long)texture.Width * texture.Height;
        if (totalPixels > 100_000_000L)
            throw new InvalidDataException("Texture exceeds the per-asset pixel hashing limit.");
        const int maxChunkPixels = 65_536;
        int rowsPerChunk = Math.Max(1, maxChunkPixels / texture.Width);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Color[] pixels = new Color[texture.Width * Math.Min(rowsPerChunk, texture.Height)];
        byte[] bytes = new byte[pixels.Length * 4];
        for (int y = 0; y < texture.Height; y += rowsPerChunk)
        {
            int rows = Math.Min(rowsPerChunk, texture.Height - y);
            int count = texture.Width * rows;
            texture.GetData<Color>(0, new Rectangle(0, y, texture.Width, rows), pixels, 0, count);
            for (int i = 0; i < count; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4, 4), pixels[i].PackedValue);
            hash.AppendData(bytes, 0, count * 4);
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
