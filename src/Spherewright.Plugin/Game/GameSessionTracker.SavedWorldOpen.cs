using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameSessionTracker
{
    private SavedWorldOpenGuard? _savedWorldOpen;
    private long? _savedOpenPreparedKnownProgressGameTick;
    private long? _savedOpenObservedProgressFloor;
    private AcceptedOpenedProgressLossProof? _savedOpenAcceptedProgressLossProof;
    private GameLoader[]? _savedOpenLoadersBefore;
    private GameLoader? _savedOpenLoader;
    private NativeLoadCompletionSubscription<GameLoader>? _savedOpenSubscription;
    private bool _savedOpenAnyNativeLocation;
    private bool _savedOpenPauseOwned;
    private CompletedHomeSaveContinuationProof? _expectedCompletedHomeSaveContinuation;
    private CompletedHomeSaveContinuationProof? _openedCompletedHomeSaveContinuation;
    private ClosedHomeSaveContinuationProof? _expectedClosedHomeSaveContinuation;
    private ClosedHomeSaveContinuationProof? _openedClosedHomeSaveContinuation;
    private PausedSavedSpacePoseGuard? _savedSpacePose;
    private int? _savedSpaceResidentPlanet;
    private Spherewright.Contracts.Players.NativeResumeFailureSnapshot? _savedOpenFailure;
    internal string? SavedWorldOpenSessionId { get; private set; }
    internal Spherewright.Contracts.Players.NativeResumeFailureSnapshot? SavedWorldOpenFirstFailure =>
        (_savedOpenFailure ?? _savedWorldOpen?.FirstFailure)?.Copy();

    internal bool SavedWorldOpenCompleted(string actionId) =>
        _savedWorldOpen is { Completed: true } guard && guard.ActionId == actionId;

    internal bool HasOpenedClosedHomeSaveContinuation => _openedClosedHomeSaveContinuation is not null;

    internal bool TryCaptureCompletedHomeSaveScope(string sessionId, int planetId,
        out string openActionId, out string proofFingerprint, out string rejection)
    {
        openActionId = string.Empty;
        proofFingerprint = string.Empty;
        rejection = "completed_home_save_current_session_unproved";
        var journey = _flightCheckpoints.VoyagerJourney;
        if (journey is { Phase: "completed" } && _openedClosedHomeSaveContinuation is not null)
            return TryCaptureClosedHomeSaveScope(sessionId, planetId, out openActionId,
                out proofFingerprint, out rejection);
        if (journey is null || journey.Phase != "home_awaiting_save" || !journey.ReturnLeg
            || !IsCurrentSessionOwned || _sessionId != sessionId || _ownedSaveName != journey.OwnedSaveName
            || GameMain.data?.localPlanet?.id != journey.HomePlanetId || planetId != journey.HomePlanetId
            || GameMain.mainPlayer?.planetId != journey.HomePlanetId
            || !_flightCheckpoints.TryValidateSuccessfulVoyagerHomeLanding(journey, out var checkpoint, out _)
            || checkpoint is null)
            return false;

        var continuation = journey.OriginalReturnContinuation!;
        if (continuation.SessionId == sessionId)
        {
            if (_currentFlightCheckpointLoadSourceKind != "fixed_last_exit"
                || _currentFlightCheckpointSourceGameTick != continuation.SourceGameTick
                || _currentFlightCheckpointSourceFingerprint != continuation.SourceFingerprint
                || _currentFlightCheckpointSourceContentFingerprint != continuation.SourceContentFingerprint)
                return false;
            proofFingerprint = CanonicalStateHash.Combine("completed-home-save-live-landing-v1", sessionId,
                PluginJson.Serialize(journey), PluginJson.Serialize(checkpoint), continuation.SourceGameTick,
                continuation.SourceFingerprint, continuation.SourceContentFingerprint);
            rejection = string.Empty;
            return true;
        }

        var proof = _openedCompletedHomeSaveContinuation;
        if (proof is null || _resumeTickets.CurrentResumeToken is not { } currentToken
            || !_resumeTickets.TryGetSavedWorldOpenProvenance(currentToken, out var openTicket, out _, out _) || openTicket is null
            || openTicket.CompletedHomeSaveContinuation is not { } storedProof
            || openTicket.SavedWorldOpenOnly != true || openTicket.SourceSessionId != sessionId
            || openTicket.IssuedAtUtc > DateTimeOffset.UtcNow || openTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
            || openTicket.ExpectedPlanetId != journey.HomePlanetId
            || openTicket.QuarantineActionId != proof.OpenActionId
            || PluginJson.Serialize(proof) != PluginJson.Serialize(storedProof)
            || !_flightCheckpoints.TryRevalidateCompletedHomeSaveOpenProof(openTicket, out _))
            return false;

        openActionId = proof.OpenActionId;
        proofFingerprint = CanonicalStateHash.Combine("completed-home-save-open-ticket-v1", sessionId,
            PluginJson.Serialize(proof), openTicket.MinimumGameTick, openTicket.QuarantineActionId);
        rejection = string.Empty;
        return true;
    }

    internal bool TryCaptureClosedHomeSaveScope(string sessionId, int planetId,
        out string openActionId, out string proofFingerprint, out string rejection)
    {
        openActionId = string.Empty;
        proofFingerprint = string.Empty;
        rejection = "closed_home_save_current_session_unproved";
        var proof = _openedClosedHomeSaveContinuation;
        var journey = _flightCheckpoints.VoyagerJourney;
        if (proof is null || journey is not { Phase: "completed" } || !journey.ReturnLeg
            || !IsCurrentSessionOwned || _sessionId != sessionId || _ownedSaveName != journey.OwnedSaveName
            || GameMain.data?.localPlanet?.id != journey.HomePlanetId || planetId != journey.HomePlanetId
            || GameMain.mainPlayer?.planetId != journey.HomePlanetId || !GameMain.isPaused
            || _savedWorldOpen is not { Completed: true } open || open.ActionId != proof.OpenActionId
            || !open.MatchesCompletedWorld(GameMain.data) || GameMain.gameTick != proof.SourceGameTick
            || _resumeTickets.CurrentResumeToken is not { } currentToken
            || !_resumeTickets.TryGetSavedWorldOpenProvenance(currentToken, out var openTicket, out _, out _)
            || openTicket is null || openTicket.ClosedHomeSaveContinuation is not { IsValid: true } storedProof
            || openTicket.SavedWorldOpenOnly != true || openTicket.SourceSessionId != sessionId
            || openTicket.ExpectedPlanetId != journey.HomePlanetId
            || openTicket.QuarantineActionId != proof.OpenActionId
            || openTicket.IssuedAtUtc > DateTimeOffset.UtcNow || openTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
            || PluginJson.Serialize(proof) != PluginJson.Serialize(storedProof)
            || !_flightCheckpoints.TryValidateClosedHomeJourneyProof(proof, out rejection)
            || !_flightCheckpoints.TryRevalidateClosedHomeSaveOpenProof(openTicket, out rejection))
            return false;

        openActionId = proof.OpenActionId;
        proofFingerprint = CanonicalStateHash.Combine("closed-home-save-open-ticket-v1", sessionId,
            PluginJson.Serialize(proof), proof.SourceGameTick, proof.OpenActionId);
        rejection = string.Empty;
        return true;
    }

    internal bool TryCaptureOpenedHomeSaveContinuationScope(string sessionId, int requestedPlanetId,
        out OpenedHomeSaveContinuationBinding? binding, out string rejection,
        bool allowSavedPrimaryAfterSave = false)
    {
        binding = null;
        rejection = "opened_home_continuation_native_boundary_unproved";
        var token = _resumeTickets.CurrentResumeToken;
        if (token is null || !_resumeTickets.TryGetSavedWorldOpenProvenance(token, out var ticket, out _, out rejection)
            || ticket is null)
            return false;

        if (ticket.SavedWorldOpenExactLastExit != true)
            return TryCaptureAcceptedPrimaryLossSaveContinuationScope(sessionId, requestedPlanetId,
                ticket, allowSavedPrimaryAfterSave, out binding, out rejection);

        try
        {
            var nativeHomePlanetId = GameMain.galaxy?.birthPlanetId ?? 0;
            var journey = _flightCheckpoints.VoyagerJourney;
            var completedJourneyWithoutBudget = journey is null
                || journey.Phase == "completed" && journey.ReturnOnlyTask is null && !journey.ReturnOnlyScopeActive
                    && journey.HomePlanetId == nativeHomePlanetId && journey.OwnedSaveName == ticket.OwnedSaveName
                    && journey.CompletedSaveGameTick is { } completedSaveTick
                    && completedSaveTick <= ticket.MinimumGameTick
                    && Guid.TryParse(journey.CompletedSaveActionId, out _)
                    && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(journey.CompletedSaveFingerprint);
            var sourceFileFingerprint = string.Empty;
            var sourceContentFingerprint = string.Empty;
            var sourceTick = ticket.MinimumGameTick;
            var ownedSource = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),
                ticket.OwnedSaveName, _flightCheckpoints.Admission);
            using (ownedSource)
            {
                using var comparisonPrimary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName),
                    ticket.OwnedSaveName, _flightCheckpoints.Admission);
                sourceFileFingerprint = ownedSource.Fingerprint;
                sourceContentFingerprint = ownedSource.ContentFingerprint;
                sourceTick = ownedSource.Prefix.GameTick;
                var journal = CaptureGameplayJournalCheckpointOnMainThread();
                var snapshot = CaptureOnMainThread();
                var evidence = new OpenedHomeSaveContinuationEvidence
                {
                    OpenActionId = ticket.QuarantineActionId,
                    QuarantineActionId = _writeQuarantineActionId ?? string.Empty,
                    SessionId = sessionId,
                    TicketSessionId = ticket.SourceSessionId,
                    ExactLastExit = ticket.SavedWorldOpenExactLastExit == true,
                    NativeOpenCompleted = _savedWorldOpen is { Completed: true } open
                        && open.ActionId == ticket.QuarantineActionId && open.MatchesCompletedWorld(GameMain.data)
                        && _savedOpenAnyNativeLocation,
                    OriginalActionTerminalCompleted = ticket.SavedWorldOpenActionTerminalCompleted == true
                        && ticket.SavedWorldOpenActionTerminalGameTick == ticket.MinimumGameTick,
                    NativePaused = GameMain.isRunning && GameMain.isPaused,
                    SourceGameTick = ticket.MinimumGameTick,
                    CurrentGameTick = GameMain.gameTick,
                    ProgressFloorCovered = ticket.ObservedProgressGameTickFloor.HasValue
                        && ticket.ObservedProgressGameTickFloor.Value <= ticket.MinimumGameTick,
                    HomePlanetId = nativeHomePlanetId,
                    NativeHomePlanetId = nativeHomePlanetId,
                    RequestedPlanetId = requestedPlanetId,
                    LocalPlanetId = GameMain.localPlanet?.id ?? 0,
                    PlayerPlanetId = GameMain.mainPlayer?.planetId ?? 0,
                    OwnedIdentityMatches = IsCurrentSessionOwned && _sessionId == sessionId
                        && snapshot.SessionId == sessionId && snapshot.SaveName == ticket.OwnedSaveName
                        && _ownedSaveName == ticket.OwnedSaveName && GameMain.data?.gameName == ticket.OwnedSaveName
                        && ticket.SourceProcessId == System.Diagnostics.Process.GetCurrentProcess().Id
                        && ticket.ExpectedPlanetId == nativeHomePlanetId
                        && ticket.GameVersion == _gameVersion && ownedSource.Prefix.MatchesExpectedIdentity
                        && comparisonPrimary.Prefix.MatchesExpectedIdentity
                        && ownedSource.HasSameNativeWorldIdentity(comparisonPrimary),
                    Peaceful = ownedSource.Prefix.Peaceful && GameMain.data?.gameDesc?.isPeaceMode == true,
                    CurrentVersionMatches = ownedSource.Prefix.GameVersion == _gameVersion && ticket.GameVersion == _gameVersion,
                    ExpectedSourceFileFingerprint = ticket.SavedWorldOpenSourceFileFingerprint,
                    CurrentSourceFileFingerprint = sourceFileFingerprint,
                    ExpectedSourceContentFingerprint = ticket.SavedWorldOpenSourceContentFingerprint,
                    CurrentSourceContentFingerprint = sourceContentFingerprint,
                    JournalMatches = ticket.GameplayJournalCheckpoint is { } savedJournal
                        && journal is not null && PluginJson.Serialize(savedJournal) == PluginJson.Serialize(journal),
                    OnlySavedOpenQuarantine = snapshot.WriteHealth == WriteHealthStates.Quarantined
                        && snapshot.WriteQuarantineActionId == ticket.QuarantineActionId
                        && snapshot.WriteBlockers.Count == 1
                        && snapshot.WriteBlockers[0].Code == Spherewright.Contracts.Errors.BridgeErrorCodes.WriteSubsystemQuarantined
                        && snapshot.WriteBlockers[0].Message.StartsWith(OwnedSavedWorldOpenPolicy.AutomationStoppedCode + ":",
                            StringComparison.Ordinal),
                    NoPendingNativeWork = _savedOpenFailure is null && _resumeAdoptionError is null
                        && !HasPendingRemoteResumeAdoption && _pendingJournalResumeTicket is null
                        && _resumeSourceLease is null && _resumePrimaryLease is null
                        && _reauthorizationJournalLease is null && _flightCheckpointSourceLease is null
                        && !_flightCheckpoints.HasUnreconciledReload && _flightCheckpoints.CheckpointStoreLoadError is null
                        && _ownedSaveState == OwnedSaveStates.Saved,
                    NoActiveVoyagerBudget = _flightCheckpoints.VoyagerJourneyLoadError is null
                        && _flightCheckpoints.CheckpointStoreLoadError is null
                        && completedJourneyWithoutBudget && !_flightCheckpoints.HasUnresolvedCheckpoint,
                };
                var policyRejection = OpenedHomeSaveContinuationPolicy.Validate(evidence);
                if (ticket.SavedWorldOpenOnly != true || ticket.IssuedAtUtc > DateTimeOffset.UtcNow
                    || ticket.ExpiresAtUtc <= DateTimeOffset.UtcNow || ticket.ObservedProgressGameTickFloor is { } floor
                        && floor > ticket.MinimumGameTick
                    || ticket.CompletedHomeSaveContinuation is not null || ticket.ClosedHomeSaveContinuation is not null
                    || ticket.SavedWorldOpenSourceFileFingerprint != sourceFileFingerprint
                    || ticket.SavedWorldOpenSourceContentFingerprint != sourceContentFingerprint
                    || ownedSource.Prefix.GameTick != ticket.MinimumGameTick
                    || ticket.SavedWorldOpenComparisonGameTick is not long expectedPrimaryTick
                    || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(ticket.SavedWorldOpenComparisonFileFingerprint)
                    || !comparisonPrimary.Prefix.Peaceful
                    || comparisonPrimary.Prefix.GameVersion != ticket.GameVersion
                    || (!allowSavedPrimaryAfterSave
                        && (comparisonPrimary.Prefix.GameTick != expectedPrimaryTick
                            || comparisonPrimary.Fingerprint != ticket.SavedWorldOpenComparisonFileFingerprint))
                    || (allowSavedPrimaryAfterSave && comparisonPrimary.Prefix.GameTick != GameMain.gameTick)
                    || policyRejection is not null)
                {
                    rejection = policyRejection ?? "opened_home_continuation_durable_source_or_ticket_changed";
                    return false;
                }

                var fingerprint = CanonicalStateHash.Combine("opened-home-save-continuation-v1",
                    PluginJson.Serialize(evidence), PluginJson.Serialize(ticket.GameplayJournalCheckpoint),
                    ticket.SavedWorldOpenSourceFileFingerprint, ticket.SavedWorldOpenSourceContentFingerprint,
                    ticket.SavedWorldOpenComparisonGameTick, ticket.SavedWorldOpenComparisonFileFingerprint);
                binding = OpenedHomeSaveContinuationBinding.Create(
                    ticket.QuarantineActionId, sessionId, nativeHomePlanetId, sourceTick,
                    expectedPrimaryTick, ticket.SavedWorldOpenComparisonFileFingerprint,
                    unchangedLastExitGameTick: null, unchangedLastExitFileFingerprint: string.Empty,
                    acceptedPrimaryLossProofFingerprint: string.Empty, evidenceFingerprint: fingerprint);
                rejection = string.Empty;
                return true;
            }
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is InvalidDataException
            || exception is System.Security.SecurityException || exception is InvalidOperationException)
        {
            rejection = "opened_home_continuation_evidence_capture_failed:" + exception.GetType().Name;
            return false;
        }
    }

    private bool TryCaptureAcceptedPrimaryLossSaveContinuationScope(string sessionId, int requestedPlanetId,
        OwnedWorldResumeTicket ticket, bool allowSavedPrimaryAfterSave,
        out OpenedHomeSaveContinuationBinding? binding, out string rejection)
    {
        binding = null;
        rejection = "opened_home_continuation_accepted_primary_loss_marker_unavailable";
        if (!_resumeTickets.TryValidateAcceptedOpenedProgressLossProof(ticket, out rejection)) return false;
        var proof = ticket.AcceptedOpenedProgressLossProof!;
        try
        {
            var nativeHomePlanetId = GameMain.galaxy?.birthPlanetId ?? 0;
            var journey = _flightCheckpoints.VoyagerJourney;
            var completedJourneyWithoutBudget = journey is null
                || journey.Phase == "completed" && journey.ReturnOnlyTask is null && !journey.ReturnOnlyScopeActive
                    && journey.HomePlanetId == nativeHomePlanetId && journey.OwnedSaveName == ticket.OwnedSaveName
                    && journey.CompletedSaveGameTick is { } completedSaveTick
                    && completedSaveTick <= ticket.MinimumGameTick
                    && Guid.TryParse(journey.CompletedSaveActionId, out _)
                    && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(journey.CompletedSaveFingerprint);
            using var openedPrimary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName),
                ticket.OwnedSaveName, _flightCheckpoints.Admission);
            using var unchangedLastExit = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),
                ticket.OwnedSaveName, _flightCheckpoints.Admission);
            var journal = CaptureGameplayJournalCheckpointOnMainThread();
            var snapshot = CaptureOnMainThread();
            var openedSourceMatches = openedPrimary.Prefix.GameTick == ticket.MinimumGameTick
                && openedPrimary.Fingerprint == ticket.SavedWorldOpenSourceFileFingerprint
                && openedPrimary.ContentFingerprint == ticket.SavedWorldOpenSourceContentFingerprint;
            var postSavePrimaryReadback = allowSavedPrimaryAfterSave
                && openedPrimary.Prefix.GameTick == GameMain.gameTick
                && _lastOwnedSaveGameTick == GameMain.gameTick;
            var lastExitUnchanged = ticket.SavedWorldOpenComparisonGameTick == proof.LastExitGameTick
                && ticket.SavedWorldOpenComparisonFileFingerprint == proof.LastExitFileFingerprint
                && unchangedLastExit.Prefix.GameTick == proof.LastExitGameTick
                && unchangedLastExit.Fingerprint == proof.LastExitFileFingerprint;
            var evidence = new OpenedHomeSaveContinuationEvidence
            {
                OpenActionId = ticket.QuarantineActionId,
                QuarantineActionId = _writeQuarantineActionId ?? string.Empty,
                SessionId = sessionId,
                TicketSessionId = ticket.SourceSessionId,
                ExactLastExit = false,
                ExactSavedPrimary = true,
                AcceptedPrimaryLossProofValid = proof.IsStructurallyValid
                    && proof.OpenActionId == ticket.QuarantineActionId
                    && proof.OpenedSourceGameTick == ticket.MinimumGameTick
                    && proof.AcceptedProgressFloorGameTick == ticket.ObservedProgressGameTickFloor
                    && proof.DiscardedUnstoredProgressGameTicks == proof.AcceptedProgressFloorGameTick - proof.OpenedSourceGameTick,
                LastExitComparisonUnchanged = lastExitUnchanged,
                AllowSavedPrimaryAfterSave = postSavePrimaryReadback,
                NativeOpenCompleted = _savedWorldOpen is { Completed: true } open
                    && open.ActionId == ticket.QuarantineActionId && open.MatchesCompletedWorld(GameMain.data)
                    && GameMain.localPlanet?.id == nativeHomePlanetId && GameMain.mainPlayer?.planetId == nativeHomePlanetId,
                OriginalActionTerminalCompleted = ticket.SavedWorldOpenActionTerminalCompleted == true
                    && ticket.SavedWorldOpenActionTerminalGameTick == ticket.MinimumGameTick,
                NativePaused = GameMain.isRunning && GameMain.isPaused,
                SourceGameTick = ticket.MinimumGameTick,
                CurrentGameTick = GameMain.gameTick,
                ProgressFloorCovered = ticket.ObservedProgressGameTickFloor is { } floor && floor <= ticket.MinimumGameTick,
                HomePlanetId = nativeHomePlanetId,
                NativeHomePlanetId = nativeHomePlanetId,
                RequestedPlanetId = requestedPlanetId,
                LocalPlanetId = GameMain.localPlanet?.id ?? 0,
                PlayerPlanetId = GameMain.mainPlayer?.planetId ?? 0,
                OwnedIdentityMatches = IsCurrentSessionOwned && _sessionId == sessionId
                    && snapshot.SessionId == sessionId && snapshot.SaveName == ticket.OwnedSaveName
                    && _ownedSaveName == ticket.OwnedSaveName && GameMain.data?.gameName == ticket.OwnedSaveName
                    && ticket.SourceProcessId == System.Diagnostics.Process.GetCurrentProcess().Id
                    && ticket.ExpectedPlanetId == nativeHomePlanetId && ticket.GameVersion == _gameVersion
                    && openedPrimary.Prefix.MatchesExpectedIdentity && unchangedLastExit.Prefix.MatchesExpectedIdentity
                    && openedPrimary.HasSameNativeWorldIdentity(unchangedLastExit),
                Peaceful = openedPrimary.Prefix.Peaceful && GameMain.data?.gameDesc?.isPeaceMode == true,
                CurrentVersionMatches = openedPrimary.Prefix.GameVersion == _gameVersion && ticket.GameVersion == _gameVersion,
                ExpectedSourceFileFingerprint = ticket.SavedWorldOpenSourceFileFingerprint,
                CurrentSourceFileFingerprint = openedPrimary.Fingerprint,
                ExpectedSourceContentFingerprint = ticket.SavedWorldOpenSourceContentFingerprint,
                CurrentSourceContentFingerprint = openedPrimary.ContentFingerprint,
                JournalMatches = ticket.GameplayJournalCheckpoint is { } savedJournal
                    && journal is not null && PluginJson.Serialize(savedJournal) == PluginJson.Serialize(journal),
                OnlySavedOpenQuarantine = snapshot.WriteHealth == WriteHealthStates.Quarantined
                    && snapshot.WriteQuarantineActionId == ticket.QuarantineActionId
                    && snapshot.WriteBlockers.Count == 1
                    && snapshot.WriteBlockers[0].Code == Spherewright.Contracts.Errors.BridgeErrorCodes.WriteSubsystemQuarantined
                    && snapshot.WriteBlockers[0].Message.StartsWith(OwnedSavedWorldOpenPolicy.AutomationStoppedCode + ":",
                        StringComparison.Ordinal),
                NoPendingNativeWork = _savedOpenFailure is null && _resumeAdoptionError is null
                    && !HasPendingRemoteResumeAdoption && _pendingJournalResumeTicket is null
                    && _resumeSourceLease is null && _resumePrimaryLease is null
                    && _reauthorizationJournalLease is null && _flightCheckpointSourceLease is null
                    && !_flightCheckpoints.HasUnreconciledReload && _flightCheckpoints.CheckpointStoreLoadError is null
                    && _ownedSaveState == OwnedSaveStates.Saved,
                NoActiveVoyagerBudget = _flightCheckpoints.VoyagerJourneyLoadError is null
                    && _flightCheckpoints.CheckpointStoreLoadError is null
                    && completedJourneyWithoutBudget && !_flightCheckpoints.HasUnresolvedCheckpoint,
            };
            if (ticket.SavedWorldOpenOnly != true || ticket.IssuedAtUtc > DateTimeOffset.UtcNow
                || ticket.ExpiresAtUtc <= DateTimeOffset.UtcNow || ticket.CompletedHomeSaveContinuation is not null
                || ticket.ClosedHomeSaveContinuation is not null || ticket.SavedWorldOpenActionTerminalCompleted != true
                || !lastExitUnchanged || !openedSourceMatches && !postSavePrimaryReadback
                || openedPrimary.Prefix.GameTick != (postSavePrimaryReadback ? GameMain.gameTick : ticket.MinimumGameTick)
                || openedPrimary.Prefix.GameVersion != ticket.GameVersion || !openedPrimary.Prefix.Peaceful
                || unchangedLastExit.Prefix.GameVersion != ticket.GameVersion || !unchangedLastExit.Prefix.Peaceful)
            {
                rejection = "opened_home_continuation_accepted_primary_source_or_last_exit_changed";
                return false;
            }
            var policyRejection = OpenedHomeSaveContinuationPolicy.Validate(evidence);
            if (policyRejection is not null) { rejection = policyRejection; return false; }

            var proofFingerprint = CanonicalStateHash.Combine("accepted-open-primary-loss-proof-v1",
                PluginJson.Serialize(proof));
            var fingerprint = CanonicalStateHash.Combine("opened-home-primary-loss-save-continuation-v1",
                sessionId, nativeHomePlanetId, ticket.OwnedSaveName, ticket.GameVersion, ticket.MinimumGameTick,
                ticket.QuarantineActionId, ticket.SourceSessionId, ticket.SourceProcessId, ticket.SourceBridgeInstanceId,
                PluginJson.Serialize(ticket.GameplayJournalCheckpoint), proofFingerprint,
                proof.OpenedSourceGameTick, proof.OpenedSourceFileFingerprint,
                ticket.SavedWorldOpenComparisonGameTick, ticket.SavedWorldOpenComparisonFileFingerprint,
                PluginJson.Serialize(new { evidence.NativePaused, evidence.NativeOpenCompleted,
                    evidence.OriginalActionTerminalCompleted, evidence.OwnedIdentityMatches, evidence.Peaceful,
                    evidence.CurrentVersionMatches, evidence.JournalMatches, evidence.OnlySavedOpenQuarantine,
                    evidence.NoPendingNativeWork, evidence.NoActiveVoyagerBudget }));
            binding = OpenedHomeSaveContinuationBinding.Create(
                ticket.QuarantineActionId, sessionId, nativeHomePlanetId, ticket.MinimumGameTick,
                proof.OpenedSourceGameTick, proof.OpenedSourceFileFingerprint,
                proof.LastExitGameTick, proof.LastExitFileFingerprint,
                proofFingerprint, fingerprint);
            rejection = string.Empty;
            return true;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is InvalidDataException
            || exception is System.Security.SecurityException || exception is InvalidOperationException)
        {
            rejection = "opened_home_continuation_accepted_primary_evidence_capture_failed:" + exception.GetType().Name;
            return false;
        }
    }

    internal bool ValidateOpenedHomeSaveContinuationScope(string sessionId, int planetId,
        OpenedHomeSaveContinuationBinding expected, out string rejection)
    {
        if (!TryCaptureOpenedHomeSaveContinuationScope(sessionId, planetId, out var current, out rejection)) return false;
        if (current is null || current.OpenActionId != expected.OpenActionId || current.SessionId != expected.SessionId
            || current.HomePlanetId != expected.HomePlanetId || current.SourceGameTick != expected.SourceGameTick
            || current.AcceptedPrimaryLossProofFingerprint != expected.AcceptedPrimaryLossProofFingerprint
            || current.Fingerprint != expected.Fingerprint)
        {
            rejection = "opened_home_continuation_scope_changed";
            return false;
        }
        rejection = string.Empty;
        return true;
    }

    internal bool CompleteOpenedHomeSaveContinuationAfterSave(string saveActionId, string sessionId,
        int homePlanetId, long savedGameTick, string savedFileFingerprint,
        OpenedHomeSaveContinuationBinding expected, out string rejection, out string nativeResumeStatus)
    {
        nativeResumeStatus = string.Empty;
        rejection = "opened_home_continuation_save_readback_unproved";
        if (!Guid.TryParse(saveActionId, out _) || !Guid.TryParse(sessionId, out _)
            || !TryCaptureOpenedHomeSaveContinuationScope(sessionId, homePlanetId, out var currentBinding,
                out rejection, allowSavedPrimaryAfterSave: true)
            || currentBinding is null || currentBinding.Fingerprint != expected.Fingerprint
            || expected.HomePlanetId != homePlanetId || expected.SourceGameTick != savedGameTick
            || GameMain.gameTick != savedGameTick || _lastOwnedSaveGameTick != savedGameTick
            || _writeHealth != WriteHealthStates.Quarantined
            || _writeQuarantineActionId != expected.OpenActionId)
            return false;

        try
        {
            using var primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(_ownedSaveName!),
                _ownedSaveName!, _flightCheckpoints.Admission);
            if (expected.AcceptedPrimaryLossProofFingerprint.Length != 0)
            {
                using var unchangedLastExit = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),
                    _ownedSaveName!, _flightCheckpoints.Admission);
                if (!primary.Prefix.MatchesExpectedIdentity || !primary.Prefix.Peaceful
                    || primary.Prefix.GameVersion != _gameVersion || primary.Prefix.GameTick != savedGameTick
                    || primary.Fingerprint != savedFileFingerprint
                    || !unchangedLastExit.Prefix.MatchesExpectedIdentity || !unchangedLastExit.Prefix.Peaceful
                    || unchangedLastExit.Prefix.GameVersion != _gameVersion
                    || !expected.MatchesUnchangedLastExit(unchangedLastExit.Prefix.GameTick,
                        unchangedLastExit.Fingerprint)
                    || !primary.HasSameNativeWorldIdentity(unchangedLastExit))
                {
                    rejection = "opened_home_continuation_accepted_primary_save_or_last_exit_readback_mismatch";
                    return false;
                }
            }
            else
            {
                using var source = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),
                    _ownedSaveName!, _flightCheckpoints.Admission);
                if (!source.Prefix.MatchesExpectedIdentity || !source.Prefix.Peaceful
                    || source.Prefix.GameVersion != _gameVersion || source.Prefix.GameTick != savedGameTick
                    || primary.Prefix.GameTick != savedGameTick || primary.Prefix.GameVersion != _gameVersion
                    || !primary.Prefix.Peaceful || primary.Fingerprint != savedFileFingerprint
                    || !source.HasSameNativeWorldIdentity(primary))
                {
                    rejection = "opened_home_continuation_normal_save_full_file_mismatch";
                    return false;
                }
            }

            var checkpoint = CaptureGameplayJournalCheckpointOnMainThread();
            if (checkpoint is null)
            {
                rejection = "opened_home_continuation_journal_checkpoint_missing";
                return false;
            }
            _resumeTickets.ArmFromHealthySavedOwnedSession(_ownedSaveName!, sessionId, homePlanetId,
                savedGameTick, checkpoint, expected.OpenActionId, saveActionId, savedFileFingerprint);
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is InvalidDataException
            || exception is System.Security.SecurityException || exception is InvalidOperationException)
        {
            rejection = "opened_home_continuation_healthy_ticket_arm_failed:" + exception.GetType().Name;
            return false;
        }

        var releaseOwnedPause = _savedOpenPauseOwned;
        ResetSavedWorldOpen(clearFailure: true);
        _openedCompletedHomeSaveContinuation = null;
        _openedClosedHomeSaveContinuation = null;
        _writeHealth = WriteHealthStates.Healthy;
        _writeQuarantineActionId = null;
        _writeQuarantineReason = null;
        _ownedSaveState = OwnedSaveStates.Saved;
        if (releaseOwnedPause && GameMain.isPaused)
        {
            try { GameMain.Resume(); }
            catch (Exception exception)
            {
                nativeResumeStatus = "resume_call_failed:" + exception.GetType().Name;
            }
        }
        if (string.IsNullOrEmpty(nativeResumeStatus))
            nativeResumeStatus = !GameMain.isPaused ? "running_observed"
                : releaseOwnedPause ? "resume_returned_but_still_paused" : "pause_not_owned_by_plugin";
        _revision++;
        rejection = string.Empty;
        return true;
    }

    internal bool ValidateCompletedHomeSaveScope(string sessionId, int planetId, string expectedOpenActionId,
        string expectedProofFingerprint, out string rejection)
    {
        if (!TryCaptureCompletedHomeSaveScope(sessionId, planetId, out var openActionId,
                out var proofFingerprint, out rejection)) return false;
        if (openActionId != expectedOpenActionId || proofFingerprint != expectedProofFingerprint)
        {
            rejection = "completed_home_save_scope_changed";
            return false;
        }
        return true;
    }

    internal bool CompleteCompletedHomeSaveContinuationAfterSave(string saveActionId, string sessionId,
        int homePlanetId, long savedGameTick, string savedFileFingerprint, string openActionId,
        string expectedProofFingerprint, out string rejection)
    {
        if (_openedClosedHomeSaveContinuation is not null)
            return CompleteClosedHomeSaveContinuationAfterSave(saveActionId, sessionId, homePlanetId,
                savedGameTick, savedFileFingerprint, openActionId, expectedProofFingerprint, out rejection);

        rejection = "completed_home_save_close_binding_unproved";
        var proof = _openedCompletedHomeSaveContinuation;
        var journey = _flightCheckpoints.VoyagerJourney;
        if (proof is null || journey is not { Phase: "completed" }
            || !Guid.TryParse(saveActionId, out _) || !Guid.TryParse(sessionId, out _)
            || proof.OpenActionId != openActionId || proof.OpenedSessionId != sessionId
            || proof.HomePlanetId != homePlanetId || expectedProofFingerprint != CanonicalStateHash.Combine(
                "completed-home-save-open-ticket-v1", sessionId, PluginJson.Serialize(proof),
                proof.SourceGameTick, openActionId)
            || journey.JourneyId != proof.JourneyId || journey.CompletedSaveActionId != saveActionId
            || journey.CompletedSaveSessionId != sessionId || journey.CompletedSaveGameTick != savedGameTick
            || journey.CompletedSaveFingerprint != savedFileFingerprint || journey.HomePlanetId != homePlanetId
            || !IsCurrentSessionOwned || _sessionId != sessionId || _ownedSaveName != journey.OwnedSaveName
            || _lastOwnedSaveGameTick != savedGameTick || GameMain.gameTick != savedGameTick
            || GameMain.localPlanet?.id != homePlanetId || GameMain.mainPlayer?.planetId != homePlanetId
            || _savedWorldOpen is not { Completed: true } open || open.ActionId != openActionId
            || _writeHealth != WriteHealthStates.Quarantined || _writeQuarantineActionId != openActionId
            || _resumeTickets.CurrentResumeToken is not { } token
            || !_resumeTickets.TryGetSavedWorldOpenProvenance(token, out var currentTicket, out _, out _) || currentTicket is null
            || currentTicket.SavedWorldOpenOnly != true || currentTicket.CompletedHomeSaveContinuation is not { } currentProof
            || currentTicket.IssuedAtUtc > DateTimeOffset.UtcNow || currentTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
            || PluginJson.Serialize(currentProof) != PluginJson.Serialize(proof))
            return false;

        try
        {
            using var saved = OwnedSaveRecoveryLease.Open(GameSave.SavePath(journey.OwnedSaveName),
                journey.OwnedSaveName, _flightCheckpoints.Admission);
            if (!saved.Prefix.MatchesExpectedIdentity || !saved.Prefix.Peaceful
                || saved.Prefix.GameVersion != journey.GameVersion || saved.Prefix.GameTick != savedGameTick
                || saved.Fingerprint != savedFileFingerprint)
                return false;
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is InvalidDataException
            || exception is System.Security.SecurityException)
        {
            rejection = "completed_home_save_final_file_unproved:" + exception.GetType().Name;
            return false;
        }

        var releaseOwnedPause = _savedOpenPauseOwned;
        ResetSavedWorldOpen(clearFailure: true);
        _writeHealth = WriteHealthStates.Healthy;
        _writeQuarantineActionId = null;
        _writeQuarantineReason = null;
        _ownedSaveState = OwnedSaveStates.Saved;
        try
        {
            _resumeTickets.ArmFromHealthySavedOwnedSession(journey.OwnedSaveName, sessionId, homePlanetId,
                savedGameTick, CaptureGameplayJournalCheckpointOnMainThread());
        }
        catch (Exception exception)
        {
            _logger.LogWarning($"Completed Home Save closed quarantine but could not arm restart-resume ({exception.GetType().Name})");
        }
        if (releaseOwnedPause && GameMain.isPaused)
        {
            try { GameMain.Resume(); }
            catch (Exception exception)
            {
                _logger.LogWarning($"Completed Home Save cleared its owned pause but Native resume failed ({exception.GetType().Name})");
            }
        }
        _revision++;
        rejection = string.Empty;
        return true;
    }

    internal bool CompleteClosedHomeSaveContinuationAfterSave(string saveActionId, string sessionId,
        int homePlanetId, long savedGameTick, string savedFileFingerprint, string openActionId,
        string expectedProofFingerprint, out string rejection)
    {
        rejection = "closed_home_save_close_binding_unproved";
        var proof = _openedClosedHomeSaveContinuation;
        var journey = _flightCheckpoints.VoyagerJourney;
        if (proof is not { IsValid: true } || journey is not { Phase: "completed" }
            || !Guid.TryParse(saveActionId, out _) || !Guid.TryParse(sessionId, out _)
            || proof.OpenActionId != openActionId || proof.OpenedSessionId != sessionId
            || proof.HomePlanetId != homePlanetId || expectedProofFingerprint != CanonicalStateHash.Combine(
                "closed-home-save-open-ticket-v1", sessionId, PluginJson.Serialize(proof),
                proof.SourceGameTick, openActionId)
            || !_flightCheckpoints.TryValidateClosedHomeJourneyProof(proof, out _)
            || !IsCurrentSessionOwned || _sessionId != sessionId || _ownedSaveName != journey.OwnedSaveName
            || journey.JourneyId != proof.JourneyId || journey.CompletedSaveActionId != proof.CompletedSaveActionId
            || journey.CompletedSaveGameTick != proof.CompletedSaveGameTick
            || journey.CompletedSaveFingerprint != proof.CompletedSaveFingerprint
            || journey.HomePlanetId != homePlanetId || _lastOwnedSaveGameTick != savedGameTick
            || savedGameTick < proof.SourceGameTick || GameMain.gameTick != savedGameTick
            || GameMain.localPlanet?.id != homePlanetId || GameMain.mainPlayer?.planetId != homePlanetId
            || _savedWorldOpen is not { Completed: true } open || open.ActionId != openActionId
            || _writeHealth != WriteHealthStates.Quarantined || _writeQuarantineActionId != openActionId
            || _resumeTickets.CurrentResumeToken is not { } token
            || !_resumeTickets.TryGetSavedWorldOpenProvenance(token, out var currentTicket, out _, out _) || currentTicket is null
            || currentTicket.SavedWorldOpenOnly != true || currentTicket.ClosedHomeSaveContinuation is not { IsValid: true } currentProof
            || currentTicket.IssuedAtUtc > DateTimeOffset.UtcNow || currentTicket.ExpiresAtUtc <= DateTimeOffset.UtcNow
            || PluginJson.Serialize(currentProof) != PluginJson.Serialize(proof))
            return false;

        try
        {
            using var saved = OwnedSaveRecoveryLease.Open(GameSave.SavePath(journey.OwnedSaveName),
                journey.OwnedSaveName, _flightCheckpoints.Admission);
            if (!saved.Prefix.MatchesExpectedIdentity || !saved.Prefix.Peaceful
                || saved.Prefix.GameVersion != journey.GameVersion || saved.Prefix.GameTick != savedGameTick
                || saved.Fingerprint != savedFileFingerprint)
                return false;

            // The historical Journey completion proof is retained. The current
            // normal Save gets its own healthy ticket and does not rewrite that
            // earlier action, fingerprint, checkpoint, or budget.
            _resumeTickets.ArmFromHealthySavedOwnedSession(journey.OwnedSaveName, sessionId, homePlanetId,
                savedGameTick, CaptureGameplayJournalCheckpointOnMainThread());
        }
        catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
            || exception is ArgumentException || exception is InvalidDataException
            || exception is System.Security.SecurityException)
        {
            rejection = "closed_home_save_final_file_or_healthy_ticket_unproved:" + exception.GetType().Name;
            return false;
        }

        var releaseOwnedPause = _savedOpenPauseOwned;
        ResetSavedWorldOpen(clearFailure: true);
        _writeHealth = WriteHealthStates.Healthy;
        _writeQuarantineActionId = null;
        _writeQuarantineReason = null;
        _ownedSaveState = OwnedSaveStates.Saved;
        if (releaseOwnedPause && GameMain.isPaused)
        {
            try { GameMain.Resume(); }
            catch (Exception exception)
            {
                _logger.LogWarning($"Closed Home Save cleared its owned pause but Native resume failed ({exception.GetType().Name})");
            }
        }
        _revision++;
        rejection = string.Empty;
        return true;
    }

    internal bool TryGetPausedSavedSpacePermit(out PausedSavedSpacePermit? permit)
    {
        permit=null;var p=GameMain.mainPlayer;
        if(!_savedOpenAnyNativeLocation || _savedWorldOpen is not {Completed:true} open
            || !open.MatchesCompletedWorld(GameMain.data) || !GameMain.isPaused || !GameMain.isRunning
            || GameMain.gameTick!=open.SavedTick || GameMain.localPlanet?.id!=_savedSpaceResidentPlanet || p?.controller is null
            || p.planetId!=(GameMain.localPlanet?.id??0) || p.movementState!=EMovementState.Sail || !p.isAlive || p.warping
            || GameMain.localPlanet is {} resident && resident.id!=_flightCheckpoints.VoyagerJourney?.HomePlanetId
            || p.warpState!=0 || p.warpCommand || p.currentOrder is not null || p.orders?.orderCount!=0
            || _savedOpenFailure is not null || _savedSpacePose?.Matches(GameMain.data,p,p.controller,GameMain.gameTick,
                p.movementState.ToString(),CaptureSavedSpacePose(p))!=true
            || _writeQuarantineActionId!=open.ActionId || _writeQuarantineReason is null || _sessionId is null)return false;
        var candidate=new PausedSavedSpacePermit(_sessionId,open.ActionId,_writeQuarantineReason,open.SavedTick,_savedSpaceResidentPlanet);
        if(!candidate.Matches(CaptureOnMainThread()))return false;
        permit=candidate;return true;
    }

    internal string? FrozenSavedSpacePoseFingerprint=>TryGetPausedSavedSpacePermit(out _)?_savedSpacePose?.Fingerprint:null;
    internal bool StopPausedSavedSpaceExecution(string actionId,object world,PausedSavedSpacePermit permit)
    {
        if(_savedWorldOpen?.MatchesCompletedWorld(world)!=true || !ReferenceEquals(GameMain.data,world)
            || _sessionId!=permit.SessionId || _savedWorldOpen.ActionId!=permit.OpenActionId)return false;
        _savedSpacePose?.Invalidate();
        _savedOpenFailure??=NativeResumeDecisionEvidence.UnobservedFailure(
            Spherewright.Contracts.Errors.BridgeErrorCodes.ActionOutcomeUnknown,"paused_saved_space_inventory",
            GameMain.gameTick,DateTimeOffset.UtcNow,"original_native_inventory_outcome_reconciled");
        _savedOpenFailure.Observations["original_action_id"]=actionId;
        return true;
    }
    private static Spherewright.Contracts.Players.NativeSpaceTransitSnapshot CaptureSavedSpacePose(Player p)=>new() {
        StarId=GameMain.localStar?.id,NativePaused=GameMain.isPaused,
        UniverseX=p.uPosition.x,UniverseY=p.uPosition.y,UniverseZ=p.uPosition.z,
        VelocityX=p.uVelocity.x,VelocityY=p.uVelocity.y,VelocityZ=p.uVelocity.z,Speed=p.uVelocity.magnitude,
        WarpState=p.warpState,WarpCommand=p.warpCommand,Warping=p.warping };

    internal bool TryGetStoppedSpaceHomeAnchor(out int home,out string hash,out long cap)
    {
        home=0;hash=string.Empty;cap=0;
        var j=_flightCheckpoints.VoyagerJourney;
        if(!TryGetPausedSavedSpacePermit(out var permit) || j is null || j.Phase!="recovery_required"
            || j.HomeStarId!=GameMain.localStar?.id || j.OwnedSaveName!=_ownedSaveName || j.GameVersion!=_gameVersion
            || !Guid.TryParse(j.LastAccountedFlightActionId,out _) || j.ReturnReserveGameTicks<3600)return false;
        var target=GameMain.galaxy?.PlanetById(j.HomePlanetId);
        if(target is null || target.star.id!=j.HomeStarId || target.type==EPlanetType.Gas)return false;
        var spent=Math.Max(j.SpentGameTicks,GameMain.gameTick-j.StartedAtGameTick);
        cap=Math.Min(j.ReturnReserveGameTicks,j.MaximumGameTicks-spent);
        if(cap<3600)return false;
        home=j.HomePlanetId;
        hash=CanonicalStateHash.Combine("paused-space-home-anchor-v1",permit!.SessionId,permit.OpenActionId,
            permit.SavedTick,Spherewright.Plugin.Transport.PluginJson.Serialize(j),home,target.uPosition.x,target.uPosition.y,target.uPosition.z);
        return true;
    }

    internal bool CompleteStoppedSpaceHomeAdmission(string sourceSession,object world,string openAction,string reason,int home)
    {
        if(_savedWorldOpen is not {Completed:true} source || !source.MatchesCompletedWorld(world)
            || !ReferenceEquals(world,GameMain.data) || _sessionId!=sourceSession || source.ActionId!=openAction
            || _writeQuarantineActionId!=openAction || _writeHealth!=WriteHealthStates.Quarantined
            || _writeQuarantineReason!=reason || CaptureOnMainThread().WriteBlockers.Count!=1
            || GameMain.localPlanet?.id!=home || GameMain.mainPlayer?.planetId!=home)return false;
        _writeHealth=WriteHealthStates.Healthy;_writeQuarantineActionId=null;_writeQuarantineReason=null;
        return true;
    }

    internal bool StoppedSpaceHomeSaveCredentialMatches(string session,int home,long savedTick)=>
        _resumeTickets.CurrentResumeToken is {} token && _resumeTickets.TryGetActiveTicket(token,out var ticket,out _)
        && ticket is not null && ticket.SavedWorldOpenOnly!=true && ticket.OwnedSaveName==_ownedSaveName
        && ticket.SourceSessionId==session && ticket.ExpectedPlanetId==home && ticket.MinimumGameTick==savedTick;

    internal void PrepareSavedWorldOpenNativeObserver(bool exactLastExitOpen=false)
    {
        if (_savedWorldOpen is null || _savedOpenLoadersBefore is not null || _savedOpenSubscription is not null)
            throw new InvalidOperationException("saved_world_open_observer_unavailable");
        _savedOpenLoadersBefore = UnityEngine.Object.FindObjectsOfType<GameLoader>();
        _savedOpenAnyNativeLocation=exactLastExitOpen;
    }

    internal void BindSavedWorldOpenNativeObserver()
    {
        var loader = NativeLoadCompletionSubscription<GameLoader>.SelectUniqueNew(
            _savedOpenLoadersBefore ?? throw new InvalidOperationException("saved_world_open_dispatch_boundary_missing"),
            UnityEngine.Object.FindObjectsOfType<GameLoader>(),
            candidate => candidate.frame == 0 && candidate.enabled && candidate.gameObject.activeInHierarchy);
        _savedOpenLoadersBefore = null;
        _savedOpenLoader = loader;
        _savedOpenSubscription = new NativeLoadCompletionSubscription<GameLoader>(loader,
            handler => loader.onLoadComplete += handler, handler => loader.onLoadComplete -= handler,
            source => ReferenceEquals(source, loader) && source.frame == 10 && !source.enabled,
            OnSavedWorldOpenLoadComplete);
    }

    private void OnSavedWorldOpenLoadComplete(GameLoader loader, bool completed, string? captureType)
    {
        if (_savedWorldOpen is null || !ReferenceEquals(loader, _savedOpenLoader)) return;
        try
        {
            // Supported Native Pause at the exact loader event. No player601,
            // contact/charge/idle claim, physics write or task Resume is needed.
            var wasPaused = GameMain.isPaused;
            GameMain.Pause();
            _savedOpenPauseOwned = !wasPaused && GameMain.isPaused;
            var ticket = _expectedResumeTicket;
            var completedHomeSave = _expectedCompletedHomeSaveContinuation;
            var closedHomeSave = _expectedClosedHomeSaveContinuation;
            var consistentNativeLocation = ObserveConsistentSavedNativeLocation() == true
                && (completedHomeSave is null || GameMain.localPlanet?.id == completedHomeSave.HomePlanetId
                    && GameMain.mainPlayer?.planetId == completedHomeSave.HomePlanetId)
                && (closedHomeSave is null || GameMain.localPlanet?.id == closedHomeSave.HomePlanetId
                    && GameMain.mainPlayer?.planetId == closedHomeSave.HomePlanetId);
            if (!_savedWorldOpen.ObserveLoad(GameMain.data, completed && captureType is null, GameMain.isPaused,
                GameMain.gameTick, ticket is null || GameMain.data is null ? null
                    : OwnedWorldProvenancePolicy.MatchesProtectedSaveIdentity(ticket.OwnedSaveName, GameMain.data.gameName),
                _savedOpenAnyNativeLocation ? consistentNativeLocation
                    : ticket is null || GameMain.data?.localPlanet is null ? null : GameMain.data.localPlanet.id == ticket.ExpectedPlanetId))
                _resumeAdoptionError = _savedWorldOpen.FirstFailure?.Code ?? "saved_world_open_native_boundary_unproved";
            else if(_savedOpenAnyNativeLocation && GameMain.mainPlayer is {movementState:EMovementState.Sail} spacePlayer)
            {
                _savedSpaceResidentPlanet=GameMain.localPlanet?.id;
                _savedSpacePose=PausedSavedSpacePoseGuard.Capture(GameMain.data,spacePlayer,spacePlayer.controller,
                    _savedWorldOpen.SavedTick,GameMain.gameTick,spacePlayer.movementState.ToString(),CaptureSavedSpacePose(spacePlayer));
            }
        }
        catch (Exception exception)
        {
            _resumeAdoptionError ??= "saved_world_open_load_callback_failed:" + exception.GetType().Name;
            RecordSavedOpenUnobservedFailure(_resumeAdoptionError, "saved_world_open_load_complete", "native_pause_call_completed");
        }
    }

    internal void RecordSavedWorldOpenDispatchFailure(string exceptionType)
    {
        if (_savedOpenSubscription is null && _savedOpenLoadersBefore is not null)
            try { BindSavedWorldOpenNativeObserver(); } catch (Exception) { }
        _resumeAdoptionError ??= "saved_world_open_dispatch_outcome_unknown:" + exceptionType;
        RecordSavedOpenUnobservedFailure(_resumeAdoptionError, "saved_world_open_dispatch", "native_dispatch_outcome_known");
    }

    private void StopPreviousAutomationForSavedWorldOpen()
    {
        if (_savedWorldOpen is null) return;
        _writeHealth = WriteHealthStates.Quarantined;
        _writeQuarantineActionId = _savedWorldOpen.ActionId;
        _writeQuarantineReason = OwnedSavedWorldOpenPolicy.AutomationStoppedCode
            + ": The saved world is open. Previous automatic tasks remain stopped; fresh execution authority and Native checks are required.";
    }

    private void ConfirmSavedWorldOpenJournal(OwnedWorldResumeTicket ticket, OwnedWorldGameplayJournalCheckpoint checkpoint)
    {
        var guard = _savedWorldOpen!;
        var completedHomeSave = _expectedCompletedHomeSaveContinuation;
        var closedHomeSave = _expectedClosedHomeSaveContinuation;
        _pendingJournalResumeTicket = null;
        ConfirmedPlannedResumeMinimumGameTick = null;
        var openedPlanetId = closedHomeSave?.HomePlanetId ?? completedHomeSave?.HomePlanetId ?? ticket.ExpectedPlanetId;
        if (completedHomeSave is not null
            && (!completedHomeSave.IsValid || completedHomeSave.OpenActionId != guard.ActionId
                || completedHomeSave.SourceGameTick != guard.SavedTick
                || _resumeSourceLease is not { } sourceLease
                || sourceLease.Prefix.GameTick != completedHomeSave.SourceGameTick
                || sourceLease.Fingerprint != completedHomeSave.SourceFileFingerprint
                || sourceLease.ContentFingerprint != completedHomeSave.SourceContentFingerprint
                || _resumePrimaryLease is not { } primaryLease
                || !sourceLease.HasSameNativeWorldIdentity(primaryLease)
                || GameMain.localPlanet?.id != completedHomeSave.HomePlanetId
                || GameMain.mainPlayer?.planetId != completedHomeSave.HomePlanetId
                || checkpoint.JournalId != completedHomeSave.JournalId
                || checkpoint.MinimumDurableThroughSequence != completedHomeSave.JournalMinimumDurableThroughSequence))
        {
            _resumeAdoptionError ??= "completed_home_save_journal_or_home_binding_unproved";
            return;
        }
        if (closedHomeSave is not null
            && (!closedHomeSave.IsValid || closedHomeSave.OpenActionId != guard.ActionId
                || closedHomeSave.OpenedSessionId.Length != 0
                || closedHomeSave.SourceGameTick != guard.SavedTick
                || _resumeSourceLease is not { } closedSourceLease
                || closedSourceLease.Prefix.GameTick != closedHomeSave.SourceGameTick
                || closedSourceLease.Fingerprint != closedHomeSave.SourceFileFingerprint
                || closedSourceLease.ContentFingerprint != closedHomeSave.SourceContentFingerprint
                || _resumePrimaryLease is not { } closedPrimaryLease
                || closedPrimaryLease.Prefix.GameTick != closedHomeSave.CurrentPrimaryGameTick
                || closedPrimaryLease.Fingerprint != closedHomeSave.CurrentPrimaryFileFingerprint
                || !closedSourceLease.HasSameNativeWorldIdentity(closedPrimaryLease)
                || GameMain.localPlanet?.id != closedHomeSave.HomePlanetId
                || GameMain.mainPlayer?.planetId != closedHomeSave.HomePlanetId
                || checkpoint.JournalId != closedHomeSave.JournalId
                || checkpoint.MinimumDurableThroughSequence != closedHomeSave.JournalMinimumDurableThroughSequence
                || !_flightCheckpoints.TryValidateClosedHomeJourneyProof(closedHomeSave, out _)))
        {
            _resumeAdoptionError ??= "closed_home_save_journal_or_home_binding_unproved";
            return;
        }
        if (!guard.ConfirmJournal(GameMain.data, GameMain.gameTick, true, () =>
        {
            if (_resumeSourceLease is not { } openedSourceLease
                || openedSourceLease.Prefix.GameTick != guard.SavedTick
                || !openedSourceLease.Prefix.MatchesExpectedIdentity
                || !openedSourceLease.Prefix.Peaceful)
                throw new InvalidOperationException("saved_world_open_source_file_witness_unavailable");
            _resumeTickets.ArmFromOpenedSavedWorld(ticket.OwnedSaveName, _sessionId!, openedPlanetId,
                guard.SavedTick, guard.ActionId, checkpoint, ticket, _savedOpenPreparedKnownProgressGameTick,
                completedHomeSave, closedHomeSave, _savedOpenAnyNativeLocation,
                openedSourceLease.Fingerprint, openedSourceLease.ContentFingerprint,
                _resumePrimaryLease?.Prefix.GameTick, _resumePrimaryLease?.Fingerprint ?? string.Empty,
                _savedOpenAcceptedProgressLossProof);
            if (!_resumeTickets.TryGetSavedWorldOpenProvenance(_resumeTickets.CurrentResumeToken!, out var opened, out _, out _)
                || opened?.SavedWorldOpenOnly != true || opened.MinimumGameTick != guard.SavedTick
                || opened.SourceSessionId != _sessionId
                || opened.ExpectedPlanetId != openedPlanetId
                || completedHomeSave is not null && (opened.CompletedHomeSaveContinuation is not { } storedProof
                    || storedProof.OpenActionId != guard.ActionId || storedProof.OpenedSessionId != _sessionId
                    || storedProof.PlanDigest != completedHomeSave.PlanDigest
                    || storedProof.ReturnActionId != completedHomeSave.ReturnActionId
                    || storedProof.OriginalFailedActionId != completedHomeSave.OriginalFailedActionId
                    || storedProof.NativeContinuationActionId != completedHomeSave.NativeContinuationActionId)
                || closedHomeSave is not null && (opened.ClosedHomeSaveContinuation is not { } storedClosedProof
                    || storedClosedProof.OpenActionId != guard.ActionId || storedClosedProof.OpenedSessionId != _sessionId
                    || storedClosedProof.PlanDigest != closedHomeSave.PlanDigest
                    || storedClosedProof.JourneyId != closedHomeSave.JourneyId
                    || storedClosedProof.CompletedSaveActionId != closedHomeSave.CompletedSaveActionId
                    || storedClosedProof.CompletedSaveFingerprint != closedHomeSave.CompletedSaveFingerprint
                    || storedClosedProof.AncestryFingerprint != closedHomeSave.AncestryFingerprint))
                throw new InvalidOperationException("saved_world_open_access_credential_unproved");
        }))
        { _resumeAdoptionError ??= guard.FirstFailure?.Code ?? "saved_world_open_journal_adoption_unproved"; return; }
        ReleaseResumeSourceLease();
        _openedCompletedHomeSaveContinuation = completedHomeSave?.WithOpenedAction(guard.ActionId, _sessionId!);
        _openedClosedHomeSaveContinuation = closedHomeSave?.WithOpenedAction(guard.ActionId, _sessionId!);
        _expectedCompletedHomeSaveContinuation = null;
        _expectedClosedHomeSaveContinuation = null;
        _ownedSaveState = OwnedSaveStates.Saved;
        _lastOwnedSaveGameTick = guard.SavedTick;
        SavedWorldOpenSessionId = _sessionId;
        StopPreviousAutomationForSavedWorldOpen();
    }

    private void RecordSavedOpenUnobservedFailure(string code, string stage, string predicate)
    {
        _savedOpenFailure ??= _savedWorldOpen?.FirstFailure ?? new Spherewright.Contracts.Players.NativeResumeFailureSnapshot
        {
            Code = code, Stage = stage, FirstFailedPredicate = predicate, FactsState = "not_observed",
            CapturedAtUtc = DateTimeOffset.UtcNow, CapturedAtGameTick = null,
        };
    }

    private void ResetSavedWorldOpen(bool clearFailure = false)
    {
        if (clearFailure) _savedOpenFailure = null;
        else _savedOpenFailure ??= _savedWorldOpen?.FirstFailure;
        _savedOpenSubscription?.Dispose(); _savedOpenSubscription = null;
        _savedOpenLoader = null; _savedOpenLoadersBefore = null; _savedWorldOpen = null;
        SavedWorldOpenSessionId = null;
        _savedOpenPreparedKnownProgressGameTick = null; _savedOpenObservedProgressFloor = null;
        _savedOpenAcceptedProgressLossProof = null;
        _savedOpenAnyNativeLocation=false;
        _savedOpenPauseOwned=false;
        _expectedCompletedHomeSaveContinuation=null;
        _openedCompletedHomeSaveContinuation=null;
        _expectedClosedHomeSaveContinuation=null;
        _openedClosedHomeSaveContinuation=null;
        _savedSpacePose=null;
        _savedSpaceResidentPlanet=null;
    }

    private static bool? ObserveConsistentSavedNativeLocation()
    {
        var world=GameMain.data;var player=GameMain.mainPlayer;
        if(world is null || player is null)return null;
        if(world.localPlanet is {} planet)return planet.id>0 && player.planetId==planet.id;
        return player.planetId==0 && player.movementState==EMovementState.Sail && !player.warping
            && player.warpState==0f && !player.warpCommand
            && !double.IsNaN(player.uPosition.x) && !double.IsInfinity(player.uPosition.x)
            && !double.IsNaN(player.uPosition.y) && !double.IsInfinity(player.uPosition.y)
            && !double.IsNaN(player.uPosition.z) && !double.IsInfinity(player.uPosition.z);
    }

    private long? UnaccountedObservedProgressFloorForTicket()
    {
        var floor = _savedOpenObservedProgressFloor;
        if (!_remoteResumeAdmitted && _remoteResumeAdoption?.Evidence.RemotePrimaryRecovery == true
            && _remoteResumeAdoption.Evidence.KnownPrimaryProgressTick is { } pending)
            floor = Math.Max(floor ?? pending, pending);
        return floor > GameMain.gameTick ? floor : null;
    }
}
