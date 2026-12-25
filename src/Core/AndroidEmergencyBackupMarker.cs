using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace QuickSave.Core;

internal sealed class EmergencyBackupMarkerData
{
    public string Slot { get; set; } = string.Empty;
    public string Nonce { get; set; } = string.Empty;
    public string SaveName { get; set; } = string.Empty;
    public ulong UniqueId { get; set; }
    public long CreatedUtcTicks { get; set; }
    public int Day { get; set; }
    public string Season { get; set; } = string.Empty;
    public int Year { get; set; }
    public int TimeOfDay { get; set; }
    public string LocationName { get; set; } = string.Empty;
}

internal static class EmergencyBackupMarker
{
    private const string FileName = "android-emergency.marker";
    private const string Format = "1";
    public static string GetPath(SlotStore store) => Path.Combine(store.StateRoot, FileName);

    public static byte[] Serialize(EmergencyBackupMarkerData marker)
    {
        Validate(marker);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["format"] = Format, ["slot"] = marker.Slot, ["nonce"] = marker.Nonce,
            ["saveName"] = marker.SaveName, ["uniqueId"] = marker.UniqueId.ToString(CultureInfo.InvariantCulture),
            ["createdUtcTicks"] = marker.CreatedUtcTicks.ToString(CultureInfo.InvariantCulture),
            ["day"] = marker.Day.ToString(CultureInfo.InvariantCulture), ["season"] = marker.Season,
            ["year"] = marker.Year.ToString(CultureInfo.InvariantCulture),
            ["timeOfDay"] = marker.TimeOfDay.ToString(CultureInfo.InvariantCulture), ["locationName"] = marker.LocationName,
        };
        return KeyValueFile.SerializeToBytes(values);
    }

    public static bool TryParse(byte[] bytes, out EmergencyBackupMarkerData? marker, out string error)
    {
        marker = null; error = string.Empty;
        try
        {
            Dictionary<string, string> values = KeyValueFile.Parse(bytes);
            if (KeyValueFile.Require(values, "format") != Format) throw new FormatException("unsupported emergency marker format");
            var parsed = new EmergencyBackupMarkerData
            {
                Slot = KeyValueFile.Require(values, "slot"), Nonce = KeyValueFile.Require(values, "nonce"),
                SaveName = KeyValueFile.Require(values, "saveName"),
                UniqueId = ulong.Parse(KeyValueFile.Require(values, "uniqueId"), NumberStyles.None, CultureInfo.InvariantCulture),
                CreatedUtcTicks = KeyValueFile.GetLong(values, "createdUtcTicks", 0),
                Day = KeyValueFile.GetInt(values, "day", 0), Season = KeyValueFile.Get(values, "season"),
                Year = KeyValueFile.GetInt(values, "year", 0), TimeOfDay = KeyValueFile.GetInt(values, "timeOfDay", 0),
                LocationName = KeyValueFile.Get(values, "locationName"),
            };
            Validate(parsed); marker = parsed; return true;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    public static void Write(SlotStore store, EmergencyBackupMarkerData marker)
    {
        byte[] bytes = Serialize(marker); store.EnsureLayout(); FileOps.WriteAllBytesDurable(GetPath(store), bytes);
    }

    public static bool TryRead(SlotStore store, out EmergencyBackupMarkerData? marker, out string error)
    {
        marker = null; error = string.Empty;
        string path = GetPath(store);
        if (!File.Exists(path)) { error = "emergency marker is absent"; return false; }
        try { return TryParse(File.ReadAllBytes(path), out marker, out error); }
        catch (Exception ex) { error = ex.Message; return false; }
    }

    public static void Clear(SlotStore store)
    {
        string path = GetPath(store);
        if (File.Exists(path)) File.Delete(path);
    }

    private static void Validate(EmergencyBackupMarkerData marker)
    {
        if (!SlotStore.IsValidSlot(marker.Slot) || !IsNonce(marker.Nonce)
            || string.IsNullOrWhiteSpace(marker.SaveName) || marker.UniqueId == 0
            || marker.CreatedUtcTicks <= 0 || marker.CreatedUtcTicks > DateTime.MaxValue.Ticks)
            throw new InvalidDataException("emergency marker identity is invalid");
    }

    private static bool IsNonce(string value)
    {
        if (value == null || value.Length != 32) return false;
        foreach (char c in value)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        return true;
    }
}
