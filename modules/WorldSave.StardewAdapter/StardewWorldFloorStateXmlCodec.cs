using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using StardewValley;

namespace QuickSave.WorldSave.StardewAdapter;

public sealed class WorldFloorStateXmlRoundTripResult
{
    public bool XmlRoundTripVerified { get; init; }
    public bool NetFieldsRoundTripVerified { get; init; }
    public string RestoredRuntimeType { get; init; } = string.Empty;
    public string RestoredXmlSha256 { get; init; } = string.Empty;
    public string RestoredNetFieldsSha256 { get; init; } = string.Empty;
}

public static class StardewWorldFloorStateXmlCodec
{
    public static WorldFloorStateXmlRoundTripResult VerifyRoundTrip(GameLocation original,
        byte[] serializedState, byte[] originalNetFields)
    {
        if (original == null) throw new ArgumentNullException(nameof(original));
        if (serializedState == null || serializedState.Length == 0)
            throw new InvalidDataException("Floor serialized state XML is empty.");
        if (originalNetFields == null || originalNetFields.Length == 0)
            throw new InvalidDataException("Floor NetFields payload is empty.");

        GameLocation restored = StardewWorldSaveSnapshotSource.Deserialize<GameLocation>(serializedState);
        if (restored.GetType() != original.GetType())
            throw new InvalidDataException("SaveSerializer round-trip changed the generated floor runtime type: "
                + original.GetType().FullName + " -> " + restored.GetType().FullName);

        byte[] restoredXml = StardewWorldSaveSnapshotSource.Serialize(restored);
        byte[] restoredNetFields;
        using (var stream = new MemoryStream())
        {
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
                restored.NetFields.WriteFull(writer);
            restoredNetFields = stream.ToArray();
        }

        return new WorldFloorStateXmlRoundTripResult
        {
            XmlRoundTripVerified = serializedState.SequenceEqual(restoredXml),
            NetFieldsRoundTripVerified = originalNetFields.SequenceEqual(restoredNetFields),
            RestoredRuntimeType = restored.GetType().FullName ?? restored.GetType().Name,
            RestoredXmlSha256 = Sha256(restoredXml),
            RestoredNetFieldsSha256 = Sha256(restoredNetFields)
        };
    }

    private static string Sha256(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
