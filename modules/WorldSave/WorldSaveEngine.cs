using System;
using System.Globalization;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace QuickSave.WorldSave;

/// <summary>
/// Autonomous policy engine for the vanilla world-save contract. It has no SMAPI, Game1,
/// SaveService, file-transaction, FTM, dungeon, or lifecycle dependency.
/// </summary>
public sealed class WorldSaveEngine
{
    public WorldSaveCaptureResult Capture(IWorldSaveSnapshotSource source)
    {
        if (source == null)
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.AdapterFailure, "snapshot source is null");

        WorldSaveRawSnapshot raw;
        try
        {
            raw = source.Capture();
        }
        catch (Exception ex)
        {
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.AdapterFailure, "snapshot source failed: " + ex.GetType().Name + ": " + ex.Message);
        }

        if (raw == null)
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.AdapterFailure, "snapshot source returned null");
        if (!raw.Identity.IsValid)
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.InvalidIdentity, "vanilla save identity is incomplete or invalid");
        if (!raw.Metadata.IsValid)
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.InvalidMetadata, "vanilla world date or game-version metadata is invalid");
        if (!ValidateLocationManifest(raw.Locations, out string locationMessage))
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.InvalidLocationManifest, locationMessage);
        if (!raw.CoverageComplete)
        {
            string detail = string.Join("; ", raw.UnsupportedFindings);
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.IncompleteCoverage,
                detail.Length == 0 ? "vanilla save graph coverage is incomplete" : "vanilla save graph coverage is incomplete: " + detail);
        }

        byte[] saveGameXml = raw.SaveGameXmlUnsafe;
        byte[] farmerXml = raw.FarmerXmlUnsafe;
        WorldSaveErrorCode validation = ValidateXml(saveGameXml, WorldSaveContract.SaveGameRoot,
            WorldSaveErrorCode.EmptySaveGamePayload, WorldSaveErrorCode.InvalidSaveGameXml,
            WorldSaveErrorCode.WrongSaveGameRoot, out string message);
        if (validation != WorldSaveErrorCode.None)
            return WorldSaveCaptureResult.Failed(validation, message);
        validation = ValidateXml(farmerXml, WorldSaveContract.FarmerRoot,
            WorldSaveErrorCode.EmptyFarmerPayload, WorldSaveErrorCode.InvalidFarmerXml,
            WorldSaveErrorCode.WrongFarmerRoot, out message);
        if (validation != WorldSaveErrorCode.None)
            return WorldSaveCaptureResult.Failed(validation, message);

        var document = new WorldSaveDocument(WorldSaveContract.CurrentVersion, raw.Identity, raw.Metadata, raw.Locations,
            saveGameXml, farmerXml, Sha256(saveGameXml), Sha256(farmerXml));
        return WorldSaveCaptureResult.Succeeded(document);
    }

    /// <summary>
    /// Creates an immutable load plan only after validating schema, stable slot identity,
    /// payload hashes and both vanilla XML documents. No runtime or filesystem action occurs.
    /// </summary>
    public WorldSavePreflightResult PrepareRestore(WorldSaveDocument document, WorldSaveIdentity expectedIdentity)
    {
        if (document == null || expectedIdentity == null)
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.InvalidIdentity, "document or expected identity is null");
        if (document.SchemaVersion != WorldSaveContract.CurrentVersion)
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.UnsupportedSchemaVersion, "unsupported world-save schema version " + document.SchemaVersion);
        if (!expectedIdentity.IsValid || !document.Identity.IsValid || !document.Identity.Equals(expectedIdentity))
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.IdentityMismatch, "snapshot identity does not match the expected save identity");
        if (!document.Metadata.IsValid)
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.InvalidMetadata, "snapshot world metadata is invalid");
        if (!ValidateLocationManifest(document.Locations, out string locationMessage))
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.InvalidLocationManifest, locationMessage);

        byte[] saveGameXml = document.SaveGameXmlUnsafe;
        byte[] farmerXml = document.FarmerXmlUnsafe;
        if (!FixedTimeEquals(Sha256(saveGameXml), document.SaveGameSha256))
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.SaveGameHashMismatch, "SaveGame XML SHA-256 mismatch");
        if (!FixedTimeEquals(Sha256(farmerXml), document.FarmerSha256))
            return new WorldSavePreflightResult(null, WorldSaveErrorCode.FarmerHashMismatch, "Farmer XML SHA-256 mismatch");

        WorldSaveErrorCode validation = ValidateXml(saveGameXml, WorldSaveContract.SaveGameRoot,
            WorldSaveErrorCode.EmptySaveGamePayload, WorldSaveErrorCode.InvalidSaveGameXml,
            WorldSaveErrorCode.WrongSaveGameRoot, out string message);
        if (validation != WorldSaveErrorCode.None)
            return new WorldSavePreflightResult(null, validation, message);
        validation = ValidateXml(farmerXml, WorldSaveContract.FarmerRoot,
            WorldSaveErrorCode.EmptyFarmerPayload, WorldSaveErrorCode.InvalidFarmerXml,
            WorldSaveErrorCode.WrongFarmerRoot, out message);
        if (validation != WorldSaveErrorCode.None)
            return new WorldSavePreflightResult(null, validation, message);

        return new WorldSavePreflightResult(new WorldSaveRestorePlan(document), WorldSaveErrorCode.None, string.Empty);
    }

    /// <summary>
    /// Completes post-load validation after the host has run vanilla SaveGame.Load and
    /// observed its normal asynchronous lifecycle. The core never calls SaveGame.Load itself.
    /// </summary>
    public WorldSaveRestoreResult CompleteRestore(
        WorldSaveRestorePlan plan,
        WorldSaveRuntimeState? actualState,
        string? runtimeLoadError = null)
    {
        if (plan == null)
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PreflightRejected, WorldSaveErrorCode.InvalidIdentity, "restore plan is null");

        if (!string.IsNullOrWhiteSpace(runtimeLoadError))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.LoadFailed, WorldSaveErrorCode.RuntimeLoadFailed,
                "vanilla SaveGame.Load failed: " + runtimeLoadError);

        if (actualState == null)
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadValidationFailed, WorldSaveErrorCode.PostLoadIdentityUnavailable,
                "the host did not provide a post-load world identity");

        if (!actualState.Identity.Equals(plan.Identity))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadMismatch, WorldSaveErrorCode.PostLoadIdentityMismatch,
                "live save identity differs from the captured vanilla snapshot");

        if (!actualState.Metadata.MatchesRestoredWorld(plan.Metadata))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadWorldStateMismatch, WorldSaveErrorCode.PostLoadWorldStateMismatch,
                "live day/season/year differs from the captured vanilla snapshot");

        if (!ValidateLocationManifest(actualState.Locations, out string locationMessage))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadLocationMismatch, WorldSaveErrorCode.PostLoadLocationManifestMismatch,
                "post-load location/map manifest is invalid: " + locationMessage);
        if (!LocationManifestsEqual(plan.Locations, actualState.Locations))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadLocationMismatch, WorldSaveErrorCode.PostLoadLocationManifestMismatch,
                "location identity, runtime type, or map asset path changed after vanilla load");

        // Compare the actual live world after vanilla load, not only identity/date/map metadata.
        // Each direct serialized field is hashed independently; field ordering is irrelevant,
        // while repeated entries within a field retain their original order.
        var semanticMismatches = new List<string>();
        string saveGameError;
        string farmerError;
        // Game version labels are provenance, not world state. Ignore only these fields
        // when the runtime version itself changed; all other serialized values remain strict.
        IReadOnlyCollection<string> ignoredProvenanceFields =
            string.Equals(plan.Metadata.CaptureGameVersion, actualState.Metadata.CaptureGameVersion, StringComparison.Ordinal)
                ? Array.Empty<string>()
                : new[] { "gameVersion", "gameVersionLabel" };
        semanticMismatches.AddRange(FindSemanticMismatches(
            plan.SaveGameXmlUnsafe, actualState.SaveGameXmlUnsafe, WorldSaveContract.SaveGameRoot,
            ignoredProvenanceFields, out saveGameError));
        semanticMismatches.AddRange(FindSemanticMismatches(
            plan.FarmerXmlUnsafe, actualState.FarmerXmlUnsafe, WorldSaveContract.FarmerRoot,
            ignoredProvenanceFields, out farmerError));
        if (semanticMismatches.Count > 0)
        {
            var details = new List<string>();
            if (!string.IsNullOrWhiteSpace(saveGameError))
                details.Add(saveGameError);
            if (!string.IsNullOrWhiteSpace(farmerError))
                details.Add(farmerError);
            string detail = details.Count == 0 ? string.Empty : " (" + string.Join("; ", details) + ")";
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadSemanticMismatch,
                WorldSaveErrorCode.PostLoadSemanticMismatch,
                "live SaveGame/Farmer serialized values differ from the captured snapshot: "
                + string.Join(", ", semanticMismatches.Take(24)) + detail);
        }

        int incompleteTextureComparisons = CountIncompleteTextureComparisons(plan.Locations, actualState.Locations);
        string textureMessage = incompleteTextureComparisons == 0
            ? string.Empty
            : "texture metadata comparison was incomplete for " + incompleteTextureComparisons.ToString(CultureInfo.InvariantCulture)
                + " loaded map(s); no assets were loaded and no GPU pixel readback was performed";
        return new WorldSaveRestoreResult(WorldSaveRestoreStatus.Restored, WorldSaveErrorCode.None, textureMessage);
    }

    private static bool ValidateLocationManifest(IReadOnlyList<WorldSaveLocationDescriptor> locations, out string message)
    {
        message = string.Empty;
        if (locations == null || locations.Count == 0)
        {
            message = "vanilla location/map manifest is empty";
            return false;
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (WorldSaveLocationDescriptor? location in locations)
        {
            if (location == null || !location.IsValid)
            {
                message = "location manifest contains an empty name, runtime type, or map path";
                return false;
            }
            if (!names.Add(location.Name))
            {
                message = "location manifest contains duplicate location identity '" + location.Name + "'";
                return false;
            }
        }
        return true;
    }

    private static bool LocationManifestsEqual(IReadOnlyList<WorldSaveLocationDescriptor> expected, IReadOnlyList<WorldSaveLocationDescriptor> actual)
    {
        if (expected.Count != actual.Count)
            return false;
        var actualByName = new Dictionary<string, WorldSaveLocationDescriptor>(StringComparer.Ordinal);
        foreach (WorldSaveLocationDescriptor location in actual)
            actualByName[location.Name] = location;
        foreach (WorldSaveLocationDescriptor location in expected)
        {
            if (!actualByName.TryGetValue(location.Name, out WorldSaveLocationDescriptor? other)
                || !string.Equals(location.RuntimeType, other.RuntimeType, StringComparison.Ordinal)
                || !string.Equals(location.MapPath, other.MapPath, StringComparison.Ordinal))
                return false;

            // An unloaded map has no captured content fingerprint. It may be loaded by the
            // normal game startup after restore; that is not evidence of a world mismatch.
            // Conversely, a map fingerprinted at capture must still be available and match.
            if (location.MapLoaded
                && (!other.MapLoaded
                    || !string.Equals(location.LoadedMapPath, other.LoadedMapPath, StringComparison.Ordinal)
                    || !WorldSaveMapFingerprintCodec.Matches(location.MapFingerprint, other.MapFingerprint)))
                return false;
        }
        return true;
    }

    private static int CountIncompleteTextureComparisons(
        IReadOnlyList<WorldSaveLocationDescriptor> expected, IReadOnlyList<WorldSaveLocationDescriptor> actual)
    {
        var actualByName = new Dictionary<string, WorldSaveLocationDescriptor>(StringComparer.Ordinal);
        foreach (WorldSaveLocationDescriptor location in actual)
            actualByName[location.Name] = location;

        int incomplete = 0;
        foreach (WorldSaveLocationDescriptor location in expected)
        {
            if (!location.MapLoaded || !actualByName.TryGetValue(location.Name, out WorldSaveLocationDescriptor? other)
                || !other.MapLoaded)
                continue;
            if (!WorldSaveMapFingerprintCodec.TryParse(location.MapFingerprint, out WorldSaveMapFingerprintParts left)
                || !WorldSaveMapFingerprintCodec.TryParse(other.MapFingerprint, out WorldSaveMapFingerprintParts right)
                || !left.IsComposite || !right.IsComposite || !left.TextureComplete || !right.TextureComplete)
                incomplete++;
        }
        return incomplete;
    }

    private static IReadOnlyList<string> FindSemanticMismatches(
        byte[] expectedXml, byte[] actualXml, string expectedRoot,
        IReadOnlyCollection<string> ignoredFields, out string error)
    {
        error = string.Empty;
        if (!TryGetXmlFieldHashes(expectedXml, expectedRoot, out Dictionary<string, string> expected, out string expectedError))
        {
            error = "captured " + expectedRoot + " semantic payload is invalid: " + expectedError;
            return new[] { expectedRoot + ".<captured-xml-invalid>" };
        }
        if (!TryGetXmlFieldHashes(actualXml, expectedRoot, out Dictionary<string, string> actual, out string actualError))
        {
            error = "post-load " + expectedRoot + " semantic payload is invalid: " + actualError;
            return new[] { expectedRoot + ".<post-load-xml-invalid>" };
        }

        var keys = new HashSet<string>(expected.Keys, StringComparer.Ordinal);
        keys.UnionWith(actual.Keys);
        var mismatches = new List<string>();
        foreach (string key in keys.OrderBy(value => value, StringComparer.Ordinal))
        {
            string field = key == "$root" ? "<root>" : key.Substring(key.IndexOf('}') + 1);
            if (ignoredFields.Contains(field))
                continue;
            if (!expected.TryGetValue(key, out string? expectedHash)
                || !actual.TryGetValue(key, out string? actualHash)
                || !FixedTimeEquals(expectedHash, actualHash))
                mismatches.Add(expectedRoot + "." + field);
        }
        return mismatches;
    }

    private static bool TryGetXmlFieldHashes(byte[] bytes, string expectedRoot,
        out Dictionary<string, string> hashes, out string message)
    {
        hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        message = string.Empty;
        if (bytes == null || bytes.Length == 0)
        {
            message = "payload is empty";
            return false;
        }

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = false,
                CloseInput = true,
                MaxCharactersInDocument = bytes.LongLength,
            };
            using var stream = new MemoryStream(bytes, writable: false);
            using XmlReader reader = XmlReader.Create(stream, settings);
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element
                || !string.Equals(reader.LocalName, expectedRoot, StringComparison.Ordinal))
                throw new InvalidDataException("expected root '" + expectedRoot + "'");

            string rootDescriptor = "{" + reader.NamespaceURI + "}" + reader.LocalName;
            var rootAttributes = new List<string>();
            if (reader.HasAttributes)
            {
                while (reader.MoveToNextAttribute())
                    rootAttributes.Add("{" + reader.NamespaceURI + "}" + reader.LocalName + "=" + reader.Value);
                reader.MoveToElement();
            }
            rootAttributes.Sort(StringComparer.Ordinal);
            hashes["$root"] = Sha256(Encoding.UTF8.GetBytes(rootDescriptor + "|" + string.Join("|", rootAttributes)));

            if (reader.IsEmptyElement)
            {
                reader.Read();
            }
            else
            {
                reader.ReadStartElement();
                var grouped = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == 0))
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.Depth == 1)
                    {
                        string key = "{" + reader.NamespaceURI + "}" + reader.LocalName;
                        string digest = HashCurrentElement(reader);
                        if (!grouped.TryGetValue(key, out List<string>? values))
                        {
                            values = new List<string>();
                            grouped.Add(key, values);
                        }
                        values.Add(digest);
                        continue;
                    }

                    if (reader.NodeType == XmlNodeType.Text && reader.Depth == 1
                        && !string.IsNullOrWhiteSpace(reader.Value))
                        throw new InvalidDataException("unexpected text outside a serialized field");

                    if (!reader.Read())
                        break;
                }

                if (reader.NodeType != XmlNodeType.EndElement || reader.Depth != 0)
                    throw new InvalidDataException("root element was not closed correctly");
                reader.ReadEndElement();

                foreach (var pair in grouped.OrderBy(value => value.Key, StringComparer.Ordinal))
                {
                    var combined = new StringBuilder();
                    combined.Append(pair.Value.Count).Append('|');
                    foreach (string digest in pair.Value)
                        combined.Append(digest.Length).Append(':').Append(digest).Append('|');
                    hashes[pair.Key] = Sha256(Encoding.UTF8.GetBytes(combined.ToString()));
                }
            }

            if (reader.NodeType != XmlNodeType.None
                && reader.NodeType != XmlNodeType.Whitespace
                && reader.NodeType != XmlNodeType.SignificantWhitespace
                && reader.NodeType != XmlNodeType.Comment
                && reader.NodeType != XmlNodeType.ProcessingInstruction)
                throw new InvalidDataException("unexpected content after the root element");
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Whitespace
                    && reader.NodeType != XmlNodeType.SignificantWhitespace
                    && reader.NodeType != XmlNodeType.Comment
                    && reader.NodeType != XmlNodeType.ProcessingInstruction)
                    throw new InvalidDataException("unexpected content after the root element");
            }
            return true;
        }
        catch (Exception ex)
        {
            hashes.Clear();
            message = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    private static string HashCurrentElement(XmlReader reader)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new IncrementalHashWriteStream(hash);
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            OmitXmlDeclaration = true,
            ConformanceLevel = ConformanceLevel.Fragment,
            CloseOutput = false,
            Indent = false,
            NewLineHandling = NewLineHandling.None,
        };
        using (XmlWriter writer = XmlWriter.Create(stream, settings))
        {
            // WriteNode consumes the current element and leaves the reader at its next sibling.
            writer.WriteNode(reader, defattr: false);
            writer.Flush();
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private sealed class IncrementalHashWriteStream : Stream
    {
        private readonly IncrementalHash hash;

        public IncrementalHashWriteStream(IncrementalHash hash) =>
            this.hash = hash ?? throw new ArgumentNullException(nameof(hash));

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(Span<byte> buffer) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => this.hash.AppendData(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => this.hash.AppendData(buffer);

        public override void WriteByte(byte value)
        {
            Span<byte> one = stackalloc byte[1];
            one[0] = value;
            this.hash.AppendData(one);
        }
    }

    private static WorldSaveErrorCode ValidateXml(byte[] bytes, string expectedRoot,
        WorldSaveErrorCode emptyCode, WorldSaveErrorCode invalidCode, WorldSaveErrorCode wrongRootCode, out string message)
    {
        message = string.Empty;
        if (bytes == null || bytes.Length == 0)
        {
            message = expectedRoot + " XML payload is empty";
            return emptyCode;
        }

        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                IgnoreWhitespace = false,
                CloseInput = true,
                MaxCharactersInDocument = bytes.LongLength,
            };
            using var stream = new MemoryStream(bytes, writable: false);
            using XmlReader reader = XmlReader.Create(stream, settings);
            string root = string.Empty;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && root.Length == 0)
                    root = reader.Name;
            }
            if (root.Length == 0)
            {
                message = expectedRoot + " XML document has no root element";
                return invalidCode;
            }
            if (!string.Equals(root, expectedRoot, StringComparison.Ordinal))
            {
                message = "expected XML root '" + expectedRoot + "', found '" + root + "'";
                return wrongRootCode;
            }
            return WorldSaveErrorCode.None;
        }
        catch (Exception ex)
        {
            message = expectedRoot + " XML validation failed: " + ex.GetType().Name + ": " + ex.Message;
            return invalidCode;
        }
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static bool FixedTimeEquals(string left, string right)
    {
        if (left.Length != right.Length)
            return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(left), Encoding.ASCII.GetBytes(right));
    }
}
