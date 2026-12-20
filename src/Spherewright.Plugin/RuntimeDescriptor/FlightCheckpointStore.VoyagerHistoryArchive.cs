using System.ComponentModel;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Plugin.Security;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.RuntimeDescriptor;

internal sealed partial class FlightCheckpointStore
{
    private const int MaximumVoyagerHistoryArchiveFileBytes = 65536;
    private const int MaximumVoyagerHistoryArchiveManifestBytes = 8192;
    private const string VoyagerHistoryArchiveDirectoryName = "voyager-history";
    private const string VoyagerHistoryArchiveJourneyFileName = "journey.json";
    private const string VoyagerHistoryArchiveCheckpointFileName = "retired-checkpoint.json";
    private const string VoyagerHistoryArchiveManifestFileName = "manifest.json";

    internal bool TryArchivePriorVersionVoyagerHistoryForNewFlight(out string rejection)
    {
        rejection = string.Empty;
        if (!_voyagerJourneyHistoricalReadOnly) return true;

        try
        {
            if (_voyagerJourney is null || !IsCompletedTrialHistoryCandidate(_voyagerJourney))
                throw new InvalidDataException("The completed history is not the exact trial source record.");

            var journeyBytes = ReadBoundedVoyagerEvidenceFile(VoyagerJourneyPath,
                MaximumVoyagerHistoryArchiveFileBytes, "Journey record");
            var durableJourney = DeserializeVoyagerEvidence<VoyagerJourneyRecord>(journeyBytes);
            if (durableJourney is null
                || PluginJson.Serialize(durableJourney) != PluginJson.Serialize(_voyagerJourney))
                throw new InvalidDataException("The durable completed journey changed before archival.");

            if (TryReadCurrentVerifiedVoyagerHistoryArchive(out _))
            {
                return true;
            }

            // Once the main checkpoint slot has advanced, only a complete archive
            // can prove the old witness. Never reconstruct it from a new ticket.
            if (_currentTicket is not null)
                throw new InvalidDataException("The checkpoint slot advanced before a complete historical archive was available.");
            if (Directory.Exists(_ticketPath) || !File.Exists(_ticketPath))
                throw new InvalidDataException("The exact retired source checkpoint is no longer present for archival.");

            var checkpointBytes = ReadBoundedVoyagerEvidenceFile(_ticketPath,
                MaximumVoyagerHistoryArchiveFileBytes, "Checkpoint record");
            var sourceTicket = DeserializeVoyagerEvidence<FlightCheckpointTicket>(checkpointBytes);
            if (sourceTicket is null || !IsExactCompletedTrialHistoryWitness(durableJourney, sourceTicket))
                throw new InvalidDataException("The current checkpoint is not the exact retired history witness.");

            CreateOrCompleteVoyagerHistoryArchive(durableJourney, journeyBytes, checkpointBytes);
            if (!TryReadCurrentVerifiedVoyagerHistoryArchive(out _))
                throw new InvalidDataException("The durable historical archive did not verify after creation.");

            return true;
        }
        catch (Exception exception) when (IsVoyagerArchiveFailure(exception))
        {
            rejection = "The exact completed prior-version Voyager history could not be safely preserved ("
                + exception.GetType().Name + ").";
            _logger.LogWarning(rejection);
            return false;
        }
    }

    private bool IsReadOnlyCompletedTrialHistory(VoyagerJourneyRecord? record, byte[] journeyBytes)
    {
        if (!IsCompletedTrialHistoryCandidate(record) || record is null) return false;

        if (File.Exists(_ticketPath))
        {
            if (_currentTicket is not null)
            {
                return TryReadVerifiedVoyagerHistoryArchive(record, journeyBytes, out _)
                    && CurrentCheckpointStillMatchesDisk();
            }

            // A file that is present but cannot be read as the exact retired
            // source is unknown evidence. An archive never hides it.
            var checkpointBytes = ReadBoundedVoyagerEvidenceFile(_ticketPath,
                MaximumVoyagerHistoryArchiveFileBytes, "Checkpoint record");
            var sourceTicket = DeserializeVoyagerEvidence<FlightCheckpointTicket>(checkpointBytes);
            return IsExactCompletedTrialHistoryWitness(record, sourceTicket);
        }

        if (Directory.Exists(_ticketPath)) return false;
        return TryReadVerifiedVoyagerHistoryArchive(record, journeyBytes, out _);
    }

    private bool IsCompletedTrialHistoryCandidate(VoyagerJourneyRecord? record) =>
        ValidVoyagerJourneyStructure(record)
        && record is not null
        && record.Phase == "completed"
        && record.ReturnLeg
        && record.RemotePlanetId.HasValue
        && record.GameVersion == OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion
        && _gameVersion == OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion
        && Admission.IsTrial
        && OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(record.GameVersion, _gameVersion);

    private bool IsExactCompletedTrialHistoryWitness(VoyagerJourneyRecord record, FlightCheckpointTicket? ticket) =>
        IsCompletedTrialHistoryCandidate(record)
        && IsStructurallyValid(ticket, record.GameVersion)
        && ticket is not null
        && ticket.LifecycleState == FlightCheckpointLifecycleStates.Retired
        && ticket.NativeLaunchArmed
        && !ticket.ReloadPending
        && !ticket.RecoveryRequiredAtGameTick.HasValue
        && Guid.TryParse(record.ActiveCheckpointId, out _)
        && Guid.TryParse(record.ActiveActionId, out _)
        && Guid.TryParse(record.LastAccountedFlightActionId, out _)
        && Guid.TryParse(ticket.CheckpointId, out _)
        && Guid.TryParse(ticket.LastAttemptActionId, out _)
        && ticket.VoyagerJourneyId == record.JourneyId
        && ticket.CheckpointId == record.ActiveCheckpointId
        && ticket.LastAttemptActionId == record.ActiveActionId
        && record.LastAccountedFlightActionId == record.ActiveActionId
        && ticket.SavedGameTick <= ticket.SuccessfulFlightAtGameTick
        && ticket.SuccessfulFlightAtGameTick == record.LastLandedGameTick
        && ticket.RetiredAtGameTick == record.CompletedSaveGameTick
        && ticket.OwnedSaveName == record.OwnedSaveName
        && ticket.OriginPlanetId == record.RemotePlanetId.GetValueOrDefault()
        && ticket.DestinationPlanetId == record.HomePlanetId
        && ticket.OriginStarId == record.DestinationStarId
        && ticket.DestinationStarId == record.HomeStarId;

    private bool CanReplaceArchivedTrialHistoryCheckpoint(FlightCheckpointTicket ticket, out string rejection)
    {
        rejection = "The completed prior-version Voyager history and its retired checkpoint witness must be archived before a new checkpoint can replace them.";
        if (_voyagerJourney is null || !IsCompletedTrialHistoryCandidate(_voyagerJourney)
            || !IsUnstartedCheckpointDraft(ticket)
            || ticket.GameVersion != OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion
            || ticket.OwnedSaveName != _voyagerJourney.OwnedSaveName
            || ticket.VoyagerJourneyId == _voyagerJourney.JourneyId
            || !CanSafelyReplaceCurrentCheckpoint())
            return false;

        try
        {
            if (!TryReadCurrentVerifiedVoyagerHistoryArchive(out _)) return false;
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (IsVoyagerArchiveFailure(exception))
        {
            rejection = "The immutable completed Voyager history archive could not be verified ("
                + exception.GetType().Name + ").";
            return false;
        }
    }

    private bool CanReplaceArchivedTrialHistory(VoyagerJourneyRecord next, out string rejection)
    {
        rejection = "A new Voyager journey must use a separate unstarted checkpoint and its current planned budget.";
        if (_voyagerJourney is null
            || next.JourneyId == _voyagerJourney.JourneyId
            || next.GameVersion != OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion
            || next.Phase != "outbound"
            || next.ReturnLeg
            || next.SpentGameTicks != 0
            || !Guid.TryParse(next.JourneyId, out _)
            || !Guid.TryParse(next.ActiveActionId, out _)
            || !Guid.TryParse(next.ActiveCheckpointId, out _)
            || next.OwnedSaveName != _voyagerJourney.OwnedSaveName
            || _currentTicket is null
            || !IsUnstartedCheckpoint(_currentTicket)
            || !CheckpointBindsNewVoyagerJourney(_currentTicket, next))
            return false;

        try
        {
            if (!TryReadCurrentVerifiedVoyagerHistoryArchive(out _))
            {
                rejection = "The immutable completed Voyager history archive no longer matches its original journey and retired witness.";
                return false;
            }

            var durableCurrentTicket = ReadFromDisk();
            if (durableCurrentTicket is null
                || PluginJson.Serialize(durableCurrentTicket) != PluginJson.Serialize(_currentTicket))
            {
                rejection = "The new checkpoint changed before the separate Voyager journey was persisted.";
                return false;
            }

            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (IsVoyagerArchiveFailure(exception))
        {
            rejection = "The immutable completed Voyager history archive could not be verified ("
                + exception.GetType().Name + ").";
            return false;
        }
    }

    private bool TryReadCurrentVerifiedVoyagerHistoryArchive(out byte[] checkpointBytes)
    {
        checkpointBytes = Array.Empty<byte>();
        if (_voyagerJourney is null || !IsCompletedTrialHistoryCandidate(_voyagerJourney)) return false;
        var journeyBytes = ReadBoundedVoyagerEvidenceFile(VoyagerJourneyPath,
            MaximumVoyagerHistoryArchiveFileBytes, "Journey record");
        var durableJourney = DeserializeVoyagerEvidence<VoyagerJourneyRecord>(journeyBytes);
        if (durableJourney is null
            || PluginJson.Serialize(durableJourney) != PluginJson.Serialize(_voyagerJourney)
            || !TryReadVerifiedVoyagerHistoryArchive(durableJourney, journeyBytes, out checkpointBytes))
            return false;
        if (_currentTicket is not null)
        {
            var durableCurrentTicket = ReadFromDisk();
            if (durableCurrentTicket is null
                || PluginJson.Serialize(durableCurrentTicket) != PluginJson.Serialize(_currentTicket)) return false;
        }
        else if (File.Exists(_ticketPath))
        {
            var mainCheckpointBytes = ReadBoundedVoyagerEvidenceFile(_ticketPath,
                MaximumVoyagerHistoryArchiveFileBytes, "Checkpoint record");
            if (!mainCheckpointBytes.SequenceEqual(checkpointBytes)) return false;
        }
        else if (_currentTicket is null && Directory.Exists(_ticketPath)) return false;
        return true;
    }

    private bool CurrentCheckpointStillMatchesDisk()
    {
        if (_currentTicket is null) return false;
        var durableCurrentTicket = ReadFromDisk();
        return durableCurrentTicket is not null
            && PluginJson.Serialize(durableCurrentTicket) == PluginJson.Serialize(_currentTicket);
    }

    private bool CheckpointBindsNewVoyagerJourney(FlightCheckpointTicket ticket, VoyagerJourneyRecord journey) =>
        ticket.GameVersion == journey.GameVersion
        && ticket.OwnedSaveName == journey.OwnedSaveName
        && ticket.VoyagerJourneyId == journey.JourneyId
        && ticket.CheckpointId == journey.ActiveCheckpointId
        && ticket.OriginPlanetId == journey.HomePlanetId
        && ticket.OriginStarId == journey.HomeStarId
        && ticket.DestinationStarId == journey.DestinationStarId;

    private bool IsUnstartedCheckpoint(FlightCheckpointTicket? ticket) =>
        IsStructurallyValid(ticket)
        && ticket is not null
        && !ticket.ReloadPending
        && !ticket.NativeLaunchArmed
        && string.IsNullOrEmpty(ticket.ReloadActionId)
        && string.IsNullOrEmpty(ticket.LastAttemptActionId)
        && !ticket.LastAttemptStartedAtGameTick.HasValue
        && !ticket.RecoveryRequiredAtGameTick.HasValue
        && !ticket.SuccessfulFlightAtGameTick.HasValue
        && !ticket.RetiredAtGameTick.HasValue
        && (string.IsNullOrEmpty(ticket.LifecycleState)
            || ticket.LifecycleState == FlightCheckpointLifecycleStates.Active);

    private bool IsUnstartedCheckpointDraft(FlightCheckpointTicket? ticket) =>
        ticket is not null
        && ticket.Version == TicketVersion
        && ticket.GameVersion == _gameVersion
        && !ticket.ReloadPending
        && !ticket.NativeLaunchArmed
        && string.IsNullOrEmpty(ticket.ReloadActionId)
        && string.IsNullOrEmpty(ticket.LastAttemptActionId)
        && !ticket.LastAttemptStartedAtGameTick.HasValue
        && !ticket.RecoveryRequiredAtGameTick.HasValue
        && !ticket.SuccessfulFlightAtGameTick.HasValue
        && !ticket.RetiredAtGameTick.HasValue
        && (string.IsNullOrEmpty(ticket.LifecycleState)
            || ticket.LifecycleState == FlightCheckpointLifecycleStates.Active);

    private bool CanSafelyReplaceCurrentCheckpoint()
    {
        var ticket = _currentTicket;
        if (ticket is null) return true;
        if (!IsStructurallyValid(ticket) || ticket.ReloadPending) return false;
        if (ticket.LifecycleState == FlightCheckpointLifecycleStates.Retired)
            return ticket.SuccessfulFlightAtGameTick.HasValue
                && ticket.RetiredAtGameTick.HasValue
                && ticket.RetiredAtGameTick.Value >= ticket.SuccessfulFlightAtGameTick.Value
                && !ticket.RecoveryRequiredAtGameTick.HasValue;
        if (ticket.LifecycleState == FlightCheckpointLifecycleStates.Recovered)
            return Guid.TryParse(ticket.ReloadActionId, out _)
                && !ticket.RecoveryRequiredAtGameTick.HasValue;
        return IsUnstartedCheckpoint(ticket);
    }

    private bool TryReadVerifiedVoyagerHistoryArchive(VoyagerJourneyRecord record, byte[] journeyBytes,
        out byte[] checkpointBytes)
    {
        checkpointBytes = Array.Empty<byte>();
        if (!IsCompletedTrialHistoryCandidate(record) || journeyBytes.Length > MaximumVoyagerHistoryArchiveFileBytes)
            return false;

        var directory = VoyagerHistoryArchiveDirectory(journeyBytes);
        if (!Directory.Exists(directory)) return false;
        var handoffDirectory = Path.GetDirectoryName(_ticketPath)!;
        var archiveRoot = VoyagerHistoryArchiveRoot();
        if ((File.GetAttributes(handoffDirectory) & FileAttributes.ReparsePoint) != 0
            || !Directory.Exists(archiveRoot)
            || (File.GetAttributes(archiveRoot) & FileAttributes.ReparsePoint) != 0)
            return false;
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) return false;
        if (!HasExactVoyagerHistoryArchiveEntries(directory, allowPartial: false)) return false;

        var archivedJourney = ReadBoundedVoyagerEvidenceFile(
            Path.Combine(directory, VoyagerHistoryArchiveJourneyFileName), MaximumVoyagerHistoryArchiveFileBytes,
            "Archived journey record");
        var archivedCheckpoint = ReadBoundedVoyagerEvidenceFile(
            Path.Combine(directory, VoyagerHistoryArchiveCheckpointFileName), MaximumVoyagerHistoryArchiveFileBytes,
            "Archived checkpoint record");
        var manifestBytes = ReadBoundedVoyagerEvidenceFile(
            Path.Combine(directory, VoyagerHistoryArchiveManifestFileName), MaximumVoyagerHistoryArchiveManifestBytes,
            "Voyager history archive manifest");
        if (!archivedJourney.SequenceEqual(journeyBytes)) return false;

        var manifestJson = Encoding.UTF8.GetString(manifestBytes);
        VoyagerHistoryArchiveManifest? manifest;
        try { manifest = PluginJson.Deserialize<VoyagerHistoryArchiveManifest>(manifestJson); }
        catch (Newtonsoft.Json.JsonException) { return false; }
        if (manifest is null || PluginJson.Serialize(manifest) != manifestJson
            || manifest.Version != 1
            || manifest.SourceGameVersion != OwnedWorldVersionCompatibilityPolicy.CurrentNativeVersion
            || manifest.TargetGameVersion != OwnedWorldVersionCompatibilityPolicy.TrialTargetVersion
            || manifest.JourneyLength != archivedJourney.LongLength
            || manifest.CheckpointLength != archivedCheckpoint.LongLength
            || manifest.JourneySha256 != Sha256Hex(archivedJourney)
            || manifest.CheckpointSha256 != Sha256Hex(archivedCheckpoint))
            return false;

        var archivedRecord = DeserializeVoyagerEvidence<VoyagerJourneyRecord>(archivedJourney);
        var archivedTicket = DeserializeVoyagerEvidence<FlightCheckpointTicket>(archivedCheckpoint);
        if (archivedRecord is null
            || PluginJson.Serialize(archivedRecord) != PluginJson.Serialize(record)
            || !IsExactCompletedTrialHistoryWitness(archivedRecord, archivedTicket))
            return false;

        checkpointBytes = archivedCheckpoint;
        return true;
    }

    private void CreateOrCompleteVoyagerHistoryArchive(VoyagerJourneyRecord record, byte[] journeyBytes,
        byte[] checkpointBytes)
    {
        var directory = VoyagerHistoryArchiveDirectory(journeyBytes);
        if (File.Exists(directory)) throw new InvalidDataException("The historical archive path is a file.");
        var archiveRoot = VoyagerHistoryArchiveRoot();
        if (Directory.Exists(archiveRoot) && (File.GetAttributes(archiveRoot) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The historical archive root is a reparse point.");
        if (File.Exists(archiveRoot)) throw new InvalidDataException("The historical archive root is a file.");
        var handoffDirectory = Path.GetDirectoryName(_ticketPath)!;
        if ((File.GetAttributes(handoffDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The protected handoff directory is a reparse point.");
        WindowsCurrentUserSecurity.EnsureSecureDirectory(directory);
        if ((File.GetAttributes(archiveRoot) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The historical archive root is a reparse point.");
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("The historical archive directory is a reparse point.");
        if (!HasExactVoyagerHistoryArchiveEntries(directory, allowPartial: true))
            throw new InvalidDataException("The historical archive contains an unexpected entry.");

        WriteOrVerifyVoyagerArchiveFile(Path.Combine(directory, VoyagerHistoryArchiveJourneyFileName), journeyBytes);
        WriteOrVerifyVoyagerArchiveFile(Path.Combine(directory, VoyagerHistoryArchiveCheckpointFileName), checkpointBytes);

        var manifest = new VoyagerHistoryArchiveManifest
        {
            Version = 1,
            SourceGameVersion = record.GameVersion,
            TargetGameVersion = _gameVersion,
            JourneyLength = journeyBytes.LongLength,
            JourneySha256 = Sha256Hex(journeyBytes),
            CheckpointLength = checkpointBytes.LongLength,
            CheckpointSha256 = Sha256Hex(checkpointBytes),
        };
        var manifestBytes = new UTF8Encoding(false).GetBytes(PluginJson.Serialize(manifest));
        WriteOrVerifyVoyagerArchiveFile(Path.Combine(directory, VoyagerHistoryArchiveManifestFileName), manifestBytes,
            MaximumVoyagerHistoryArchiveManifestBytes);
        if (!HasExactVoyagerHistoryArchiveEntries(directory, allowPartial: false))
            throw new InvalidDataException("The completed historical archive has unexpected contents.");
    }

    private void WriteOrVerifyVoyagerArchiveFile(string path, byte[] expected, int maximumBytes = MaximumVoyagerHistoryArchiveFileBytes)
    {
        if (File.Exists(path))
        {
            var actual = ReadBoundedVoyagerEvidenceFile(path, maximumBytes, "Historical archive file");
            if (!actual.SequenceEqual(expected))
                throw new InvalidDataException("An existing historical archive file does not match its source evidence.");
            return;
        }
        if (Directory.Exists(path)) throw new InvalidDataException("A historical archive file path is a directory.");
        WindowsCurrentUserSecurity.WriteSecureNewFile(path, expected);
    }

    private string VoyagerHistoryArchiveDirectory(byte[] journeyBytes) => Path.Combine(
        VoyagerHistoryArchiveRoot(),
        "completed-" + Sha256Hex(journeyBytes));

    private string VoyagerHistoryArchiveRoot() =>
        Path.Combine(Path.GetDirectoryName(_ticketPath)!, VoyagerHistoryArchiveDirectoryName);

    private static bool HasExactVoyagerHistoryArchiveEntries(string directory, bool allowPartial)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            VoyagerHistoryArchiveJourneyFileName,
            VoyagerHistoryArchiveCheckpointFileName,
            VoyagerHistoryArchiveManifestFileName,
        };
        var observed = Directory.GetFileSystemEntries(directory);
        if (observed.Length > allowed.Count || (!allowPartial && observed.Length != allowed.Count)) return false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in observed)
        {
            var name = Path.GetFileName(entry);
            if (!allowed.Contains(name) || !seen.Add(name)
                || (File.GetAttributes(entry) & FileAttributes.ReparsePoint) != 0)
                return false;
        }
        return allowPartial || seen.Count == allowed.Count;
    }

    private static byte[] ReadBoundedVoyagerEvidenceFile(string path, int maximumBytes, string label)
    {
        if (Directory.Exists(path) || !File.Exists(path)) throw new FileNotFoundException(label + " is unavailable.");
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException(label + " is a reparse point.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length < 1 || stream.Length > maximumBytes)
            throw new InvalidDataException(label + " exceeds its finite bound.");
        var bytes = new byte[checked((int)stream.Length)];
        var offset = 0;
        while (offset < bytes.Length)
        {
            var read = stream.Read(bytes, offset, bytes.Length - offset);
            if (read <= 0) throw new EndOfStreamException(label + " is truncated.");
            offset += read;
        }
        if (stream.ReadByte() != -1) throw new InvalidDataException(label + " changed while reading.");
        return bytes;
    }

    private static T? DeserializeVoyagerEvidence<T>(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        return PluginJson.Deserialize<T>(reader.ReadToEnd());
    }

    private static string Sha256Hex(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty);
    }

    private static bool IsVoyagerArchiveFailure(Exception exception) =>
        exception is IOException
        || exception is InvalidDataException
        || exception is UnauthorizedAccessException
        || exception is ArgumentException
        || exception is SecurityException
        || exception is Win32Exception
        || exception is CryptographicException
        || exception is Newtonsoft.Json.JsonException;

    private sealed class VoyagerHistoryArchiveManifest
    {
        public int Version { get; set; }
        public string SourceGameVersion { get; set; } = string.Empty;
        public string TargetGameVersion { get; set; } = string.Empty;
        public long JourneyLength { get; set; }
        public string JourneySha256 { get; set; } = string.Empty;
        public long CheckpointLength { get; set; }
        public string CheckpointSha256 { get; set; } = string.Empty;
    }
}
