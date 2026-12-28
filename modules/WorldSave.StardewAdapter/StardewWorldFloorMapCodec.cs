using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StardewValley;
using xTile;
using xTile.Format;

namespace QuickSave.WorldSave.StardewAdapter;

/// <summary>Full xTile map serialization using the exact runtime's built-in tBIN writer.</summary>
public sealed class WorldFloorMapPayload
{
    public byte[] TbinBytes { get; init; } = Array.Empty<byte>();
    public byte[] AssetManifestBytes { get; init; } = Array.Empty<byte>();
    public long ElapsedTime { get; init; }
    public string TbinSha256 { get; init; } = string.Empty;
    public string AssetManifestSha256 { get; init; } = string.Empty;
}

public static class StardewWorldFloorMapCodec
{
    public static WorldFloorMapPayload Capture(GameLocation location, string mapFingerprint)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        Map map = location.map ?? throw new InvalidOperationException("Generated floor has no already-loaded xTile map.");
        if (map.Layers.Count == 0) throw new InvalidDataException("Generated floor map has no layers.");

        using var stream = new MemoryStream();
        FormatManager.Instance.BinaryFormat.Store(map, stream);
        byte[] tbin = stream.ToArray();
        if (tbin.Length == 0) throw new InvalidDataException("xTile tBIN writer produced an empty map payload.");

        byte[] manifest = CaptureAssetManifest(map, mapFingerprint);
        return new WorldFloorMapPayload
        {
            TbinBytes = tbin,
            AssetManifestBytes = manifest,
            ElapsedTime = map.ElapsedTime,
            TbinSha256 = Sha256(tbin),
            AssetManifestSha256 = Sha256(manifest)
        };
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

    private static byte[] CaptureAssetManifest(Map map, string mapFingerprint)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("mapId", map.Id);
            writer.WriteString("mapDescription", map.Description);
            writer.WriteString("mapFingerprint", mapFingerprint ?? string.Empty);
            writer.WriteNumber("elapsedTime", map.ElapsedTime);
            writer.WriteStartArray("tileSheets");
            foreach (xTile.Tiles.TileSheet sheet in map.TileSheets)
            {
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

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
