using System.Security.Cryptography;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.RuntimeDescriptor;

internal sealed partial class FlightCheckpointStore
{
    internal bool TryCaptureClosedHomeSaveContinuation(
        OwnedWorldResumeTicket openedTicket,
        OwnedWorldResumeTicket originalHealthyTicket,
        string ancestryFingerprint,
        OwnedSaveRecoveryLease lastExit,
        OwnedSaveRecoveryLease primary,
        long expectedLastExitGameTick,
        out ClosedHomeSaveContinuationProof? proof,
        out string rejection)
    {
        proof = null;
        rejection = "closed_home_save_lineage_unproved";
        try
        {
            var journey = VoyagerJourney;
            var checkpoint = _currentTicket ?? ReadFromDisk();
            if (journey is null || checkpoint is null || _voyagerJourneyHardReadError
                || VoyagerJourneyLoadError is not null || !ValidVoyagerJourney(journey)
                || PluginJson.Serialize(ReadVoyagerRecord()) != PluginJson.Serialize(journey)
                || PluginJson.Serialize(ReadFromDisk()) != PluginJson.Serialize(checkpoint)
                || !TryValidateSuccessfulVoyagerHomeLanding(journey, out var landingCheckpoint, out _, allowCompletedJourney: true)
                || landingCheckpoint is null
                || PluginJson.Serialize(landingCheckpoint) != PluginJson.Serialize(checkpoint))
                return false;

            var continuation = journey.OriginalReturnContinuation;
            var journal = openedTicket.GameplayJournalCheckpoint;
            if (journey.Phase != "completed" || !journey.ReturnLeg || journey.ReturnOnlyTask is not null
                || journey.SpentGameTicksIsConservative || journey.LastLandedGameTick is not { } landedTick
                || journey.CompletedSaveGameTick is not { } completedSaveTick
                || !Guid.TryParse(journey.CompletedSaveActionId, out _)
                || !Guid.TryParse(journey.CompletedSaveSessionId, out _)
                || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(journey.CompletedSaveFingerprint)
                || continuation is not { State: "completed_health" }
                || !Guid.TryParse(continuation.ActionId, out _) || !Guid.TryParse(continuation.SessionId, out _)
                || !Guid.TryParse(continuation.OriginalFlightActionId, out _)
                || !Guid.TryParse(journey.ActiveActionId, out _)
                || openedTicket.SavedWorldOpenOnly != true || openedTicket.ObservedProgressGameTickFloor is { } floor
                    && floor < openedTicket.MinimumGameTick
                || openedTicket.CompletedHomeSaveContinuation is not null
                || openedTicket.ClosedHomeSaveContinuation is not null
                || !Guid.TryParse(openedTicket.QuarantineActionId, out _)
                || openedTicket.ExpectedPlanetId != journey.HomePlanetId
                || openedTicket.OwnedSaveName != journey.OwnedSaveName
                || openedTicket.GameVersion != journey.GameVersion
                || journal is not { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
                || journal.JournalId != GameplayJournalIdentity.HashOwnedSaveIdentity(journey.OwnedSaveName)
                || journal.JournalId != continuation.JournalId
                || continuation.JournalMinimumDurableThroughSequence > journal.MinimumDurableThroughSequence
                || originalHealthyTicket.SavedWorldOpenOnly == true
                || originalHealthyTicket.ObservedProgressGameTickFloor.HasValue
                || !string.IsNullOrWhiteSpace(originalHealthyTicket.QuarantineActionId)
                || originalHealthyTicket.CompletedHomeSaveContinuation is not null
                || originalHealthyTicket.ClosedHomeSaveContinuation is not null
                || originalHealthyTicket.GameVersion != journey.GameVersion
                || originalHealthyTicket.OwnedSaveName != journey.OwnedSaveName
                || originalHealthyTicket.ExpectedPlanetId != journey.HomePlanetId
                || originalHealthyTicket.GameplayJournalCheckpoint is not { } originalJournal
                || !SameClosedGameplayJournal(journal, originalJournal)
                || openedTicket.MinimumGameTick > expectedLastExitGameTick
                || openedTicket.ObservedProgressGameTickFloor is { } progressFloor && progressFloor > expectedLastExitGameTick
                || originalHealthyTicket.MinimumGameTick > primary.Prefix.GameTick
                || completedSaveTick < landedTick || completedSaveTick > originalHealthyTicket.MinimumGameTick
                || checkpoint.LifecycleState != FlightCheckpointLifecycleStates.Retired
                || checkpoint.ReloadPending || !checkpoint.NativeLaunchArmed
                || checkpoint.VoyagerJourneyId != journey.JourneyId
                || checkpoint.OwnedSaveName != journey.OwnedSaveName
                || checkpoint.GameVersion != journey.GameVersion
                || checkpoint.LastAttemptActionId != journey.ActiveActionId
                || checkpoint.LastAttemptActionId != journey.LastAccountedFlightActionId
                || checkpoint.CheckpointId != journey.ActiveCheckpointId
                || checkpoint.CheckpointId != continuation.CheckpointId
                || checkpoint.CheckpointFileFingerprint != continuation.CheckpointFingerprint
                || checkpoint.SuccessfulFlightAtGameTick != landedTick
                || checkpoint.OriginPlanetId != journey.RemotePlanetId
                || checkpoint.DestinationPlanetId != journey.HomePlanetId
                || checkpoint.OriginStarId != journey.DestinationStarId
                || checkpoint.DestinationStarId != journey.HomeStarId
                || checkpoint.RetiredAtGameTick is not { } retiredAt || retiredAt < completedSaveTick
                || lastExit.Prefix.GameTick != expectedLastExitGameTick
                || primary.Prefix.GameTick > expectedLastExitGameTick
                || expectedLastExitGameTick < primary.Prefix.GameTick
                || !lastExit.Prefix.MatchesExpectedIdentity || !primary.Prefix.MatchesExpectedIdentity
                || !lastExit.Prefix.Peaceful || !primary.Prefix.Peaceful
                || lastExit.Prefix.GameVersion != journey.GameVersion || primary.Prefix.GameVersion != journey.GameVersion
                || !lastExit.HasSameNativeWorldIdentity(primary)
                || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(ancestryFingerprint))
                return false;

            var checkpointPath = GameSave.SavePath(checkpoint.CheckpointSaveName);
            var journeyPath = VoyagerJourneyPath;
            if ((File.GetAttributes(checkpointPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(journeyPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            using var checkpointLease = OwnedSaveRecoveryLease.Open(checkpointPath, journey.OwnedSaveName, Admission);
            if (!checkpointLease.Prefix.MatchesExpectedIdentity || !checkpointLease.Prefix.Peaceful
                || checkpointLease.Prefix.GameVersion != journey.GameVersion
                || checkpointLease.Prefix.GameTick != checkpoint.SavedGameTick
                || checkpointLease.Fingerprint != checkpoint.CheckpointFileFingerprint
                || !lastExit.HasSameNativeWorldIdentity(checkpointLease))
                return false;

            proof = new ClosedHomeSaveContinuationProof
            {
                JourneyId = journey.JourneyId,
                ReturnActionId = journey.ActiveActionId,
                OriginalFailedActionId = continuation.OriginalFlightActionId,
                NativeContinuationActionId = continuation.ActionId,
                CompletedSaveActionId = journey.CompletedSaveActionId!,
                CompletedSaveGameTick = completedSaveTick,
                CompletedSaveFingerprint = journey.CompletedSaveFingerprint!,
                PriorOpenActionId = openedTicket.QuarantineActionId,
                CheckpointId = checkpoint.CheckpointId,
                CheckpointFingerprint = checkpoint.CheckpointFileFingerprint,
                CheckpointGameTick = checkpoint.SavedGameTick,
                NativeHealthVerifiedGameTick = continuation.NativeHealthVerifiedAtGameTick!.Value,
                LastAttemptStartedGameTick = checkpoint.LastAttemptStartedAtGameTick!.Value,
                SuccessfulFlightGameTick = checkpoint.SuccessfulFlightAtGameTick!.Value,
                LastLandedGameTick = landedTick,
                HomePlanetId = journey.HomePlanetId,
                OriginalTicketMinimumGameTick = originalHealthyTicket.MinimumGameTick,
                OriginalTicketFingerprint = CanonicalStateHash.Combine("closed-home-save-original-ticket-v1",
                    PluginJson.Serialize(originalHealthyTicket)),
                AncestryFingerprint = ancestryFingerprint,
                JourneyFingerprint = CanonicalStateHash.Combine("closed-home-save-journey-v1", PluginJson.Serialize(journey)),
                CheckpointRecordFingerprint = CanonicalStateHash.Combine("closed-home-save-checkpoint-v1", PluginJson.Serialize(checkpoint)),
                CurrentPrimaryGameTick = primary.Prefix.GameTick,
                CurrentPrimaryFileFingerprint = primary.Fingerprint,
                SourceGameTick = lastExit.Prefix.GameTick,
                SourceFileFingerprint = lastExit.Fingerprint,
                SourceContentFingerprint = lastExit.ContentFingerprint,
                JournalId = journal.JournalId,
                JournalMinimumDurableThroughSequence = journal.MinimumDurableThroughSequence,
                PlanDigest = CanonicalStateHash.Combine("closed-home-save-capture-v1", ancestryFingerprint,
                    PluginJson.Serialize(journey), PluginJson.Serialize(checkpoint),
                    lastExit.Fingerprint, lastExit.ContentFingerprint, primary.Fingerprint, primary.Prefix.GameTick),
            };
            if (!proof.IsValid)
            {
                proof = null;
                return false;
            }
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException
            || exception is InvalidDataException || exception is Newtonsoft.Json.JsonException
            || exception is CryptographicException)
        {
            rejection = "closed_home_save_files_unproved:" + exception.GetType().Name;
            return false;
        }
    }

    private static bool SameClosedGameplayJournal(OwnedWorldGameplayJournalCheckpoint? first,
        OwnedWorldGameplayJournalCheckpoint? second) => first is { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
        && second is { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
        && string.Equals(PluginJson.Serialize(first), PluginJson.Serialize(second), StringComparison.Ordinal);

    internal bool TryRevalidateClosedHomeSaveOpenProof(OwnedWorldResumeTicket openTicket, out string rejection)
    {
        rejection = "closed_home_save_open_proof_changed";
        var proof = openTicket.ClosedHomeSaveContinuation;
        try
        {
            if (openTicket.SavedWorldOpenOnly != true || proof is not { IsValid: true }
                || openTicket.QuarantineActionId != proof.OpenActionId
                || openTicket.SourceSessionId != proof.OpenedSessionId
                || openTicket.ExpectedPlanetId != proof.HomePlanetId
                || openTicket.MinimumGameTick != proof.SourceGameTick
                || openTicket.GameVersion != _gameVersion
                || openTicket.IssuedAtUtc > DateTimeOffset.UtcNow || openTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
                || openTicket.GameplayJournalCheckpoint is not { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion } journal
                || journal.JournalId != proof.JournalId
                || journal.MinimumDurableThroughSequence != proof.JournalMinimumDurableThroughSequence
                || !TryValidateClosedHomeJourneyProof(proof, out _))
                return false;

            var journey = VoyagerJourney!;
            var checkpoint = _currentTicket ?? ReadFromDisk();
            if (checkpoint is null) return false;
            var lastExitPath = GameSave.SavePath(GameSave.LastExit);
            var primaryPath = GameSave.SavePath(openTicket.OwnedSaveName);
            var checkpointPath = GameSave.SavePath(checkpoint.CheckpointSaveName);
            if ((File.GetAttributes(lastExitPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(primaryPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(checkpointPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            using var lastExit = OwnedSaveRecoveryLease.Open(lastExitPath, openTicket.OwnedSaveName, Admission);
            using var primary = OwnedSaveRecoveryLease.Open(primaryPath, openTicket.OwnedSaveName, Admission);
            using var checkpointLease = OwnedSaveRecoveryLease.Open(checkpointPath, openTicket.OwnedSaveName, Admission);
            if (!lastExit.Prefix.MatchesExpectedIdentity || !primary.Prefix.MatchesExpectedIdentity
                || !checkpointLease.Prefix.MatchesExpectedIdentity || !lastExit.Prefix.Peaceful
                || !primary.Prefix.Peaceful || !checkpointLease.Prefix.Peaceful
                || lastExit.Prefix.GameVersion != _gameVersion || primary.Prefix.GameVersion != _gameVersion
                || checkpointLease.Prefix.GameVersion != _gameVersion
                || lastExit.Prefix.GameTick != proof.SourceGameTick
                || lastExit.Fingerprint != proof.SourceFileFingerprint
                || lastExit.ContentFingerprint != proof.SourceContentFingerprint
                || primary.Prefix.GameTick != proof.CurrentPrimaryGameTick
                || primary.Fingerprint != proof.CurrentPrimaryFileFingerprint
                || checkpointLease.Prefix.GameTick != proof.CheckpointGameTick
                || checkpointLease.Fingerprint != proof.CheckpointFingerprint
                || !lastExit.HasSameNativeWorldIdentity(primary)
                || !lastExit.HasSameNativeWorldIdentity(checkpointLease))
                return false;

            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException
            || exception is InvalidDataException || exception is Newtonsoft.Json.JsonException
            || exception is CryptographicException)
        {
            rejection = "closed_home_save_open_files_unproved:" + exception.GetType().Name;
            return false;
        }
    }

    internal bool TryValidateClosedHomeJourneyProof(ClosedHomeSaveContinuationProof proof, out string rejection)
    {
        rejection = "closed_home_save_journey_or_checkpoint_changed";
        try
        {
            var journey = VoyagerJourney;
            if (proof is not { IsValid: true } || journey is not { Phase: "completed" }
                || _voyagerJourneyHardReadError || VoyagerJourneyLoadError is not null || !ValidVoyagerJourney(journey)
                || !TryValidateSuccessfulVoyagerHomeLanding(journey, out var checkpoint, out _, allowCompletedJourney: true)
                || checkpoint is null
                || PluginJson.Serialize(ReadVoyagerRecord()) != PluginJson.Serialize(journey)
                || PluginJson.Serialize(ReadFromDisk()) != PluginJson.Serialize(checkpoint)
                || CanonicalStateHash.Combine("closed-home-save-journey-v1", PluginJson.Serialize(journey)) != proof.JourneyFingerprint
                || CanonicalStateHash.Combine("closed-home-save-checkpoint-v1", PluginJson.Serialize(checkpoint)) != proof.CheckpointRecordFingerprint
                || journey.JourneyId != proof.JourneyId
                || journey.CompletedSaveActionId != proof.CompletedSaveActionId
                || journey.CompletedSaveGameTick != proof.CompletedSaveGameTick
                || journey.CompletedSaveFingerprint != proof.CompletedSaveFingerprint
                || journey.LastLandedGameTick != proof.LastLandedGameTick
                || journey.ActiveActionId != proof.ReturnActionId
                || journey.LastAccountedFlightActionId != proof.ReturnActionId
                || journey.OriginalReturnContinuation is not { State: "completed_health" } continuation
                || continuation.OriginalFlightActionId != proof.OriginalFailedActionId
                || continuation.ActionId != proof.NativeContinuationActionId
                || continuation.NativeHealthVerifiedAtGameTick != proof.NativeHealthVerifiedGameTick
                || checkpoint.CheckpointId != proof.CheckpointId
                || checkpoint.CheckpointFileFingerprint != proof.CheckpointFingerprint
                || checkpoint.SavedGameTick != proof.CheckpointGameTick
                || checkpoint.LastAttemptStartedAtGameTick != proof.LastAttemptStartedGameTick
                || checkpoint.SuccessfulFlightAtGameTick != proof.SuccessfulFlightGameTick
                || journey.HomePlanetId != proof.HomePlanetId)
                return false;

            var checkpointPath = GameSave.SavePath(checkpoint.CheckpointSaveName);
            if ((File.GetAttributes(checkpointPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(VoyagerJourneyPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            using var checkpointLease = OwnedSaveRecoveryLease.Open(checkpointPath, journey.OwnedSaveName, Admission);
            if (!checkpointLease.Prefix.MatchesExpectedIdentity || !checkpointLease.Prefix.Peaceful
                || checkpointLease.Prefix.GameVersion != journey.GameVersion
                || checkpointLease.Prefix.GameTick != checkpoint.SavedGameTick
                || checkpointLease.Fingerprint != checkpoint.CheckpointFileFingerprint)
                return false;

            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException
            || exception is InvalidDataException || exception is Newtonsoft.Json.JsonException
            || exception is CryptographicException)
        {
            rejection = "closed_home_save_journey_or_checkpoint_unavailable:" + exception.GetType().Name;
            return false;
        }
    }
}
