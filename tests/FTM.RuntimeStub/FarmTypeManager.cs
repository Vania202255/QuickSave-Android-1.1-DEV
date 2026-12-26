using System.Collections.Generic;
using System.Linq;

namespace StardewModdingAPI
{
    // Minimal interface contracts matching the public SMAPI members exposed by FTM 1.26.1.
    public interface IManifest
    {
        string UniqueID { get; }
    }

    public interface IContentPack
    {
        IManifest Manifest { get; }
    }
}

namespace FarmTypeManager
{
    public static class ModEntry
    {
        private sealed class FarmData
        {
            public object? Config { get; set; }
            public object? Save { get; set; }
            public StardewModdingAPI.IContentPack? Pack { get; set; }

            public FarmData(StardewModdingAPI.IContentPack? pack)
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
            new FarmData(new TestPack(new TestManifest(uniqueId)));

        public static void SetFarmDataList(params object[] entries) =>
            Utility.FarmDataList = entries.Cast<FarmData>().ToList();
    }

    public sealed class TestPack : StardewModdingAPI.IContentPack
    {
        private readonly StardewModdingAPI.IManifest manifest;

        public TestPack(StardewModdingAPI.IManifest manifest)
        {
            this.manifest = manifest;
        }

        // Explicit implementation ensures the resolver's interface-property fallback is exercised.
        StardewModdingAPI.IManifest StardewModdingAPI.IContentPack.Manifest => this.manifest;
    }

    public sealed class TestManifest : StardewModdingAPI.IManifest
    {
        private readonly string uniqueId;

        public TestManifest(string uniqueId)
        {
            this.uniqueId = uniqueId;
        }

        // Explicit implementation mirrors interface-backed SMAPI metadata access.
        string StardewModdingAPI.IManifest.UniqueID => this.uniqueId;
    }
}
