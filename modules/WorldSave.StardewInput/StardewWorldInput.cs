using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using Microsoft.Xna.Framework;
using QuickSave.WorldSave.Kernel;
using StardewValley;
using StardewValley.Locations;
using StardewValley.SaveSerialization;

namespace QuickSave.WorldSave.StardewInput
{
    // Accepts a detached vanilla SaveGame supplied by the caller.
    // It never reads Game1, registers events, or changes the live game.
    public static class StardewWorldInput
    {
        private const string GameHash = "498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8";
        private const string MonoGameHash = "53eaa979a1862720abd0a2f9527669cf778acaa87a3146eacbbd6b33e428f463";

        public static WorldSaveSnapshot Capture(SaveGame detachedSave, string smapiVersion)
        {
            if (detachedSave == null) throw new ArgumentNullException("detachedSave");
            if (detachedSave.GetType() != typeof(SaveGame))
                throw new InvalidDataException("A vanilla SaveGame is required.");
            if (smapiVersion != WorldSaveSchema.SmapiVersion)
                throw new InvalidDataException("Unsupported SMAPI version.");

            Assembly game = typeof(SaveGame).Assembly;
            if (detachedSave.locations == null)
                throw new InvalidDataException("Locations are missing.");
            foreach (GameLocation location in detachedSave.locations)
            {
                if (location == null || location.GetType().Assembly != game
                    || location is MineShaft || location is VolcanoDungeon)
                    throw new InvalidDataException("A non-vanilla or generated location is outside World Save.");
            }

            WorldTypeCatalog catalog = CreateCatalog();
            using (MemoryStream stream = new MemoryStream())
            {
                XmlWriterSettings settings = new XmlWriterSettings();
                settings.Encoding = new UTF8Encoding(false);
                settings.CloseOutput = false;
                using (XmlWriter writer = XmlWriter.Create(stream, settings))
                    SaveSerializer.Serialize(writer, detachedSave);
                stream.Position = 0;
                return WorldSaveKernel.Capture(stream, catalog, WorldSaveSchema.GameVersion, smapiVersion);
            }
        }

        public static WorldTypeCatalog CreateCatalog()
        {
            Assembly game = typeof(SaveGame).Assembly;
            Assembly graphics = typeof(Vector2).Assembly;
            VerifyAssembly(game, GameHash);
            VerifyAssembly(graphics, MonoGameHash);
            List<XName> names = new List<XName>();
            AddTypes(game, names);
            AddTypes(graphics, names);
            string[] primitives = new string[] { "string", "boolean", "byte", "unsignedByte", "short", "unsignedShort",
                "int", "unsignedInt", "long", "unsignedLong", "float", "double", "decimal", "dateTime", "base64Binary" };
            foreach (string primitive in primitives)
                names.Add(XName.Get(primitive, "http://www.w3.org/2001/XMLSchema"));
            return new WorldTypeCatalog(names);
        }

        private static void VerifyAssembly(Assembly assembly, string expected)
        {
            string path = assembly.Location;
            if (String.IsNullOrEmpty(path))
                throw new InvalidDataException("Cannot verify the assembly location.");
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 hash = SHA256.Create())
            {
                string actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (actual != expected) throw new InvalidDataException("Unexpected reference assembly: " + assembly.GetName().Name);
            }
        }

        private static void AddTypes(Assembly assembly, List<XName> names)
        {
            foreach (Type type in assembly.GetExportedTypes())
            {
                if (type.IsGenericType || type.IsAbstract || type.IsInterface
                    || typeof(MineShaft).IsAssignableFrom(type) || typeof(VolcanoDungeon).IsAssignableFrom(type))
                    continue;
                object[] attributes = type.GetCustomAttributes(typeof(XmlTypeAttribute), false);
                XmlTypeAttribute xml = attributes.Length == 0 ? null : (XmlTypeAttribute)attributes[0];
                if (xml != null && (xml.AnonymousType || !xml.IncludeInSchema)) continue;
                string name = xml != null && !String.IsNullOrEmpty(xml.TypeName) ? xml.TypeName : type.Name;
                if (name == "MineShaft" || name == "VolcanoDungeon"
                    || name.IndexOf("FarmTypeManager", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                try { XmlConvert.VerifyNCName(name); }
                catch (XmlException) { continue; }
                names.Add(XName.Get(name, xml == null ? "" : xml.Namespace ?? ""));
            }
        }
    }
}
