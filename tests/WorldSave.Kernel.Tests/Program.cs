using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using QuickSave.WorldSave.Kernel;

internal static class Program
{
    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private static readonly WorldTypeCatalog Catalog = new WorldTypeCatalog(new XName[] { XName.Get("Farm"), XName.Get("Object") });
    private static int passed;
    private static int failed;

    private static XElement Fixture()
    {
        XElement root = new XElement("SaveGame", new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName));
        foreach (string name in WorldSaveSchema.RequiredFields)
        {
            XElement field = new XElement(name);
            if (name == "currentSeason") field.Value = "spring";
            if (name == "dayOfMonth" || name == "year") field.Value = "1";
            if (name == "locations")
            {
                XElement farm = new XElement("GameLocation", new XAttribute(Xsi + "type", "Farm"), new XElement("name", "Farm"));
                foreach (string category in new string[] { "objects", "terrainFeatures", "characters", "buildings", "resourceClumps", "largeTerrainFeatures" })
                    farm.Add(new XElement(category));
                field.Add(farm);
            }
            root.Add(field);
        }
        root.Add(new XElement("player", new XElement("name", "excluded")));
        return root;
    }

    private static WorldSaveSnapshot Capture(XElement root)
    {
        using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(root.ToString(SaveOptions.DisableFormatting))))
            return WorldSaveKernel.Capture(stream, Catalog, "1.6.15.3", "4.3.2.5");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (Exception error) { if (error is T) return; throw; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    private static void Run(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine("PASS " + name); }
        catch (Exception error) { failed++; Console.WriteLine("FAIL " + name + ": " + error); }
    }

    private static int Main()
    {
        Run("schema has pinned fields", delegate {
            Check(WorldSaveSchema.RequiredFields.Count == 69, "Unexpected field count");
            Check(WorldSaveSchema.RequiredFields.Distinct(StringComparer.Ordinal).Count() == 69, "Duplicate fields");
            foreach (string name in new string[] { "locations", "worldStateIDs", "bundleData", "globalInventories", "locationWeather", "farmerFriendships" })
                Check(WorldSaveSchema.RequiredFields.Contains(name), "Missing " + name);
            Check(!WorldSaveSchema.RequiredFields.Contains("player"), "Player is outside world projection");
        });
        Run("empty farm collections are retained", delegate {
            XDocument doc = XDocument.Parse(Encoding.UTF8.GetString(Capture(Fixture()).Serialize()));
            Check(doc.Root.Element("fields").Element("locations").Element("GameLocation").Element("objects") != null, "Missing objects");
            Check(doc.Root.Element("fields").Element("player") == null, "Player leaked");
        });
        Run("deterministic field and attribute order", delegate {
            XElement a = Fixture(), b = Fixture();
            XElement objA = new XElement("item", new XAttribute("z", "2"), new XAttribute("a", "1"), new XAttribute(Xsi + "type", "Object"), "payload");
            XElement objB = new XElement("item", new XAttribute(Xsi + "type", "Object"), new XAttribute("a", "1"), new XAttribute("z", "2"), "payload");
            a.Element("locations").Element("GameLocation").Element("objects").Add(objA);
            b.Element("locations").Element("GameLocation").Element("objects").Add(objB);
            b.ReplaceNodes(b.Elements().Reverse().Select(e => new XElement(e)).ToArray());
            Check(Capture(a).Serialize().SequenceEqual(Capture(b).Serialize()), "Non-deterministic output");
        });
        Run("round trip preserves nested payload", delegate {
            XElement root = Fixture();
            root.Element("locations").Element("GameLocation").Element("objects").Add(new XElement("item", new XAttribute(Xsi + "type", "Object"), "  payload  "));
            byte[] bytes = Capture(root).Serialize();
            byte[] roundTrip = WorldSaveKernel.Deserialize(bytes, Catalog).Serialize();
            Check(bytes.SequenceEqual(roundTrip), "Round trip differs");
            Check(Encoding.UTF8.GetString(roundTrip).Contains("  payload  "), "Text changed");
        });
        Run("missing field rejected", delegate {
            XElement root = Fixture(); root.Element("bundleData").Remove();
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("duplicate field rejected", delegate {
            XElement root = Fixture(); root.Add(new XElement("year", "2"));
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("unknown field rejected", delegate {
            XElement root = Fixture(); root.Add(new XElement("newWorldState"));
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("unknown polymorphic type rejected", delegate {
            XElement root = Fixture(); root.Element("locations").Element("GameLocation").SetAttributeValue(Xsi + "type", "ModLocation");
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("generated locations rejected", delegate {
            XElement root = Fixture(); root.Element("locations").Element("GameLocation").Element("name").Value = "UndergroundMine12";
            Expect<InvalidDataException>(delegate { Capture(root); });
            Expect<ArgumentException>(delegate { new WorldTypeCatalog(new XName[] { XName.Get("MineShaft") }); });
        });
        Run("missing location category rejected", delegate {
            XElement root = Fixture(); root.Element("locations").Element("GameLocation").Element("terrainFeatures").Remove();
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("empty world rejected", delegate {
            XElement root = Fixture(); root.Element("locations").RemoveNodes();
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("invalid calendar rejected", delegate {
            XElement root = Fixture(); root.Element("dayOfMonth").Value = "29";
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("null required field rejected", delegate {
            XElement root = Fixture(); root.Element("worldStateIDs").SetAttributeValue(Xsi + "nil", "true");
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("source version rejected", delegate {
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(Fixture().ToString())))
                Expect<InvalidDataException>(delegate { WorldSaveKernel.Capture(stream, Catalog, "1.6.15.2", "4.3.2.5"); });
        });
        Run("future schema rejected", delegate {
            string xml = Encoding.UTF8.GetString(Capture(Fixture()).Serialize()).Replace("schemaVersion=\"1\"", "schemaVersion=\"2\"");
            Expect<InvalidDataException>(delegate { WorldSaveKernel.Deserialize(Encoding.UTF8.GetBytes(xml), Catalog); });
        });
        Run("truncated data rejected", delegate {
            byte[] bytes = Capture(Fixture()).Serialize();
            Expect<XmlException>(delegate { WorldSaveKernel.Deserialize(bytes.Take(bytes.Length / 2).ToArray(), Catalog); });
        });
        Run("DTD rejected", delegate {
            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes("<!DOCTYPE SaveGame [<!ENTITY x 'bad'>]><SaveGame>&x;</SaveGame>")))
                Expect<XmlException>(delegate { WorldSaveKernel.Capture(stream, Catalog, "1.6.15.3", "4.3.2.5"); });
        });
        Run("invalid nil and scalar shape rejected", delegate {
            XElement root = Fixture(); root.Element("worldStateIDs").SetAttributeValue(Xsi + "nil", "maybe");
            Expect<InvalidDataException>(delegate { Capture(root); });
            root = Fixture(); root.Element("year").ReplaceNodes(new XElement("value", "1"));
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("nested type policy enforced", delegate {
            XElement root = Fixture();
            root.Element("locations").Element("GameLocation").Element("objects").Add(
                new XElement("item", new XAttribute(Xsi + "type", "ModObject")));
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("duplicate location identity rejected", delegate {
            XElement root = Fixture();
            root.Element("locations").Add(new XElement(root.Element("locations").Element("GameLocation")));
            Expect<InvalidDataException>(delegate { Capture(root); });
        });
        Run("null inputs rejected", delegate {
            Expect<ArgumentNullException>(delegate { WorldSaveKernel.Deserialize(null, Catalog); });
            Expect<ArgumentNullException>(delegate { WorldSaveKernel.Deserialize(new byte[0], null); });
        });
        Console.WriteLine("PASSED=" + passed + " FAILED=" + failed);
        return failed == 0 ? 0 : 1;
    }
}
