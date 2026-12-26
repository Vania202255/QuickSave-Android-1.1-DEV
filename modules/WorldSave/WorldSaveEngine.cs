using System;
using System.IO;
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
        if (!raw.CoverageComplete)
        {
            string detail = string.Join("; ", raw.UnsupportedFindings);
            return WorldSaveCaptureResult.Failed(WorldSaveErrorCode.IncompleteCoverage,
                detail.Length == 0 ? "vanilla save graph coverage is incomplete" : "vanilla save graph coverage is incomplete: " + detail);
        }

        byte[] saveGameXml = raw.SaveGameXml;
        byte[] farmerXml = raw.FarmerXml;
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

        var document = new WorldSaveDocument(WorldSaveContract.CurrentVersion, raw.Identity, raw.Metadata,
            saveGameXml, farmerXml, Sha256(saveGameXml), Sha256(farmerXml));
        return WorldSaveCaptureResult.Succeeded(document);
    }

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

        byte[] saveGameXml = document.SaveGameXml;
        byte[] farmerXml = document.FarmerXml;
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
    /// Runs only after preflight. Runtime adapters are called synchronously by their host;
    /// this method does not schedule SMAPI events or create/replace files.
    /// </summary>
    public WorldSaveRestoreResult Restore(WorldSaveDocument document, WorldSaveIdentity expectedIdentity, IWorldSaveRestoreTarget target)
    {
        if (target == null)
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PreflightRejected, WorldSaveErrorCode.AdapterFailure, "restore target is null");

        WorldSavePreflightResult preflight = this.PrepareRestore(document, expectedIdentity);
        if (!preflight.Success || preflight.Plan == null)
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PreflightRejected, preflight.ErrorCode, preflight.Message);

        try
        {
            target.Load(preflight.Plan);
        }
        catch (Exception ex)
        {
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.LoadFailed, WorldSaveErrorCode.RuntimeLoadFailed,
                "vanilla restore adapter failed: " + ex.GetType().Name + ": " + ex.Message);
        }

        WorldSaveRuntimeState actual;
        try
        {
            actual = target.ReadCurrentState();
        }
        catch (Exception ex)
        {
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadValidationFailed, WorldSaveErrorCode.PostLoadIdentityUnavailable,
                "could not read state after vanilla load: " + ex.GetType().Name + ": " + ex.Message);
        }

        if (actual == null || actual.Identity == null || !actual.Identity.Equals(expectedIdentity))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadMismatch, WorldSaveErrorCode.PostLoadIdentityMismatch,
                "live save identity differs from the captured vanilla snapshot");
        if (!actual.Metadata.MatchesRestoredWorld(document.Metadata))
            return new WorldSaveRestoreResult(WorldSaveRestoreStatus.PostLoadWorldStateMismatch, WorldSaveErrorCode.PostLoadWorldStateMismatch,
                "live day/season/year differs from the captured vanilla snapshot");

        return new WorldSaveRestoreResult(WorldSaveRestoreStatus.Restored, WorldSaveErrorCode.None, string.Empty);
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
                IgnoreWhitespace = true,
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
