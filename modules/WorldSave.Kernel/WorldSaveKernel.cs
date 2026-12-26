using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace QuickSave.WorldSave.Kernel
{
    // The names are the public SaveGame fields in the pinned Android reference.
    public static class WorldSaveSchema
    {
        public const string Version = "1";
        public const string GameVersion = "1.6.15.3";
        public const string SmapiVersion = "4.3.2.5";
        public const string ReferenceSha256 = "498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8";
        private static readonly string[] Required = new string[] {
            "locations",
            "currentSeason",
            "dayOfMonth",
            "year",
            "dailyLuck",
            "weddingToday",
            "weddingsToday",
            "isRaining",
            "isDebrisWeather",
            "isLightning",
            "isSnowing",
            "shouldSpawnMonsters",
            "locationWeather",
            "weatherForTomorrow",
            "worldStateIDs",
            "uniqueIDForThisGame",
            "latestID",
            "CustomData",
            "whichFarm",
            "constructedBuildings",
            "builders",
            "cellarAssignments",
            "shippingBin",
            "globalInventories",
            "lostBooksFound",
            "goldenWalnuts",
            "goldenWalnutsFound",
            "miniShippingBinsObtained",
            "mineShrineActivated",
            "skullShrineActivated",
            "goldenCoconutCracked",
            "parrotPlatformsUnlocked",
            "farmPerfect",
            "foundBuriedNuts",
            "checkedGarbage",
            "visitsUntilY1Guarantee",
            "shuffleMineChests",
            "currentGemBirdIndex",
            "mine_lowestLevelReached",
            "mine_lowestLevelReachedForOrder",
            "skullCavesDifficulty",
            "minesDifficulty",
            "broadcastedMail",
            "bannedUsers",
            "bundleData",
            "limitedNutDrops",
            "specialOrders",
            "availableSpecialOrders",
            "completedSpecialOrders",
            "acceptedSpecialOrderTypes",
            "returnedDonations",
            "collectedNutTracker",
            "farmerFriendships",
            "junimoKartLeaderboards",
            "dishOfTheDay",
            "timesFedRaccoons",
            "treasureTotemsUsed",
            "perfectionWaivers",
            "seasonOfCurrentRaccoonBundle",
            "raccoonBundles",
            "activatedGoldenParrot",
            "daysPlayedWhenLastRaccoonBundleWasFinished",
            "samBandName",
            "elliottBookName",
            "moveBuildingPermissionMode",
            "useLegacyRandom",
            "allowChatCheats",
            "hasDedicatedHost",
            "highestPlayerLimit"
        };
        private static readonly string[] Excluded = new string[] {
            "player",
            "farmhands",
            "obsolete_mailbox",
            "countdownToWedding",
            "obsolete_stats",
            "junimoChest",
            "mine_permanentMineChanges",
            "options",
            "splitscreenOptions",
            "musicVolume",
            "soundVolume",
            "tutorialData",
            "shopLocationsVisited",
            "showTutorials",
            "gameVersion",
            "gameVersionLabel",
            "lastAppliedSaveFix",
            "hasApplied1_3_UpdateChanges",
            "hasApplied1_4_UpdateChanges"
        };
        private static readonly HashSet<string> RequiredSet = new HashSet<string>(Required, StringComparer.Ordinal);
        private static readonly HashSet<string> ExcludedSet = new HashSet<string>(Excluded, StringComparer.Ordinal);
        public static ReadOnlyCollection<string> RequiredFields { get { return Array.AsReadOnly(Required); } }
        internal static bool IsRequired(string name) { return RequiredSet.Contains(name); }
        internal static bool IsExcluded(string name) { return ExcludedSet.Contains(name); }
    }

    // A caller supplies names verified against the target vanilla serializer.
    // An empty catalog accepts no polymorphic XML types.
    public sealed class WorldTypeCatalog
    {
        private readonly HashSet<XName> names;
        public WorldTypeCatalog(IEnumerable<XName> allowed)
        {
            if (allowed == null) throw new ArgumentNullException("allowed");
            names = new HashSet<XName>();
            foreach (XName name in allowed)
            {
                if (name == null || Forbidden(name.LocalName))
                    throw new ArgumentException("Invalid or excluded type in catalog.", "allowed");
                names.Add(name);
            }
        }
        internal bool Allows(XName name) { return !Forbidden(name.LocalName) && names.Contains(name); }
        internal static bool Forbidden(string name)
        {
            return name == "MineShaft" || name == "VolcanoDungeon"
                || name.IndexOf("FarmTypeManager", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    public sealed class WorldSaveSnapshot
    {
        private readonly string xml;
        internal WorldSaveSnapshot(string canonicalXml) { xml = canonicalXml; }
        public byte[] Serialize() { return new UTF8Encoding(false, true).GetBytes(xml); }
    }

    // Input is a complete, already captured vanilla SaveGame XML document.
    // This component has no access to Game1, files, SMAPI or other kernels.
    public static class WorldSaveKernel
    {
        private const long MaxCharacters = 134217728;
        private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
        private static readonly XNamespace Xml = XNamespace.Xml;

        public static WorldSaveSnapshot Capture(Stream source, WorldTypeCatalog catalog,
            string gameVersion, string smapiVersion)
        {
            CheckCatalog(catalog);
            if (source == null) throw new ArgumentNullException("source");
            if (gameVersion != WorldSaveSchema.GameVersion || smapiVersion != WorldSaveSchema.SmapiVersion)
                throw new InvalidDataException("Unsupported source versions.");
            XDocument document = Read(source);
            if (document.Root == null || document.Root.Name != XName.Get("SaveGame")
                || document.Root.Attributes().Any(a => !a.IsNamespaceDeclaration))
                throw new InvalidDataException("Expected a vanilla SaveGame root.");
            return Project(document.Root, catalog, false);
        }

        public static WorldSaveSnapshot Deserialize(byte[] bytes, WorldTypeCatalog catalog)
        {
            CheckCatalog(catalog);
            if (bytes == null) throw new ArgumentNullException("bytes");
            if (bytes.Length > MaxCharacters * 4) throw new InvalidDataException("Snapshot exceeds size limit.");
            XDocument document;
            using (MemoryStream stream = new MemoryStream(bytes, false)) document = Read(stream);
            XElement root = document.Root;
            if (root == null || root.Name != XName.Get("worldSave")
                || (string)root.Attribute("schemaVersion") != WorldSaveSchema.Version
                || (string)root.Attribute("gameVersion") != WorldSaveSchema.GameVersion
                || (string)root.Attribute("smapiVersion") != WorldSaveSchema.SmapiVersion
                || root.Attributes().Any(a => !a.IsNamespaceDeclaration
                    && a.Name != XName.Get("schemaVersion") && a.Name != XName.Get("gameVersion")
                    && a.Name != XName.Get("smapiVersion")))
                throw new InvalidDataException("Unsupported snapshot header.");
            RequireContainer(root);
            XElement[] children = root.Elements().ToArray();
            if (children.Length != 1 || children[0].Name != XName.Get("fields")
                || children[0].Attributes().Any(a => !a.IsNamespaceDeclaration))
                throw new InvalidDataException("Expected one fields container.");
            return Project(children[0], catalog, true);
        }

        private static void CheckCatalog(WorldTypeCatalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
        }

        private static XDocument Read(Stream source)
        {
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.CloseInput = false;
            settings.MaxCharactersInDocument = MaxCharacters;
            using (XmlReader reader = XmlReader.Create(source, settings))
                return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }

        private static void RequireContainer(XElement element)
        {
            foreach (XNode node in element.Nodes())
            {
                if (node is XElement) continue;
                XText text = node as XText;
                if (text == null || !String.IsNullOrWhiteSpace(text.Value))
                    throw new InvalidDataException("Unexpected content in " + element.Name.LocalName);
            }
        }

        private static WorldSaveSnapshot Project(XElement source, WorldTypeCatalog catalog, bool projection)
        {
            RequireContainer(source);
            Dictionary<string, XElement> fields = new Dictionary<string, XElement>(StringComparer.Ordinal);
            foreach (XElement field in source.Elements())
            {
                string name = field.Name.LocalName;
                if (field.Name.NamespaceName.Length != 0 || fields.ContainsKey(name))
                    throw new InvalidDataException("Duplicate or qualified field: " + name);
                if (!WorldSaveSchema.IsRequired(name) && (projection || !WorldSaveSchema.IsExcluded(name)))
                    throw new InvalidDataException("Unknown field: " + name);
                fields.Add(name, field);
            }
            XElement output = new XElement("fields",
                source.Attributes().Where(a => a.IsNamespaceDeclaration).Select(a => new XAttribute(a)));
            foreach (string name in WorldSaveSchema.RequiredFields)
            {
                XElement field;
                if (!fields.TryGetValue(name, out field))
                    throw new InvalidDataException("Missing required world field: " + name);
                if (String.Equals((string)field.Attribute(Xsi + "nil"), "true", StringComparison.OrdinalIgnoreCase)
                    || (string)field.Attribute(Xsi + "nil") == "1")
                    throw new InvalidDataException("Null required world field: " + name);
                Validate(field, catalog, 0);
                if (name == "locations") ValidateLocations(field);
                if ((name == "currentSeason" || name == "dayOfMonth" || name == "year") && field.HasElements)
                    throw new InvalidDataException("Expected scalar calendar field: " + name);
                if (name == "currentSeason" && !new string[] { "spring", "summer", "fall", "winter" }.Contains(field.Value))
                    throw new InvalidDataException("Invalid season.");
                if (name == "dayOfMonth" || name == "year")
                {
                    int value;
                    if (!Int32.TryParse(field.Value, System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out value)
                        || value < 1 || (name == "dayOfMonth" && value > 28))
                        throw new InvalidDataException("Invalid calendar field: " + name);
                }
                output.Add(Canonical(field));
            }
            XElement root = new XElement("worldSave",
                new XAttribute("schemaVersion", WorldSaveSchema.Version),
                new XAttribute("gameVersion", WorldSaveSchema.GameVersion),
                new XAttribute("smapiVersion", WorldSaveSchema.SmapiVersion), output);
            return new WorldSaveSnapshot(root.ToString(SaveOptions.DisableFormatting));
        }

        private static void Validate(XElement element, WorldTypeCatalog catalog, int depth)
        {
            if (depth > 128) throw new InvalidDataException("XML nesting exceeds limit.");
            if (element.Name.NamespaceName.Length != 0)
                throw new InvalidDataException("Unexpected element namespace: " + element.Name);
            foreach (XAttribute attr in element.Attributes())
            {
                if (attr.IsNamespaceDeclaration) continue;
                if (attr.Name.Namespace != XNamespace.None && attr.Name.Namespace != Xsi && attr.Name.Namespace != Xml)
                    throw new InvalidDataException("Unexpected attribute namespace: " + attr.Name);
            }
            XAttribute nil = element.Attribute(Xsi + "nil");
            if (nil != null && nil.Value != "true" && nil.Value != "false" && nil.Value != "1" && nil.Value != "0")
                throw new InvalidDataException("Invalid xsi:nil.");
            if (nil != null && (nil.Value == "true" || nil.Value == "1") && (element.HasElements || element.Value.Length != 0))
                throw new InvalidDataException("A nil element cannot contain data.");
            XAttribute type = element.Attribute(Xsi + "type");
            if (type != null)
            {
                string[] parts = type.Value.Split(':');
                if (parts.Length > 2 || parts.Length == 0) throw new InvalidDataException("Invalid type name.");
                string local = parts[parts.Length - 1];
                try { XmlConvert.VerifyNCName(local); }
                catch (XmlException) { throw new InvalidDataException("Invalid type name."); }
                XNamespace ns = parts.Length == 2 ? element.GetNamespaceOfPrefix(parts[0]) : element.GetDefaultNamespace();
                if (ns == null || !catalog.Allows(ns + local))
                    throw new InvalidDataException("Unsupported XML type: " + type.Value);
            }
            foreach (XNode node in element.Nodes())
            {
                XElement child = node as XElement;
                if (child != null) Validate(child, catalog, depth + 1);
                else if (!(node is XText)) throw new InvalidDataException("Unsupported XML node.");
            }
        }

        private static void ValidateLocations(XElement locations)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            bool hasFarm = false;
            foreach (XElement location in locations.Elements())
            {
                if (location.Name != XName.Get("GameLocation"))
                    throw new InvalidDataException("Unexpected location entry.");
                string baseName = (string)location.Element("name");
                string uniqueName = (string)location.Element("uniqueName");
                string locationName = String.IsNullOrWhiteSpace(uniqueName) ? baseName : uniqueName;
                if (String.IsNullOrWhiteSpace(baseName) || String.IsNullOrWhiteSpace(locationName) || !names.Add(locationName))
                    throw new InvalidDataException("Missing or duplicate location name.");
                if (baseName == "Farm") hasFarm = true;
                foreach (string category in new string[] { "objects", "terrainFeatures", "characters", "buildings", "resourceClumps", "largeTerrainFeatures" })
                    if (location.Elements(category).Count() != 1
                        || String.Equals((string)location.Element(category).Attribute(Xsi + "nil"), "true", StringComparison.OrdinalIgnoreCase)
                        || (string)location.Element(category).Attribute(Xsi + "nil") == "1")
                        throw new InvalidDataException("Missing or null location category: " + category);
                foreach (XElement name in location.Elements().Where(e => e.Name == XName.Get("name") || e.Name == XName.Get("uniqueName")))
                    if (name.Value.StartsWith("UndergroundMine", StringComparison.Ordinal)
                        || name.Value.StartsWith("VolcanoDungeon", StringComparison.Ordinal))
                        throw new InvalidDataException("Generated dungeon location is outside World Save.");
            }
            if (!hasFarm)
                throw new InvalidDataException("The vanilla Farm location is required.");
        }

        private static XElement Canonical(XElement element)
        {
            XElement result = new XElement(element.Name);
            foreach (XAttribute attr in element.Attributes()
                .OrderBy(a => a.IsNamespaceDeclaration ? 0 : 1)
                .ThenBy(a => a.Name.NamespaceName, StringComparer.Ordinal)
                .ThenBy(a => a.Name.LocalName, StringComparer.Ordinal))
                result.Add(new XAttribute(attr));
            bool hasElements = element.Elements().Any();
            bool mixed = element.Nodes().OfType<XText>().Any(t => !String.IsNullOrWhiteSpace(t.Value));
            foreach (XNode node in element.Nodes())
            {
                XElement child = node as XElement;
                if (child != null) result.Add(Canonical(child));
                else
                {
                    XText text = node as XText;
                    if (text != null && (!hasElements || mixed || !String.IsNullOrWhiteSpace(text.Value)))
                        result.Add(new XText(text.Value));
                }
            }
            return result;
        }
    }
}
