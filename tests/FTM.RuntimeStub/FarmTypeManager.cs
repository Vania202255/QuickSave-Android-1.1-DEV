using System.Collections.Generic;
using System.Linq;

namespace FarmTypeManager;

public static class ModEntry
{
    private sealed class FarmData
    {
        public object? Pack { get; set; }

        public FarmData(object? pack)
        {
            this.Pack = pack;
        }
    }

    private static class Utility
    {
        public static List<FarmData> FarmDataList = new List<FarmData>();
    }

    public static object CreateLocalFarmData() => new FarmData(null);

    public static object CreatePackFarmData(string uniqueId) =>
        new FarmData(new TestPack { Manifest = new TestManifest { UniqueID = uniqueId } });

    public static void SetFarmDataList(params object[] entries) =>
        Utility.FarmDataList = entries.Cast<FarmData>().ToList();
}

public sealed class TestPack
{
    public TestManifest Manifest { get; set; } = new TestManifest();
}

public sealed class TestManifest
{
    public string UniqueID { get; set; } = string.Empty;
}
