using System.Security.Cryptography;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Players;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.RuntimeDescriptor;

internal sealed partial class FlightCheckpointStore
{
    internal bool TryValidateSuccessfulVoyagerHomeLanding(
        VoyagerJourneyRecord expectedJourney,
        out FlightCheckpointTicket? checkpoint,
        out string rejection,
        bool allowCompletedJourney = false)
    {
        checkpoint = null;
        rejection = "completed_home_return_checkpoint_unproved";
        try
        {
            var journey = VoyagerJourney;
            var candidate = _currentTicket ?? ReadFromDisk();
            if (journey is null || candidate is null || _voyagerJourneyHardReadError
                || VoyagerJourneyLoadError is not null || !ValidVoyagerJourney(journey)
                || PluginJson.Serialize(journey) != PluginJson.Serialize(expectedJourney)
                || PluginJson.Serialize(ReadVoyagerRecord()) != PluginJson.Serialize(journey)
                || PluginJson.Serialize(ReadFromDisk()) != PluginJson.Serialize(candidate))
                return false;

            var continuation = journey.OriginalReturnContinuation;
            if ((journey.Phase != "home_awaiting_save" && !(allowCompletedJourney && journey.Phase == "completed"))
                || !journey.ReturnLeg || journey.ReturnOnlyTask is not null
                || journey.SpentGameTicksIsConservative || journey.LastLandedGameTick is not { } landedTick
                || journey.Phase == "home_awaiting_save" && !string.IsNullOrWhiteSpace(journey.CompletedSaveActionId)
                || continuation is not { State: "completed_health" }
                || !Guid.TryParse(continuation.ActionId, out _) || !Guid.TryParse(continuation.SessionId, out _)
                || !Guid.TryParse(continuation.OriginalFlightActionId, out _)
                || continuation.OriginalFlightActionId == journey.ActiveActionId
                || continuation.ActionId != candidate.ReloadActionId
                || continuation.ActionId == journey.ActiveActionId
                || continuation.ActionId == continuation.OriginalFlightActionId
                || continuation.SessionId == candidate.SourceSessionId
                || continuation.NativeHealthVerifiedAtGameTick is not { } healthTick
                || candidate.LastAttemptStartedAtGameTick is not { } returnStartedTick
                || healthTick > returnStartedTick || returnStartedTick > landedTick
                || !IsStructurallyValid(candidate) || candidate.LifecycleState is not
                    (FlightCheckpointLifecycleStates.FlightSucceeded or FlightCheckpointLifecycleStates.Retired)
                || candidate.ReloadPending || !candidate.NativeLaunchArmed
                || candidate.VoyagerJourneyId != journey.JourneyId || candidate.OwnedSaveName != journey.OwnedSaveName
                || candidate.GameVersion != journey.GameVersion || candidate.LastAttemptActionId != journey.ActiveActionId
                || candidate.LastAttemptActionId != journey.LastAccountedFlightActionId
                || candidate.CheckpointId != journey.ActiveCheckpointId
                || candidate.CheckpointId != continuation.CheckpointId
                || candidate.CheckpointFileFingerprint != continuation.CheckpointFingerprint
                || candidate.SuccessfulFlightAtGameTick != landedTick
                || candidate.OriginPlanetId != journey.RemotePlanetId || candidate.DestinationPlanetId != journey.HomePlanetId
                || candidate.OriginStarId != journey.DestinationStarId || candidate.DestinationStarId != journey.HomeStarId
                || candidate.LifecycleState == FlightCheckpointLifecycleStates.Retired
                    && (candidate.RetiredAtGameTick is not { } retiredAt || retiredAt < landedTick))
                return false;

            var checkpointPath = GameSave.SavePath(candidate.CheckpointSaveName);
            if ((File.GetAttributes(checkpointPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(_ticketPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(VoyagerJourneyPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            using var checkpointLease = OwnedSaveRecoveryLease.Open(checkpointPath, journey.OwnedSaveName, Admission);
            if (!checkpointLease.Prefix.MatchesExpectedIdentity || !checkpointLease.Prefix.Peaceful
                || checkpointLease.Prefix.GameVersion != journey.GameVersion
                || checkpointLease.Prefix.GameTick != candidate.SavedGameTick
                || checkpointLease.Fingerprint != candidate.CheckpointFileFingerprint)
                return false;
            checkpoint = candidate;
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException
            || exception is InvalidDataException || exception is Newtonsoft.Json.JsonException
            || exception is CryptographicException)
        {
            rejection = "completed_home_return_checkpoint_files_unproved:" + exception.GetType().Name;
            return false;
        }
    }

    internal bool TryRevalidateCompletedHomeSaveOpenProof(
        OwnedWorldResumeTicket openTicket,
        out string rejection)
    {
        rejection = "completed_home_save_open_proof_changed";
        var proof = openTicket.CompletedHomeSaveContinuation;
        try
        {
            if (openTicket.SavedWorldOpenOnly != true || proof is null || !proof.IsValid
                || openTicket.QuarantineActionId != proof.OpenActionId
                || openTicket.SourceSessionId != proof.OpenedSessionId
                || openTicket.ExpectedPlanetId != proof.HomePlanetId
                || openTicket.MinimumGameTick != proof.SourceGameTick
                || openTicket.GameVersion != _gameVersion
                || openTicket.IssuedAtUtc > DateTimeOffset.UtcNow || openTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
                || openTicket.GameplayJournalCheckpoint is not { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion } journal
                || journal.JournalId != proof.JournalId
                || journal.MinimumDurableThroughSequence != proof.JournalMinimumDurableThroughSequence
                || VoyagerJourney is not { } journey
                || !TryValidateSuccessfulVoyagerHomeLanding(journey, out var checkpoint, out _)
                || checkpoint is null
                || journey.JourneyId != proof.JourneyId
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
                || journey.LastLandedGameTick != proof.LastLandedGameTick
                || journey.HomePlanetId != proof.HomePlanetId)
                return false;

            var lastExitPath = GameSave.SavePath(GameSave.LastExit);
            var primaryPath = GameSave.SavePath(openTicket.OwnedSaveName);
            if ((File.GetAttributes(lastExitPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(primaryPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            using var lastExit = OwnedSaveRecoveryLease.Open(lastExitPath, openTicket.OwnedSaveName, Admission);
            using var primary = OwnedSaveRecoveryLease.Open(primaryPath, openTicket.OwnedSaveName, Admission);
            using var checkpointLease = OwnedSaveRecoveryLease.Open(
                GameSave.SavePath(checkpoint.CheckpointSaveName), openTicket.OwnedSaveName, Admission);
            if (!lastExit.Prefix.MatchesExpectedIdentity || !primary.Prefix.MatchesExpectedIdentity
                || !checkpointLease.Prefix.MatchesExpectedIdentity
                || !lastExit.Prefix.Peaceful || !primary.Prefix.Peaceful
                || !checkpointLease.Prefix.Peaceful
                || lastExit.Prefix.GameVersion != _gameVersion || primary.Prefix.GameVersion != _gameVersion
                || checkpointLease.Prefix.GameVersion != _gameVersion
                || checkpointLease.Prefix.GameTick != checkpoint.SavedGameTick
                || checkpointLease.Fingerprint != checkpoint.CheckpointFileFingerprint
                || lastExit.Prefix.GameTick != proof.SourceGameTick
                || lastExit.Fingerprint != proof.SourceFileFingerprint
                || lastExit.ContentFingerprint != proof.SourceContentFingerprint
                || primary.Prefix.GameTick > lastExit.Prefix.GameTick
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
            rejection = "completed_home_save_open_files_unproved:" + exception.GetType().Name;
            return false;
        }
    }

    internal bool TryCaptureCompletedHomeSaveContinuation(
        OwnedWorldResumeTicket resumeTicket,
        OwnedSaveRecoveryLease lastExit,
        OwnedSaveRecoveryLease primary,
        long expectedLastExitGameTick,
        out CompletedHomeSaveContinuationProof? proof,
        out string rejection)
        => TryCaptureCompletedHomeSaveContinuation(resumeTicket, lastExit, primary, expectedLastExitGameTick,
            consumedSavedDataIdentity: false, out proof, out rejection);

    internal bool TryCaptureCompletedHomeSaveContinuation(
        OwnedWorldResumeTicket resumeTicket,
        OwnedSaveRecoveryLease lastExit,
        OwnedSaveRecoveryLease primary,
        long expectedLastExitGameTick,
        bool consumedSavedDataIdentity,
        out CompletedHomeSaveContinuationProof? proof,
        out string rejection)
    {
        proof = null;
        rejection = "completed_home_save_lineage_unproved";
        try
        {
            var journey = VoyagerJourney;
            var checkpoint = _currentTicket ?? ReadFromDisk();
            if (journey is null || checkpoint is null || _voyagerJourneyHardReadError
                || VoyagerJourneyLoadError is not null || !ValidVoyagerJourney(journey)
                || PluginJson.Serialize(ReadVoyagerRecord()) != PluginJson.Serialize(journey)
                || PluginJson.Serialize(ReadFromDisk()) != PluginJson.Serialize(checkpoint))
                return false;

            if ((consumedSavedDataIdentity
                    ? resumeTicket.SavedWorldOpenOnly != true
                        || resumeTicket.MinimumGameTick != expectedLastExitGameTick
                        || resumeTicket.ObservedProgressGameTickFloor != expectedLastExitGameTick
                    : resumeTicket.SavedWorldOpenOnly == true || resumeTicket.ObservedProgressGameTickFloor.HasValue)
                || resumeTicket.GameVersion != journey.GameVersion
                || resumeTicket.OwnedSaveName != journey.OwnedSaveName
                || resumeTicket.GameplayJournalCheckpoint is not { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion } journal
                || journal.JournalId != GameplayJournalIdentity.HashOwnedSaveIdentity(journey.OwnedSaveName)
                || string.IsNullOrWhiteSpace(journal.JournalId) || journal.MinimumDurableThroughSequence < 0)
                return false;

            var continuation = journey.OriginalReturnContinuation;
            if (journey.Phase != "home_awaiting_save" || !journey.ReturnLeg || journey.ReturnOnlyTask is not null
                || journey.SpentGameTicksIsConservative || journey.LastLandedGameTick is not { } landedTick
                || !string.IsNullOrWhiteSpace(journey.CompletedSaveActionId)
                || continuation is not { State: "completed_health" }
                || !Guid.TryParse(continuation.ActionId, out _) || continuation.SessionId is null
                || !Guid.TryParse(continuation.SessionId, out _)
                || !Guid.TryParse(continuation.OriginalFlightActionId, out _)
                || !Guid.TryParse(journey.ActiveActionId, out _)
                || continuation.OriginalFlightActionId == journey.ActiveActionId
                || continuation.ActionId == journey.ActiveActionId
                || continuation.ActionId == continuation.OriginalFlightActionId
                || resumeTicket.QuarantineActionId != continuation.OriginalFlightActionId
                || continuation.NativeHealthVerifiedAtGameTick is not { } nativeHealthyTick
                || checkpoint.LastAttemptStartedAtGameTick is not { } returnStartedTick
                || nativeHealthyTick > returnStartedTick || returnStartedTick > landedTick
                || checkpoint.Version != TicketVersion || checkpoint.LifecycleState is not
                    (FlightCheckpointLifecycleStates.FlightSucceeded or FlightCheckpointLifecycleStates.Retired)
                || checkpoint.ReloadPending || !checkpoint.NativeLaunchArmed
                || checkpoint.VoyagerJourneyId != journey.JourneyId || checkpoint.OwnedSaveName != journey.OwnedSaveName
                || checkpoint.GameVersion != journey.GameVersion || checkpoint.LastAttemptActionId != journey.ActiveActionId
                || checkpoint.LastAttemptActionId != journey.LastAccountedFlightActionId
                || checkpoint.ReloadActionId != continuation.ActionId
                || checkpoint.SourceSessionId == continuation.SessionId
                || checkpoint.CheckpointId != journey.ActiveCheckpointId
                || checkpoint.CheckpointFileFingerprint != continuation.CheckpointFingerprint
                || checkpoint.CheckpointId != continuation.CheckpointId
                || checkpoint.SuccessfulFlightAtGameTick != landedTick
                || checkpoint.OriginPlanetId != journey.RemotePlanetId || checkpoint.DestinationPlanetId != journey.HomePlanetId
                || checkpoint.OriginStarId != journey.DestinationStarId || checkpoint.DestinationStarId != journey.HomeStarId
                || checkpoint.LifecycleState == FlightCheckpointLifecycleStates.Retired
                    && (checkpoint.RetiredAtGameTick is not { } retiredAt || retiredAt < landedTick)
                || continuation.JournalId != journal.JournalId
                || continuation.JournalMinimumDurableThroughSequence != journal.MinimumDurableThroughSequence)
                return false;

            if (lastExit.Prefix.GameTick != expectedLastExitGameTick
                || expectedLastExitGameTick < landedTick || expectedLastExitGameTick < resumeTicket.MinimumGameTick
                || resumeTicket.ObservedProgressGameTickFloor is { } progressFloor && expectedLastExitGameTick < progressFloor
                || primary.Prefix.GameTick > expectedLastExitGameTick
                || !lastExit.Prefix.MatchesExpectedIdentity || !primary.Prefix.MatchesExpectedIdentity
                || !lastExit.Prefix.Peaceful || !primary.Prefix.Peaceful
                || lastExit.Prefix.GameVersion != journey.GameVersion || primary.Prefix.GameVersion != journey.GameVersion
                || !lastExit.HasSameNativeWorldIdentity(primary))
                return false;

            var checkpointPath = GameSave.SavePath(checkpoint.CheckpointSaveName);
            if ((File.GetAttributes(checkpointPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(_ticketPath) & FileAttributes.ReparsePoint) != 0
                || (File.GetAttributes(VoyagerJourneyPath) & FileAttributes.ReparsePoint) != 0)
                return false;
            using var checkpointLease = OwnedSaveRecoveryLease.Open(checkpointPath, journey.OwnedSaveName, Admission);
            if (!checkpointLease.Prefix.MatchesExpectedIdentity || !checkpointLease.Prefix.Peaceful
                || checkpointLease.Prefix.GameVersion != journey.GameVersion
                || checkpointLease.Prefix.GameTick != checkpoint.SavedGameTick
                || checkpointLease.Fingerprint != checkpoint.CheckpointFileFingerprint
                || !lastExit.HasSameNativeWorldIdentity(checkpointLease))
                return false;

            proof = new CompletedHomeSaveContinuationProof
            {
                JourneyId = journey.JourneyId,
                ReturnActionId = journey.ActiveActionId,
                OriginalFailedActionId = continuation.OriginalFlightActionId,
                NativeContinuationActionId = continuation.ActionId,
                CheckpointId = checkpoint.CheckpointId,
                CheckpointFingerprint = checkpoint.CheckpointFileFingerprint,
                CheckpointGameTick = checkpoint.SavedGameTick,
                NativeHealthVerifiedGameTick = nativeHealthyTick,
                LastAttemptStartedGameTick = returnStartedTick,
                SuccessfulFlightGameTick = checkpoint.SuccessfulFlightAtGameTick!.Value,
                LastLandedGameTick = landedTick,
                HomePlanetId = journey.HomePlanetId,
                SourceGameTick = expectedLastExitGameTick,
                SourceFileFingerprint = lastExit.Fingerprint,
                SourceContentFingerprint = lastExit.ContentFingerprint,
                JournalId = journal.JournalId,
                JournalMinimumDurableThroughSequence = journal.MinimumDurableThroughSequence,
            };
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is System.Security.SecurityException
            || exception is InvalidDataException || exception is Newtonsoft.Json.JsonException
            || exception is CryptographicException)
        {
            rejection = "completed_home_save_files_unproved:" + exception.GetType().Name;
            return false;
        }
    }

    // The exact LastExit is the Native load source. The pre-flight file is
    // retained only as the durable journey/checkpoint lineage witness.
    internal bool TryOpenOriginalReturnContinuationSource(
        OwnedWorldResumeTicketStore credentials,
        string expectedJourneyId,
        string expectedFlightActionId,
        string expectedCheckpointId,
        long? expectedCheckpointGameTick,
        string expectedCheckpointFileFingerprint,
        DateTimeOffset deadlineUtc,
        out VoyagerOriginalReturnContinuationSource? evidence,
        out NativeResumeFailureSnapshot? failure)
    {
        evidence = null;
        failure = null;
        var now = DateTimeOffset.UtcNow;
        var e = new NativeResumeDecisionEvidence("original_return_continuation_capture", null, now, true);
        e.NotReached("recovered_return_journey", "exact_checkpoint", "current_open_credential", "fixed_last_exit",
            "owned_primary", "current_journal", "finite_new_deadline", "native_load", "native501_return_handoff");
        OwnedSaveRecoveryLease? source = null, primary = null, checkpointFile = null;
        FileStream? journal = null;
        try
        {
            var journey = VoyagerJourney;
            var checkpoint = CurrentTicket;
            if (journey is null || checkpoint is null || _voyagerJourneyHardReadError
                || VoyagerJourneyLoadError is not null || !ValidVoyagerJourney(journey))
            { e.Require("recovered_return_journey", false); failure = e.Failure("original_return_journey_unproved"); return false; }

            var journeyJson = PluginJson.Serialize(journey);
            var checkpointJson = PluginJson.Serialize(checkpoint);
            if (PluginJson.Serialize(ReadVoyagerRecord()) != journeyJson
                || PluginJson.Serialize(ReadFromDisk()) != checkpointJson
                || !TryValidateCheckpointFile(checkpoint, out _))
            { e.Require("exact_checkpoint", false); failure = e.Failure("original_return_checkpoint_changed"); return false; }
            e.Require("exact_checkpoint", true);

            var callerLineageMatches = journey.JourneyId == expectedJourneyId
                && journey.ActiveActionId == expectedFlightActionId
                && checkpoint.CheckpointId == expectedCheckpointId
                && expectedCheckpointGameTick == checkpoint.SavedGameTick
                && checkpoint.CheckpointFileFingerprint == expectedCheckpointFileFingerprint;
            if (!e.Require("caller_expected_lineage", callerLineageMatches))
            { failure = e.Failure("original_return_expected_lineage_changed"); return false; }

            var resumeToken = credentials.CurrentResumeToken;
            if (string.IsNullOrWhiteSpace(resumeToken)
                || !credentials.TryGetSavedWorldOpenProvenance(resumeToken!, out var resumeTicket,
                    out var credentialFingerprint, out _) || resumeTicket is null)
            { e.Require("current_open_credential", false); failure = e.Failure("original_return_resume_credential_unproved"); return false; }
            e.Require("current_open_credential", true);

            var sourcePath = GameSave.SavePath(GameSave.LastExit);
            if (File.GetAttributes(sourcePath).HasFlag(FileAttributes.ReparsePoint)
                || File.GetAttributes(VoyagerJourneyPath).HasFlag(FileAttributes.ReparsePoint)
                || File.GetAttributes(_ticketPath).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Continuation evidence must be regular protected files.");

            source = OwnedSaveRecoveryLease.Open(sourcePath, journey.OwnedSaveName, Admission);
            primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(journey.OwnedSaveName), journey.OwnedSaveName, Admission);
            checkpointFile = OpenVerifiedCheckpointLease(checkpoint);
            journal = credentials.OpenReauthorizationJournalLease(resumeTicket, credentialFingerprint, savedWorldOpenOnly: true);
            e.Require("fixed_last_exit", true);
            e.Require("owned_primary", true);
            e.Require("current_journal", true);

            var journalCut = resumeTicket.GameplayJournalCheckpoint;
            var journeyTerms = journey.OwnedSaveName == checkpoint.OwnedSaveName
                && journey.GameVersion == checkpoint.GameVersion && checkpoint.GameVersion == Admission.GameVersion
                && checkpoint.VoyagerJourneyId == journey.JourneyId
                && journey.Phase == "remote_landed" && journey.ReturnLeg && journey.ReturnOnlyTask is null
                && !journey.SpentGameTicksIsConservative
                && journey.ActiveCheckpointId == checkpoint.CheckpointId
                && journey.ActiveActionId == checkpoint.LastAttemptActionId
                && journey.LastAccountedFlightActionId == checkpoint.LastAttemptActionId
                && Guid.TryParse(journey.ActiveActionId, out _)
                && journey.LastLandedGameTick == checkpoint.SavedGameTick
                && journey.LastAccountedGameTick >= checkpoint.SavedGameTick;
            var routeTerms = journey.RemotePlanetId == checkpoint.OriginPlanetId
                && checkpoint.OriginPlanetId != journey.HomePlanetId
                && checkpoint.DestinationPlanetId == journey.HomePlanetId
                && checkpoint.OriginStarId == journey.DestinationStarId
                && checkpoint.DestinationStarId == journey.HomeStarId;
            var checkpointTerms = checkpoint.LifecycleState == FlightCheckpointLifecycleStates.Recovered
                && !checkpoint.ReloadPending && checkpoint.NativeLaunchArmed
                && checkpoint.RecoveryRequiredAtGameTick.HasValue
                && checkpoint.LastAttemptStartedAtGameTick.HasValue
                && checkpoint.LastAttemptStartedAtGameTick >= checkpoint.SavedGameTick
                && checkpoint.RecoveryRequiredAtGameTick >= checkpoint.LastAttemptStartedAtGameTick
                && !checkpoint.SuccessfulFlightAtGameTick.HasValue
                && checkpointFile.Prefix.GameTick == checkpoint.SavedGameTick
                && checkpointFile.Fingerprint == checkpoint.CheckpointFileFingerprint;
            var credentialTerms = resumeTicket.SavedWorldOpenOnly != true
                && !resumeTicket.ObservedProgressGameTickFloor.HasValue
                && resumeTicket.ExpiresAtUtc > now
                && resumeTicket.OwnedSaveName == journey.OwnedSaveName
                && resumeTicket.GameVersion == journey.GameVersion
                && resumeTicket.SourceBridgeInstanceId == checkpoint.SourceBridgeInstanceId
                && Guid.TryParse(resumeTicket.SourceSessionId, out _)
                && !string.Equals(resumeTicket.SourceSessionId, checkpoint.SourceSessionId, StringComparison.Ordinal)
                && resumeTicket.ExpectedPlanetId == checkpoint.OriginPlanetId
                && resumeTicket.QuarantineActionId == checkpoint.LastAttemptActionId
                && resumeTicket.QuarantineActionId == journey.ActiveActionId
                && journalCut is { Version: OwnedWorldGameplayJournalCheckpoint.CurrentVersion }
                && !string.IsNullOrWhiteSpace(journalCut.JournalId)
                && journalCut.MinimumDurableThroughSequence >= 0;
            var nativeTerms = source.Prefix.MatchesExpectedIdentity && primary.Prefix.MatchesExpectedIdentity
                && checkpointFile.Prefix.MatchesExpectedIdentity
                && source.Prefix.Peaceful && primary.Prefix.Peaceful && checkpointFile.Prefix.Peaceful
                && !source.Prefix.Sandbox && !primary.Prefix.Sandbox && !checkpointFile.Prefix.Sandbox
                && source.Prefix.GameVersion == journey.GameVersion
                && primary.Prefix.GameVersion == journey.GameVersion
                && checkpointFile.Prefix.GameVersion == journey.GameVersion
                && source.HasSameNativeWorldIdentity(primary)
                && source.HasSameNativeWorldIdentity(checkpointFile);
            var tickTerms = source.Prefix.GameTick == resumeTicket.MinimumGameTick
                && source.Prefix.GameTick >= checkpoint.SavedGameTick
                && primary.Prefix.GameTick <= source.Prefix.GameTick;
            if (!e.Require("original_journey_checkpoint_action", journeyTerms)
                || !e.Require("original_return_route", routeTerms)
                || !e.Require("completed_failed_checkpoint", checkpointTerms)
                || !e.Require("ordinary_current_resume_journal", credentialTerms)
                || !e.Require("same_native_owned_world", nativeTerms)
                || !e.Require("fixed_last_exit_tick", tickTerms))
            { failure = e.Failure("original_return_lineage_unproved"); return false; }

            var windowFailure = VoyagerOriginalReturnContinuationPolicy.WindowFailure(
                journey.DeadlineUtc, deadlineUtc, now);
            if (windowFailure is not null)
            { e.Require("finite_new_deadline", false); failure = windowFailure; return false; }
            e.Require("finite_new_deadline", true);

            evidence = new VoyagerOriginalReturnContinuationSource(
                credentials, resumeToken!, resumeTicket, credentialFingerprint, journey, checkpoint,
                source, primary, checkpointFile, journal, deadlineUtc, now);
            source = primary = checkpointFile = null;
            journal = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
            || ex is System.Security.SecurityException || ex is Newtonsoft.Json.JsonException
            || ex is InvalidDataException || ex is CryptographicException)
        {
            e.Require("complete_file_capture", null);
            failure = e.Failure("original_return_continuation_files_unproved");
            failure.Observations["capture_exception_type"] = ex.GetType().Name;
            return false;
        }
        finally { source?.Dispose(); primary?.Dispose(); checkpointFile?.Dispose(); journal?.Dispose(); }
    }

    internal bool TryRegisterOriginalReturnContinuation(
        VoyagerOriginalReturnContinuationSource source,
        string actionId,
        bool explicitlyConfirmed,
        string confirmationDigest,
        string sourceEvidenceFingerprint,
        DateTimeOffset confirmedAtUtc,
        out string rejection)
    {
        rejection = "original_return_continuation_context_changed";
        var now = DateTimeOffset.UtcNow;
        if (source.IsDisposed || !explicitlyConfirmed || string.IsNullOrWhiteSpace(confirmationDigest)
            || sourceEvidenceFingerprint != source.Fingerprint
            || !Guid.TryParse(actionId, out _) || confirmedAtUtc == default || confirmedAtUtc.Offset != TimeSpan.Zero
            || confirmedAtUtc > now || now - confirmedAtUtc > TimeSpan.FromSeconds(2)
            || confirmedAtUtc >= source.DeadlineUtc
            || VoyagerJourney is not { } currentJourney || PluginJson.Serialize(currentJourney) != source.JourneyJson
            || CurrentTicket is not { } currentCheckpoint || PluginJson.Serialize(currentCheckpoint) != source.CheckpointJson
            || !source.Credentials.TryGetSavedWorldOpenProvenance(source.ResumeToken, out var currentResume,
                out var currentCredentialFingerprint, out _) || currentResume is null
            || currentCredentialFingerprint != source.CredentialFingerprint
            || PluginJson.Serialize(currentResume) != PluginJson.Serialize(source.ResumeTicket)) return false;

        var next = PluginJson.Deserialize<VoyagerJourneyRecord>(source.JourneyJson)!;
        if (next.OriginalReturnContinuation is not null || next.ReturnOnlyTask is not null
            || next.Phase != "remote_landed" || !next.ReturnLeg
            || next.SpentGameTicks != source.Journey.SpentGameTicks
            || next.LastAccountedGameTick != source.Journey.LastAccountedGameTick
            || next.LastAccountedFlightActionId != source.Journey.LastAccountedFlightActionId) return false;
        if (!TryOpenOriginalReturnContinuationSource(source.Credentials, source.Journey.JourneyId,
            source.Journey.ActiveActionId, source.Checkpoint.CheckpointId, source.Checkpoint.SavedGameTick,
            source.Checkpoint.CheckpointFileFingerprint, source.DeadlineUtc,
            out var rechecked, out _) || rechecked is null) return false;
        var stillExact = rechecked.Fingerprint == source.Fingerprint;
        rechecked.Dispose();
        if (!stillExact) return false;

        next.OriginalReturnContinuation = new VoyagerOriginalReturnContinuationRecord
        {
            Version = 1,
            State = "pending_native_load",
            ActionId = actionId,
            CheckpointId = source.Checkpoint.CheckpointId,
            CheckpointFingerprint = source.Checkpoint.CheckpointFileFingerprint,
            OriginalFlightActionId = source.Journey.ActiveActionId,
            ResumeSourceSessionId = source.ResumeTicket.SourceSessionId,
            ResumeCredentialFingerprint = source.CredentialFingerprint,
            SourceGameTick = source.SourceGameTick,
            SourceFingerprint = source.SourceFingerprint,
            SourceContentFingerprint = source.SourceContentFingerprint,
            JournalId = source.JournalCut.JournalId,
            JournalMinimumDurableThroughSequence = source.JournalCut.MinimumDurableThroughSequence,
            OriginalLastAccountedGameTick = source.Journey.LastAccountedGameTick,
            OriginalLastAccountedFlightActionId = source.Journey.LastAccountedFlightActionId,
            OriginalSpentGameTicks = source.Journey.SpentGameTicks,
            OriginalMaximumGameTicks = source.Journey.MaximumGameTicks,
            OriginalReturnReserveGameTicks = source.Journey.ReturnReserveGameTicks,
            OriginalDeadlineUtc = source.Journey.DeadlineUtc,
            DeadlineUtc = source.DeadlineUtc,
            PlanDigest = confirmationDigest,
            ConfirmedAtUtc = confirmedAtUtc,
        };
        return TryPersistVoyagerJourneyCore(next, out rejection, false, false, false, false,
            originalReturnContinuationProof: true);
    }

    internal bool TryCancelUndispatchedOriginalReturnContinuation(string actionId, string planDigest, out string rejection)
    {
        rejection = "original_return_continuation_rollback_unproved";
        var journey = VoyagerJourney;
        var run = journey?.OriginalReturnContinuation;
        if (journey is null || run is null || run.ActionId != actionId || run.PlanDigest != planDigest
            || run.State != "pending_native_load" || run.SessionId is not null || _currentTicket is null
            || _currentTicket.ReloadPending || _currentTicket.ReloadActionId == actionId) return false;
        var next = PluginJson.Deserialize<VoyagerJourneyRecord>(PluginJson.Serialize(journey))!;
        next.OriginalReturnContinuation = null;
        return TryPersistVoyagerJourneyCore(next, out rejection, false, false, false, false,
            originalReturnContinuationProof: true);
    }

    internal bool TryAdoptOriginalReturnContinuation(string actionId, string sessionId, long currentTick,
        string sourceKind, long sourceTick, string sourceFingerprint, string sourceContentFingerprint,
        out string rejection)
    {
        rejection = "original_return_continuation_session_unproved";
        var journey = VoyagerJourney;
        var run = journey?.OriginalReturnContinuation;
        var checkpoint = CurrentTicket;
        if (run is null || run.ActionId != actionId || run.State != "pending_native_load"
            || checkpoint is null || checkpoint.CheckpointId != run.CheckpointId || checkpoint.ReloadActionId != actionId
            || checkpoint.LifecycleState != FlightCheckpointLifecycleStates.Recovered || checkpoint.ReloadPending
            || sourceKind != "fixed_last_exit" || sourceTick != run.SourceGameTick || sourceFingerprint != run.SourceFingerprint
            || sourceContentFingerprint != run.SourceContentFingerprint
            || currentTick < sourceTick || currentTick - sourceTick > 3600
            || !Guid.TryParse(sessionId, out _) || run.ResumeSourceSessionId == sessionId
            || DateTimeOffset.UtcNow >= run.DeadlineUtc) return false;
        var next = PluginJson.Deserialize<VoyagerJourneyRecord>(PluginJson.Serialize(journey))!;
        next.OriginalReturnContinuation!.State = "adopted";
        next.OriginalReturnContinuation.SessionId = sessionId;
        next.OriginalReturnContinuation.AdoptedAtGameTick = currentTick;
        return TryPersistVoyagerJourneyCore(next, out rejection, false, false, false, false,
            originalReturnContinuationProof: true);
    }

    internal bool TryFinishOriginalReturnContinuation(string actionId, bool healthProved,
        NativeResumeFailureSnapshot? failure, long? currentTick, out string rejection)
    {
        rejection = "original_return_continuation_native_handoff_unproved";
        var journey = VoyagerJourney;
        var run = journey?.OriginalReturnContinuation;
        if (run is null || run.ActionId != actionId || run.State != "adopted"
            || (healthProved && (failure is not null || !currentTick.HasValue || currentTick < run.AdoptedAtGameTick))
            || (!healthProved && failure is null)) return false;
        var next = PluginJson.Deserialize<VoyagerJourneyRecord>(PluginJson.Serialize(journey))!;
        var updated = next.OriginalReturnContinuation!;
        updated.State = healthProved ? "completed_health" : "failed_health";
        updated.NativeHealthVerifiedAtGameTick = healthProved ? currentTick : null;
        updated.FirstFailure = failure?.Copy();
        return TryPersistVoyagerJourneyCore(next, out rejection, false, false, false, false,
            originalReturnContinuationProof: true);
    }
}

internal sealed class VoyagerOriginalReturnContinuationSource : IDisposable
{
    private OwnedSaveRecoveryLease? _source;
    private OwnedSaveRecoveryLease? _primary;
    private OwnedSaveRecoveryLease? _checkpoint;
    private FileStream? _journal;

    internal VoyagerOriginalReturnContinuationSource(OwnedWorldResumeTicketStore credentials, string resumeToken,
        OwnedWorldResumeTicket resumeTicket, string credentialFingerprint, VoyagerJourneyRecord journey,
        FlightCheckpointTicket checkpoint, OwnedSaveRecoveryLease source, OwnedSaveRecoveryLease primary,
        OwnedSaveRecoveryLease checkpointFile, FileStream journal, DateTimeOffset deadlineUtc, DateTimeOffset capturedAtUtc)
    {
        Credentials = credentials; ResumeToken = resumeToken;
        ResumeTicket = PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(resumeTicket))!;
        CredentialFingerprint = credentialFingerprint;
        JourneyJson = PluginJson.Serialize(journey); CheckpointJson = PluginJson.Serialize(checkpoint);
        Journey = PluginJson.Deserialize<VoyagerJourneyRecord>(JourneyJson)!;
        Checkpoint = PluginJson.Deserialize<FlightCheckpointTicket>(CheckpointJson)!;
        JournalCut = PluginJson.Deserialize<OwnedWorldGameplayJournalCheckpoint>(
            PluginJson.Serialize(resumeTicket.GameplayJournalCheckpoint))!;
        _source = source; _primary = primary; _checkpoint = checkpointFile; _journal = journal;
        SourceGameTick = source.Prefix.GameTick; SourceFingerprint = source.Fingerprint;
        SourceContentFingerprint = source.ContentFingerprint;
        DeadlineUtc = deadlineUtc; CapturedAtUtc = capturedAtUtc;
        Fingerprint = CanonicalStateHash.Combine("voyager-original-return-continuation-v1", JourneyJson, CheckpointJson,
            PluginJson.Serialize(ResumeTicket), CredentialFingerprint, source.Fingerprint, primary.Fingerprint,
            source.ContentFingerprint, checkpointFile.Fingerprint, PluginJson.Serialize(JournalCut), deadlineUtc);
    }

    internal OwnedWorldResumeTicketStore Credentials { get; }
    internal string ResumeToken { get; }
    internal OwnedWorldResumeTicket ResumeTicket { get; }
    internal string CredentialFingerprint { get; }
    internal VoyagerJourneyRecord Journey { get; }
    internal string JourneyJson { get; }
    internal FlightCheckpointTicket Checkpoint { get; }
    internal string CheckpointJson { get; }
    internal OwnedWorldGameplayJournalCheckpoint JournalCut { get; }
    internal long SourceGameTick { get; }
    internal string SourceFingerprint { get; }
    internal string SourceContentFingerprint { get; }
    internal DateTimeOffset DeadlineUtc { get; }
    internal DateTimeOffset CapturedAtUtc { get; }
    internal string Fingerprint { get; }
    internal bool IsDisposed { get; private set; }

    internal OwnedSaveRecoveryLease DetachSourceLease()
    {
        if (IsDisposed || _source is null) throw new ObjectDisposedException(nameof(VoyagerOriginalReturnContinuationSource));
        var source = _source; _source = null; return source;
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        _source?.Dispose(); _primary?.Dispose(); _checkpoint?.Dispose(); _journal?.Dispose();
        _source = null; _primary = null; _checkpoint = null; _journal = null;
    }
}
