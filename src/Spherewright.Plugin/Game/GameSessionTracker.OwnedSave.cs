using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;

namespace Spherewright.Plugin.Game;

internal sealed partial class GameSessionTracker
{
    internal bool TrySaveOpenedHomeContinuationNowOnMainThread(out string? error,
        OpenedHomeSaveContinuationBinding continuation)
    {
        if (continuation is null || !continuation.IsStructurallyValid)
        {
            error = "opened_home_continuation_write_target_binding_invalid";
            return false;
        }
        return TrySaveOwnedWorldNowOnMainThread(out error, preservation: null,
            openedHomeExpectedPrimaryGameTick: continuation.ExpectedExistingPrimaryGameTick,
            openedHomeExpectedPrimaryFileFingerprint: continuation.ExpectedExistingPrimaryFileFingerprint);
    }

    public bool TrySaveOwnedWorldNowOnMainThread(out string? error, PausedOwnedSaveBinding? preservation = null,
        long? openedHomeExpectedPrimaryGameTick = null, string openedHomeExpectedPrimaryFileFingerprint = "")
    {
        error = null;
        if (openedHomeExpectedPrimaryGameTick.HasValue != !string.IsNullOrEmpty(openedHomeExpectedPrimaryFileFingerprint)
            || openedHomeExpectedPrimaryGameTick is < 0
            || !string.IsNullOrEmpty(openedHomeExpectedPrimaryFileFingerprint)
                && !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(openedHomeExpectedPrimaryFileFingerprint))
        {
            error = "opened_home_existing_primary_binding_invalid";
            return false;
        }
        if (preservation is not null && openedHomeExpectedPrimaryGameTick.HasValue)
        {
            error = "opened_home_continuation_and_quarantine_preservation_are_mutually_exclusive";
            return false;
        }
        if (!_writesConfigured && _flightCheckpoints.Admission.IsTrial)
        {
            error = "Trial approval does not enable Safety.AllowWrites.";
            return false;
        }
        if (preservation is not null && !ValidatePausedOwnedSave(preservation, out error)) return false;
        if (preservation is null && !RemoteResumeAllowsPrimaryResave())
        { error = "remote_resume_strict_idle_admission_pending_or_unproved"; return false; }
        if (!IsCurrentSessionOwned
            || _pendingJournalResumeTicket is not null
            || _resumeSourceLease is not null
            || string.IsNullOrWhiteSpace(_ownedSaveName)
            || GameMain.data?.localLoadedPlanetFactory is null)
        {
            error = "The exact owned world or local factory is unavailable.";
            return false;
        }

        bool? nativeReturned = null;
        var failedPredicate = "native_save_returned_true";
        var saveEvidence = preservation is null ? null
            : new NativeResumeDecisionEvidence("paused_owned_native_save", null, null, true);
        var migrationBinding = TrialPrimaryMigrationBinding;
        saveEvidence?.NotReached("existing_primary_not_newer", "native_save_returned_true", "native_save_complete_prefix", "native_save_owned_identity",
            "native_save_version", "native_save_peaceful", "native_save_current_tick", "native_save_complete_file_hash",
            "native_save_bound_progress_and_quarantine","return_only_preservation_receipt");
        saveEvidence?.Number("bound_game_tick", preservation?.GameTick);
        saveEvidence?.Number("native_file_tick", null);
        saveEvidence?.Number("native_ticks_requested", 0);
        void RetainSaveFailure(string predicate, string exceptionType)
        {
            if (saveEvidence is null) return;
            var cut = saveEvidence.Failure(Spherewright.Contracts.Errors.BridgeErrorCodes.ActionOutcomeUnknown, predicate);
            cut.CapturedAtUtc = DateTimeOffset.UtcNow; // Failure time; no new Native sample.
            cut.Observations["exception_type"] = exceptionType;
            cut.Observations["native_physics"] = "not_observed";
            preservation!.RecordNativeSaveFailure(cut);
        }
        try
        {
            if (preservation is not null || openedHomeExpectedPrimaryGameTick.HasValue)
            {
                // Bind continuation to the exact primary observed alongside the
                // loaded LastExit so an external or concurrent newer save cannot
                // be silently overwritten in this Native write step.
                failedPredicate = "existing_primary_not_newer";
                var path = GameSave.SavePath(_ownedSaveName);
                if (File.Exists(path))
                {
                    using var existing = OwnedSaveRecoveryLease.Open(path, _ownedSaveName!, _flightCheckpoints.Admission,
                        allowTrialMigrationSource: migrationBinding is not null && !migrationBinding.PrimaryReplaced);
                    if (preservation is not null && existing.Prefix.GameTick > preservation.GameTick)
                    {
                        saveEvidence?.Require(failedPredicate, false);
                        throw new InvalidDataException("The existing owned primary is newer than the paused world.");
                    }
                    if (openedHomeExpectedPrimaryGameTick.HasValue
                        && (!existing.Prefix.MatchesExpectedIdentity
                            || existing.Prefix.GameTick != openedHomeExpectedPrimaryGameTick.Value
                            || existing.Fingerprint != openedHomeExpectedPrimaryFileFingerprint))
                        throw new InvalidDataException("The existing owned primary changed after opened-Home prepare.");
                }
                else if (openedHomeExpectedPrimaryGameTick.HasValue)
                    throw new InvalidDataException("The exact primary paired with the opened LastExit disappeared before Save.");
                saveEvidence?.Require(failedPredicate, true);
            }
            failedPredicate = "native_save_returned_true";
            GameMain.gameName = _ownedSaveName;
            nativeReturned = _flightCheckpoints.Admission.IsTrial
                ? TrialSave.Save(_flightCheckpoints.Admission, _ownedSaveName!, _ownedSaveName!, replaceOwnedPrimary: true, out _,
                    migrationBinding is { PrimaryReplaced: false } ? migrationBinding : null)
                : GameSave.SaveCurrentGame(_ownedSaveName);
            saveEvidence?.Require("native_save_returned_true", nativeReturned);
            if (nativeReturned != true)
            {
                RetainSaveFailure("native_save_returned_true", "");
                _ownedSaveState = OwnedSaveStates.SaveFailed;
                _ownedSaveError = "The game save API returned false.";
                error = _ownedSaveError;
                _logger.LogError("Spherewright could not save the owned ordinary world");
                return false;
            }

            // A successful native return alone cannot issue a new-version capability.
            // Re-read the newly written exact identity and researched format tuple first.
            failedPredicate = "native_save_complete_prefix";
            using (var savedStream = new FileStream(GameSave.SavePath(_ownedSaveName), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var savedPrefix = OwnedSavePrefixReader.Read(savedStream, _ownedSaveName!, _flightCheckpoints.Admission);
                saveEvidence?.Require("native_save_complete_prefix", true);
                saveEvidence?.Number("native_file_tick", savedPrefix.GameTick);
                bool Required(string name, bool value)
                {
                    failedPredicate = name; saveEvidence?.Require(name, value); return value;
                }
                if (!Required("native_save_owned_identity", savedPrefix.MatchesExpectedIdentity)
                    || !Required("native_save_version", savedPrefix.GameVersion == _gameVersion)
                    || !Required("native_save_peaceful", savedPrefix.Peaceful)
                    || !Required("native_save_current_tick", savedPrefix.GameTick == GameMain.gameTick))
                    throw new InvalidDataException("The normal owned save did not read back its exact identity, current format and tick.");
            }

            if (preservation is not null)
            {
                failedPredicate = "native_save_complete_file_hash";
                using var complete = OwnedSaveRecoveryLease.Open(GameSave.SavePath(_ownedSaveName), _ownedSaveName!, _flightCheckpoints.Admission);
                saveEvidence?.Require("native_save_complete_file_hash", true);
                failedPredicate = "native_save_bound_progress_and_quarantine";
                if (complete.Prefix.GameTick != preservation.GameTick || complete.Prefix.GameTick != GameMain.gameTick
                    || complete.Prefix.GameVersion != _gameVersion || !complete.Prefix.Peaceful
                    || !ValidatePausedOwnedSave(preservation, out _))
                    throw new InvalidDataException("The paused owned save did not prove complete current progress and unchanged quarantine.");
                saveEvidence?.Require("native_save_bound_progress_and_quarantine", true);
                // A receipt is useful only for its exact return-only owner. An
                // unrelated quarantine can still save, but cannot issue a
                // return continuation or borrow another task's provenance.
                var journey = _flightCheckpoints.VoyagerJourney;
                var task = journey?.ReturnOnlyTask;
                if (journey?.ReturnOnlyScopeActive == true && task is not null && task.CurrentSessionId == _sessionId
                    && task.CurrentActionId == _writeQuarantineActionId)
                {
                    failedPredicate = "return_only_preservation_receipt";
                    if (_flightCheckpoints.TryRecordReturnOnlyPreservation(_sessionId!, _writeQuarantineActionId!,
                        complete.Prefix.GameTick, complete.Fingerprint, preservation.Fingerprint, out var receiptRejection))
                        saveEvidence?.Require(failedPredicate, true);
                    else
                    {
                        saveEvidence?.Require(failedPredicate, false);
                        _logger.LogWarning($"The owned save succeeded but the return-only continuation receipt was not recorded: {receiptRejection}");
                    }
                }
            }

            _ownedSaveState = OwnedSaveStates.Saved;
            _ownedSaveError = null;
            _lastOwnedSaveGameTick = GameMain.gameTick;
            if (preservation is null && !_flightCheckpoints.TryRetireAfterPrimarySave(
                    _ownedSaveName!,
                    _lastOwnedSaveGameTick.Value,
                    out _,
                    out var checkpointRetirementError))
            {
                _logger.LogWarning($"Spherewright could not finalize flight-checkpoint retirement after the covering primary save: {checkpointRetirementError}");
            }

            if (string.Equals(_writeHealth, WriteHealthStates.Healthy, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(_sessionId)
                && GameMain.localPlanet?.id is int localPlanetId
                && localPlanetId > 0)
            {
                try
                {
                    _resumeTickets.ArmFromHealthySavedOwnedSession(
                        _ownedSaveName!,
                        _sessionId!,
                        localPlanetId,
                        _lastOwnedSaveGameTick.Value,
                        CaptureGameplayJournalCheckpointOnMainThread());
                }
                catch (Exception exception)
                {
                    _logger.LogWarning($"Spherewright could not arm planned restart-resume after the healthy save ({exception.GetType().Name})");
                }
            }

            _logger.LogInfo("Spherewright saved the owned ordinary world");
            return true;
        }
        catch (Exception exception)
        {
            // Exceptions can leave the current check unobserved. Do not turn
            // an I/O failure or absent file tick into a false raw observation.
            var prior = saveEvidence?.Failure("", failedPredicate);
            if (prior is not null && (!prior.Predicates.TryGetValue(failedPredicate, out var state) || state == "not_reached"))
                saveEvidence!.Require(failedPredicate, null);
            RetainSaveFailure(failedPredicate, exception.GetType().Name);
            _ownedSaveState = OwnedSaveStates.SaveFailed;
            _ownedSaveError = TrialSave.FailureReason(exception);
            error = _ownedSaveError;
            _logger.LogError($"Spherewright owned-world save failed ({_ownedSaveError})");
            return false;
        }
    }
}
