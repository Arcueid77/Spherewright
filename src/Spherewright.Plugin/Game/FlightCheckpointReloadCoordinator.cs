using System.ComponentModel;
using System.Diagnostics;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.Game;

internal sealed class FlightCheckpointReloadCoordinator
{
    private const string IdempotencyScope = "reload-flight-checkpoint";
    private readonly bool _writesConfigured;
    private readonly GameSessionTracker _sessions;
    private readonly FlightCheckpointStore _tickets;
    private readonly NormalGameActionCoordinator _normalActions;
    private readonly PreparedPlanStore<ReloadPlanPayload> _plans;
    private readonly IdempotencyCache<FlightCheckpointReloadResult> _idempotency;
    private readonly Dictionary<string, ReloadAction> _actions =
        new Dictionary<string, ReloadAction>(StringComparer.Ordinal);

    public FlightCheckpointReloadCoordinator(
        bool writesConfigured,
        int planLifetimeSeconds,
        int idempotencyRetentionMinutes,
        int idempotencyCapacity,
        GameSessionTracker sessions,
        FlightCheckpointStore tickets,
        NormalGameActionCoordinator normalActions)
    {
        _writesConfigured = writesConfigured;
        _sessions = sessions;
        _tickets = tickets;
        _normalActions = normalActions;
        _plans = new PreparedPlanStore<ReloadPlanPayload>(TimeSpan.FromSeconds(planLifetimeSeconds), 4);
        _idempotency = new IdempotencyCache<FlightCheckpointReloadResult>(
            idempotencyCapacity,
            TimeSpan.FromMinutes(idempotencyRetentionMinutes));
        _normalActions.SetCheckpointReturnRecoveryPump(PumpReturnOnlyRecoveryOnMainThread);
    }

    // The Native observer and ordinary Host Update advance the ORIGINAL load;
    // neither issues another StartGame nor depends on a client polling cadence.
    private void PumpReturnOnlyRecoveryOnMainThread()
    {
        foreach (var action in _actions.Values.Where(a => (a.ReturnOnlyTask is not null || a.ContinueOriginalReturn)
            && a.CompletedSnapshot is null && a.DispatchEntered).ToArray())
            TryGetActionResultOnMainThread(action.ActionId, out _);
    }

    public GameCallResult<PreparedFlightCheckpointReloadPlan> PrepareOnMainThread(
        PrepareFlightCheckpointReloadRequest request)
    {
        var hasOriginalReturnInputs = !string.IsNullOrWhiteSpace(request.ExpectedJourneyId)
            || !string.IsNullOrWhiteSpace(request.ExpectedFlightActionId)
            || !string.IsNullOrWhiteSpace(request.ExpectedCheckpointId)
            || request.ExpectedCheckpointGameTick.HasValue
            || !string.IsNullOrWhiteSpace(request.ExpectedCheckpointFileFingerprint);
        if (request.ContinueOriginalReturn
                ? request.ReturnOnlyTask is not null || !request.ReturnContinuationDeadlineUtc.HasValue
                : request.ReturnContinuationDeadlineUtc.HasValue || hasOriginalReturnInputs)
            return GameCallResult<PreparedFlightCheckpointReloadPlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest,
                "Original-return continuation needs its own exact deadline and cannot be combined with another return task.",
                false,
                "Provide all original-return lineage fields only with continueOriginalReturn=true, or use the existing checkpoint mode."));

        if (!_tickets.TryGetActiveTicket(request.ReloadToken, out var ticket, out var ticketRejection)
            || ticket is null)
        {
            return GameCallResult<PreparedFlightCheckpointReloadPlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.SessionNotOwned,
                ticketRejection,
                false,
                "Use only the reusable reload token exposed for the exact pre-flight checkpoint."));
        }

        var reloadContextValid = request.ContinueOriginalReturn
            ? TryValidateOriginalReturnReloadContext(ticket, out var rejection)
            : TryValidateReloadContext(ticket, out rejection);
        if (!reloadContextValid)
        {
            return GameCallResult<PreparedFlightCheckpointReloadPlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState,
                rejection,
                true,
                "Wait for a clear flight failure or an idle main menu, then prepare the same exact checkpoint again."));
        }

        VoyagerOriginalReturnContinuationSource? originalSource = null;
        var originalJourneyJson = string.Empty;
        if (request.ContinueOriginalReturn)
        {
            if (!_tickets.TryOpenOriginalReturnContinuationSource(_sessions.ResumeTicketStore,
                    request.ExpectedJourneyId, request.ExpectedFlightActionId, request.ExpectedCheckpointId,
                    request.ExpectedCheckpointGameTick, request.ExpectedCheckpointFileFingerprint,
                    request.ReturnContinuationDeadlineUtc!.Value, out originalSource, out var sourceFailure)
                || originalSource is null)
                return GameCallResult<PreparedFlightCheckpointReloadPlan>.Failed(OriginalReturnContinuationError(
                    sourceFailure, "The original return, checkpoint, current resume ticket, fixed LastExit and Journal must all match."));
            originalJourneyJson = originalSource.JourneyJson;
        }

        var returnOnlyFailure = ValidateReturnOnlyTask(ticket, request.ReturnOnlyTask, out var taskJourneyJson);
        if (returnOnlyFailure is not null)
        {
            originalSource?.Dispose();
            return GameCallResult<PreparedFlightCheckpointReloadPlan>.Failed(ReturnOnlyError(returnOnlyFailure));
        }

        if (!request.ContinueOriginalReturn) originalJourneyJson = taskJourneyJson;
        var payload = new ReloadPlanPayload(ticket, request.ReturnOnlyTask, originalJourneyJson,
            request.ContinueOriginalReturn, request.ReturnContinuationDeadlineUtc,
            originalSource?.Fingerprint, request.ExpectedJourneyId, request.ExpectedFlightActionId,
            request.ExpectedCheckpointId, request.ExpectedCheckpointGameTick, request.ExpectedCheckpointFileFingerprint,
            originalSource?.SourceGameTick, originalSource?.SourceFingerprint, originalSource?.SourceContentFingerprint,
            originalSource?.JournalCut.JournalId, originalSource?.JournalCut.MinimumDurableThroughSequence,
            originalSource?.Journey.DeadlineUtc, originalSource?.Journey.SpentGameTicks,
            originalSource?.Journey.MaximumGameTicks, originalSource?.Journey.ReturnReserveGameTicks);
        originalSource?.Dispose();
        PreparedPlan<ReloadPlanPayload> plan;
        try
        {
            plan = _plans.Add(payload.Fingerprint, payload);
        }
        catch (InvalidOperationException)
        {
            return GameCallResult<PreparedFlightCheckpointReloadPlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.ServerBusy,
                "Too many flight-checkpoint reload plans are active.",
                true,
                "Wait for old plans to expire, then prepare the same checkpoint again."));
        }

        var blockers = new List<WriteBlocker>();
        if (!_writesConfigured)
        {
            blockers.Add(new WriteBlocker
            {
                Code = BridgeErrorCodes.WritesDisabled,
                Message = "Flight-checkpoint reload is blocked because Safety.AllowWrites is false.",
            });
        }

        return GameCallResult<PreparedFlightCheckpointReloadPlan>.Succeeded(new PreparedFlightCheckpointReloadPlan
        {
            Prepared = true,
            PlanToken = plan.Token,
            ExpiresAtUtc = plan.ExpiresAtUtc,
            CheckpointId = ticket.CheckpointId,
            OriginPlanetId = ticket.OriginPlanetId,
            DestinationPlanetId = ticket.DestinationPlanetId,
            SavedGameTick = ticket.SavedGameTick,
            CheckpointFileFingerprint = ticket.CheckpointFileFingerprint,
            CommitAllowedNow = blockers.Count == 0,
            CommitBlockers = blockers,
            CompletionCondition = "DSP loads only the internally generated pre-flight save whose exact name and game tick match the protected reusable ticket; the embedded primary owned-save identity, origin planet, and peaceful mode must match before adoption. Sandbox state and resource multiplier are preserved and reported but do not gate adoption.",
            ReturnOnlyTask = payload.ReturnOnlyTask is null ? null
                : PluginJson.Deserialize<VoyagerReturnOnlyRecoveryRequest>(PluginJson.Serialize(payload.ReturnOnlyTask)),
            ContinueOriginalReturn = payload.ContinueOriginalReturn,
            ReturnContinuationDeadlineUtc = payload.ReturnContinuationDeadlineUtc,
            OriginalVoyagerDeadlineUtc = payload.OriginalVoyagerDeadlineUtc,
            OriginalSpentGameTicks = payload.OriginalSpentGameTicks,
            OriginalMaximumGameTicks = payload.OriginalMaximumGameTicks,
            OriginalReturnReserveGameTicks = payload.OriginalReturnReserveGameTicks,
            AdditionalGameTicks = payload.ContinueOriginalReturn ? 0L : null,
            LoadSourceKind = payload.ContinueOriginalReturn ? "fixed_last_exit" : "flight_checkpoint",
            LoadSourceGameTick = payload.LoadSourceGameTick,
            LoadSourceFileFingerprint = payload.LoadSourceFileFingerprint,
            LoadSourceContentFingerprint = payload.LoadSourceContentFingerprint,
            JourneyId = payload.ContinueOriginalReturn ? payload.ExpectedJourneyId : null,
            OriginalFlightActionId = payload.ContinueOriginalReturn ? payload.ExpectedFlightActionId : null,
            JournalId = payload.JournalId,
            JournalMinimumDurableThroughSequence = payload.JournalMinimumDurableThroughSequence,
            ConfirmationDigest = payload.ContinueOriginalReturn ? payload.Fingerprint : null,
        });
    }

    public GameCallResult<FlightCheckpointReloadResult> CommitOnMainThread(
        CommitFlightCheckpointReloadRequest request)
    {
        if (!Guid.TryParse(request.IdempotencyKey, out _))
        {
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest,
                "A UUID idempotency key is required.",
                false,
                "Generate one UUID and reuse it only for retries of this exact checkpoint reload commit."));
        }

        var fingerprint = "commit-reload-flight-checkpoint|" + request.PlanToken + "|"
            + request.UserConfirmedInConversation + "|" + request.ConfirmationDigest;
        if (_idempotency.TryGet(
            IdempotencyScope,
            request.IdempotencyKey,
            fingerprint,
            out var replay,
            out var conflict))
        {
            return GameCallResult<FlightCheckpointReloadResult>.Succeeded(CloneAsReplay(replay!));
        }

        if (conflict)
        {
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.IdempotencyConflict,
                "The idempotency key is already bound to another checkpoint reload.",
                false,
                "Reuse it only for the original reload or generate a new UUID after preparing a new retry."));
        }

        if (!_writesConfigured)
        {
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.WritesDisabled,
                "Flight-checkpoint reload is blocked because Safety.AllowWrites is false.",
                false,
                "Enable writes and prepare the exact checkpoint again."));
        }

        if (!_idempotency.HasCapacity(IdempotencyScope))
        {
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.IdempotencyCapacityExceeded,
                "The idempotency cache has no capacity for another flight-checkpoint reload.",
                false,
                "Restart the Plugin without loading another save, then use the same protected checkpoint token."));
        }

        if (!_plans.TryTake(request.PlanToken, out var plan, out var expired) || plan is null)
        {
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                expired ? BridgeErrorCodes.PlanExpired : BridgeErrorCodes.PlanNotFound,
                expired ? "The flight-checkpoint reload plan expired." : "The flight-checkpoint reload plan was not found or was already consumed.",
                true,
                "Prepare the same exact checkpoint again and commit it once."));
        }

        var payload = plan.Payload;
        if (payload.ReturnOnlyTask is not null && !request.UserConfirmedInConversation)
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                "The new finite return-only task and loss of all unsaved progress require explicit owner confirmation.",
                false, "Do not load or grant time without the owner's separate approval."));
        if (payload.ContinueOriginalReturn
            && (!request.UserConfirmedInConversation || request.ConfirmationDigest != payload.Fingerprint))
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                "Original-return continuation requires explicit confirmation of this exact prepared source, accounting and deadline digest.",
                false, "Read the complete fresh plan, then commit once with its exact confirmationDigest; do not reuse an earlier confirmation."));
        var rejection = "The reusable flight-checkpoint ticket changed after prepare.";
        if (!_tickets.TryGetActiveTicket(payload.Ticket.ReloadToken, out var current, out _) || current is null)
        {
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState,
                rejection,
                true,
                "Do not load another save; inspect the exact checkpoint state and prepare it again."));
        }
        var returnOnlyFailure = ValidateReturnOnlyTask(current, payload.ReturnOnlyTask, out var currentJourneyJson);
        if (returnOnlyFailure is not null)
            return GameCallResult<FlightCheckpointReloadResult>.Failed(ReturnOnlyError(returnOnlyFailure));

        string? currentSourceFingerprint = null;
        VoyagerOriginalReturnContinuationSource? continuationSource = null;
        if (payload.ContinueOriginalReturn)
        {
            if (!_tickets.TryOpenOriginalReturnContinuationSource(_sessions.ResumeTicketStore,
                    payload.ExpectedJourneyId, payload.ExpectedFlightActionId, payload.ExpectedCheckpointId,
                    payload.ExpectedCheckpointGameTick, payload.ExpectedCheckpointFileFingerprint,
                    payload.ReturnContinuationDeadlineUtc!.Value, out continuationSource, out var sourceFailure)
                || continuationSource is null)
                return GameCallResult<FlightCheckpointReloadResult>.Failed(OriginalReturnContinuationError(sourceFailure,
                    "The exact original-return source changed after prepare."));
            currentJourneyJson = continuationSource.JourneyJson;
            currentSourceFingerprint = continuationSource.Fingerprint;
            if (!TryValidateOriginalReturnReloadContext(current, out rejection))
            {
                continuationSource.Dispose();
                return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                    BridgeErrorCodes.StaleState, rejection, true,
                    "Do not load another source; prepare again only after the exact main-menu state is stable."));
            }
        }
        else if (!TryValidateReloadContext(current, out rejection))
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState, rejection, true,
                "Do not load another save; inspect the exact checkpoint state and prepare it again."));

        var currentPayload = new ReloadPlanPayload(current, payload.ReturnOnlyTask, currentJourneyJson,
            payload.ContinueOriginalReturn, payload.ReturnContinuationDeadlineUtc, currentSourceFingerprint,
            payload.ExpectedJourneyId, payload.ExpectedFlightActionId, payload.ExpectedCheckpointId,
            payload.ExpectedCheckpointGameTick, payload.ExpectedCheckpointFileFingerprint,
            continuationSource?.SourceGameTick, continuationSource?.SourceFingerprint,
            continuationSource?.SourceContentFingerprint, continuationSource?.JournalCut.JournalId,
            continuationSource?.JournalCut.MinimumDurableThroughSequence, continuationSource?.Journey.DeadlineUtc,
            continuationSource?.Journey.SpentGameTicks, continuationSource?.Journey.MaximumGameTicks,
            continuationSource?.Journey.ReturnReserveGameTicks);
        if (currentPayload.Fingerprint != payload.Fingerprint)
        {
            continuationSource?.Dispose();
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.StaleState, "The exact reload plan, source file, owner ticket or journey changed after prepare.", true,
                "Preserve the current files and prepare the exact original source again."));
        }

        var action = new ReloadAction
        {
            ActionId = Guid.NewGuid().ToString("D"),
            Ticket = current,
            SourceSessionId = _sessions.CaptureOnMainThread().SessionId,
            SourceGameTick = _sessions.CaptureOnMainThread().GameTick,
            IdempotencyKey = request.IdempotencyKey,
            ReturnOnlyTask = payload.ReturnOnlyTask,
            OriginalJourneyJson = payload.OriginalJourneyJson,
            ContinueOriginalReturn = payload.ContinueOriginalReturn,
            ReturnContinuationDeadlineUtc = payload.ReturnContinuationDeadlineUtc,
            LoadSourceKind = payload.ContinueOriginalReturn ? "fixed_last_exit" : "flight_checkpoint",
            LoadSourceGameTick = payload.LoadSourceGameTick,
            LoadSourceFileFingerprint = payload.LoadSourceFileFingerprint,
            LoadSourceContentFingerprint = payload.LoadSourceContentFingerprint,
            PlanDigest = payload.Fingerprint,
        };
        OwnedSaveRecoveryLease? checkpointLease = null;
        try
        {
            if (payload.ContinueOriginalReturn)
            {
                if (continuationSource is null)
                    throw new InvalidDataException("The exact continuation source lease is missing.");
                if (!_tickets.TryRegisterOriginalReturnContinuation(continuationSource, action.ActionId, true,
                        request.ConfirmationDigest, continuationSource.Fingerprint, DateTimeOffset.UtcNow,
                        out var registerRejection))
                    throw new InvalidDataException(registerRejection);
                checkpointLease = continuationSource.DetachSourceLease();
            }
            else
                checkpointLease = _tickets.OpenVerifiedCheckpointLease(current);
            _normalActions.NotifyFlightCheckpointReloadStartingOnMainThread(current);
            _sessions.ExpectNextSessionToBeLoadedFromFlightCheckpoint(current, checkpointLease,
                action.LoadSourceKind, payload.ContinueOriginalReturn ? action.ActionId : null);
            checkpointLease = null; // The session owns the read-only lease through native adoption.
            continuationSource?.Dispose();
            continuationSource = null;
        }
        catch (Exception exception)
        {
            checkpointLease?.Dispose();
            continuationSource?.Dispose();
            continuationSource = null;
            _sessions.CancelExpectedFlightCheckpointSession();
            if (payload.ContinueOriginalReturn)
                _tickets.TryCancelUndispatchedOriginalReturnContinuation(action.ActionId, payload.Fingerprint, out _);
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.ActionFailed,
                $"The exact checkpoint could not be armed before native dispatch ({exception.GetType().Name}); no native load was called.",
                false,
                "Keep the same checkpoint token, inspect local logs, and do not load another save."));
        }

        var result = new FlightCheckpointReloadResult
        {
            ActionId = action.ActionId,
            CheckpointId = current.CheckpointId,
            Accepted = true,
            IdempotentReplay = false,
            State = NormalActionStates.WaitingForGame,
            LoadSourceKind = action.LoadSourceKind,
            LoadSourceGameTick = action.LoadSourceGameTick,
            LoadSourceFileFingerprint = action.LoadSourceFileFingerprint,
            LoadSourceContentFingerprint = action.LoadSourceContentFingerprint,
        };
        if (!_idempotency.TryAdd(IdempotencyScope, request.IdempotencyKey, fingerprint, result))
        {
            _sessions.CancelExpectedFlightCheckpointSession();
            if (payload.ContinueOriginalReturn)
                _tickets.TryCancelUndispatchedOriginalReturnContinuation(action.ActionId, payload.Fingerprint, out _);
            return GameCallResult<FlightCheckpointReloadResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.IdempotencyCapacityExceeded,
                "The original checkpoint reload could not be registered before native dispatch; no native load was called.",
                false,
                "Inspect the original request and preserve the checkpoint; no native load was started."));
        }

        _actions[action.ActionId] = action;
        if (!_tickets.TryMarkReloadStarted(current.CheckpointId, action.ActionId, out var pendingRejection))
        {
            action.PreDispatchFailure = pendingRejection;
            result.Accepted = false;
            result.State = NormalActionStates.ActionFailed;
            _sessions.CancelExpectedFlightCheckpointSession();
            if (payload.ContinueOriginalReturn)
                _tickets.TryCancelUndispatchedOriginalReturnContinuation(action.ActionId, payload.Fingerprint, out _);
            return GameCallResult<FlightCheckpointReloadResult>.Succeeded(result);
        }
        action.DispatchEntered = true;
        try
        {
            DSPGame.StartGame(payload.ContinueOriginalReturn ? GameSave.LastExit : current.CheckpointSaveName);
        }
        catch (Exception exception)
        {
            action.DispatchOutcomeUnknown = true;
            action.UnknownReason = $"The original checkpoint load entered native dispatch and then threw ({exception.GetType().Name}); loading may have started. Reconcile only this action; never rekey or replay.";
            result.State = NormalActionStates.OutcomeUnknown;
            // Keep the exact source lease/expectation until native adoption, a
            // verified rejection, or the bounded wait. The durable pending marker
            // also fences fresh reloads after a process restart.
            _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
        }
        return GameCallResult<FlightCheckpointReloadResult>.Succeeded(result);
    }

    public bool TryGetActionResultOnMainThread(string actionId, out ActionResultSnapshot? result)
    {
        if (!_actions.TryGetValue(actionId, out var action))
        {
            result = null;
            return false;
        }

        if (action.CompletedSnapshot is not null)
        {
            result = action.ReturnOnlyTask is null ? action.CompletedSnapshot : CopyResult(action.CompletedSnapshot);
            return true;
        }

        var session = _sessions.CaptureOnMainThread();
        result = new ActionResultSnapshot
        {
            ActionId = action.ActionId,
            ActionKind = "reload-flight-checkpoint",
            State = action.DispatchOutcomeUnknown ? NormalActionStates.OutcomeUnknown : NormalActionStates.WaitingForGame,
            Terminal = false,
            Succeeded = false,
            FlightCheckpointId = action.Ticket.CheckpointId,
            FlightCheckpointReloadToken = action.Ticket.ReloadToken,
            FlightCheckpointGameTick = action.Ticket.SavedGameTick,
            IdempotencyKey = action.IdempotencyKey,
            Message = action.DispatchOutcomeUnknown ? action.UnknownReason
                : "DSP accepted the exact internally named pre-flight checkpoint; Spherewright is validating its reusable provenance proof.",
        };
        result.NativeFirstFailure = action.FirstFailure?.Copy();
        if (!action.DispatchEntered)
        {
            result.State = NormalActionStates.ActionFailed;
            result.Terminal = true;
            result.Message = action.PreDispatchFailure ?? "No native checkpoint load was dispatched.";
            return true;
        }
        if (session.GameLoaded
            && session.OwnedBySpherewright
            && string.Equals(session.SaveName, action.Ticket.OwnedSaveName, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(session.SessionId)
            && !string.Equals(session.SessionId, action.SourceSessionId, StringComparison.Ordinal)
            && session.CurrentSessionLoadedFromFlightCheckpoint
            && string.Equals(session.FlightCheckpointId, action.Ticket.CheckpointId, StringComparison.Ordinal)
            && session.LocalPlanetId == action.Ticket.OriginPlanetId
            && session.GameTick >= action.Ticket.SavedGameTick
            && (!action.ContinueOriginalReturn || OriginalContinuationSessionMatches(action, session)))
        {
            if (action.Ticket.ReloadPending
                && !_tickets.TryMarkReloadReconciled(action.Ticket.CheckpointId, action.ActionId, out var reconciliationRejection))
            {
                action.DispatchOutcomeUnknown = true;
                action.UnknownReason ??= reconciliationRejection
                    + " Preserve the original action; do not replay the native load.";
                result.State = NormalActionStates.OutcomeUnknown;
                result.Message = action.UnknownReason;
                _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
                if (action.ReturnOnlyTask is not null)
                {
                    RetainReturnOnlyMetadataFailure(action, result, session, "checkpoint_reload_reconciled", reconciliationRejection);
                    result.Message += " " + _sessions.PauseFailedReturnOnlyRecoveryOnMainThread(session.SessionId!,
                        action.Ticket.OwnedSaveName, action.Ticket.CheckpointId);
                }
                return true;
            }
            if (!action.ReturnOnlyAccountingReconciled
                && !_tickets.TryReconcileVoyagerRecovery(action.Ticket, out var journeyRejection, action.SourceGameTick))
            {
                action.DispatchOutcomeUnknown = true;
                action.UnknownReason ??= journeyRejection;
                result.State = NormalActionStates.OutcomeUnknown;
                result.Message = action.UnknownReason;
                _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
                if (action.ReturnOnlyTask is not null)
                {
                    RetainReturnOnlyMetadataFailure(action, result, session, "original_journey_reconciled", journeyRejection);
                    result.Message += " " + _sessions.PauseFailedReturnOnlyRecoveryOnMainThread(session.SessionId!,
                        action.Ticket.OwnedSaveName, action.Ticket.CheckpointId);
                }
                return true;
            }
            if (action.ContinueOriginalReturn && !action.ReturnOnlyAccountingReconciled
                && !_tickets.TryAdoptOriginalReturnContinuation(action.ActionId, session.SessionId!, session.GameTick!.Value,
                    session.FlightCheckpointLoadSourceKind!, session.FlightCheckpointLoadSourceGameTick!.Value,
                    session.FlightCheckpointLoadSourceFileFingerprint!, session.FlightCheckpointLoadSourceContentFingerprint!,
                    out var continuationRejection))
            {
                action.DispatchOutcomeUnknown = true;
                action.UnknownReason ??= continuationRejection;
                result.State = NormalActionStates.OutcomeUnknown;
                result.Message = action.UnknownReason;
                _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
                return true;
            }
            if (action.ContinueOriginalReturn && !action.ReturnOnlyAccountingReconciled)
            {
                action.ReturnOnlyAccountingReconciled = true;
                action.ReturnOnlyHealthStartedUtc ??= DateTimeOffset.UtcNow;
            }
            if (action.ReturnOnlyTask is not null && !action.ReturnOnlyAccountingReconciled && !_tickets.TryGrantRecoveredReturnOnlyTask(action.Ticket,
                action.ReturnOnlyTask, action.OriginalJourneyJson, action.ActionId, session.SessionId!, session.GameTick,
                DateTimeOffset.UtcNow, out var taskRejection, out var taskFailure))
            {
                action.DispatchOutcomeUnknown = true;
                action.UnknownReason ??= taskRejection;
                action.FirstFailure ??= taskFailure;
                result.NativeFirstFailure = action.FirstFailure?.Copy();
                result.State = NormalActionStates.OutcomeUnknown;
                result.Message = action.UnknownReason;
                _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
                result.Message += " " + _sessions.PauseFailedReturnOnlyRecoveryOnMainThread(session.SessionId!,
                    action.Ticket.OwnedSaveName, action.Ticket.CheckpointId);
                return true;
            }
            if (action.DispatchOutcomeUnknown && session.WriteQuarantineActionId == action.ActionId
                && !_sessions.TryClearQuarantineOnMainThread(action.ActionId, action.UnknownReason!, out var quarantineRejection))
            {
                action.DispatchOutcomeUnknown = true;
                action.UnknownReason = quarantineRejection ?? "The exact reload dispatch could not be reconciled for Native501 admission.";
                result.State = NormalActionStates.OutcomeUnknown;
                result.Message = action.UnknownReason;
                return true;
            }
            if (action.ReturnOnlyTask is not null || action.ContinueOriginalReturn)
            {
                action.ReturnOnlyAccountingReconciled = true;
                action.ReturnOnlyHealthStartedUtc ??= DateTimeOffset.UtcNow;
                if (!_sessions.RegisterCheckpointReturnAdoption(action.Ticket, action.ActionId, out var witnessRejection))
                {
                    action.FirstFailure ??= NativeResumeDecisionEvidence.UnobservedFailure(action.ContinueOriginalReturn
                            ? "original_return_checkpoint_witness_unproved" : "return_only_checkpoint_witness_unproved",
                        "checkpoint_idle_witness", session.GameTick, DateTimeOffset.UtcNow, witnessRejection);
                }
                if (action.FirstFailure is null
                    && !_normalActions.ObserveRecoveredReturnOnlyHealthOnMainThread(action.Ticket, action.ActionId, out var healthFailure))
                {
                    if (healthFailure is null)
                    {
                        if (DateTimeOffset.UtcNow - action.ReturnOnlyHealthStartedUtc.Value
                            <= TimeSpan.FromSeconds(NativeResumeContactPolicy.MaximumWallSeconds))
                        {
                            result.State = NormalActionStates.WaitingForGame;
                            result.Message = "Exact checkpoint identity, load source and accounting are adopted; waiting for the original Native501 idle/energy handoff. Health is not proved yet.";
                            return true;
                        }
                        healthFailure = NativeResumeDecisionEvidence.UnobservedFailure(action.ContinueOriginalReturn
                                ? "original_return_checkpoint_native501_not_observed" : "return_only_checkpoint_native501_not_observed",
                            "checkpoint_idle_observer_wait", session.GameTick, DateTimeOffset.UtcNow, "native501_observed");
                    }
                    action.FirstFailure = healthFailure.Copy();
                }
                if (action.FirstFailure is not null)
                {
                    result.NativeFirstFailure = action.FirstFailure.Copy();
                    result.State = NormalActionStates.ActionFailed; result.Terminal = true; result.Succeeded = false;
                    result.Message = "The exact checkpoint was loaded, but its Native health handoff failed: " + action.FirstFailure.Code;
                    _sessions.FinishCheckpointReturnHandoff(action.ActionId, action.FirstFailure);
                    _sessions.QuarantineWritesOnMainThread(action.ActionId, result.Message);
                    if (action.ContinueOriginalReturn)
                        _tickets.TryFinishOriginalReturnContinuation(action.ActionId, false, action.FirstFailure, session.GameTick, out _);
                    else
                        result.Message += " " + _sessions.PauseFailedReturnOnlyRecoveryOnMainThread(session.SessionId!,
                            action.Ticket.OwnedSaveName, action.Ticket.CheckpointId);
                    action.CompletedSnapshot = CopyResult(result);
                    return true;
                }
                if (action.ContinueOriginalReturn
                    && !_tickets.TryFinishOriginalReturnContinuation(action.ActionId, true, null, session.GameTick, out var finishRejection))
                {
                    action.DispatchOutcomeUnknown = true;
                    action.UnknownReason ??= finishRejection;
                    result.State = NormalActionStates.OutcomeUnknown;
                    result.Message = action.UnknownReason;
                    _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
                    return true;
                }
            }
            result.State = NormalActionStates.Completed;
            result.Terminal = true;
            result.Succeeded = true;
            result.SessionId = session.SessionId;
            result.PlanetId = session.LocalPlanetId;
            result.ReconciledFromOutcomeUnknown = action.DispatchOutcomeUnknown;
            result.ReconciledAtGameTick = action.DispatchOutcomeUnknown ? session.GameTick : null;
            result.Message = "The exact pre-flight checkpoint passed provenance checks and is ready to retry the same flight; the primary owned save was not replaced.";
            if (action.ContinueOriginalReturn)
                result.Message = "The exact fixed LastExit source and recovered return lineage were adopted; Native501 healthy idle/energy handoff is complete. Only the original home return and normal Save are in scope.";
            else if (action.ReturnOnlyTask is not null)
                result.Message = "The exact interrupted return checkpoint passed identity, conserved accounting and its Native501 idle/energy handoff. A separately confirmed finite task permits only the original-home return and normal Save.";
            action.CompletedSnapshot = action.ReturnOnlyTask is null && !action.ContinueOriginalReturn ? result : CopyResult(result);
        }
        else if (!string.IsNullOrWhiteSpace(_sessions.FlightCheckpointAdoptionError))
        {
            // A failed adoption check or bounded wait does not prove that the
            // original native dispatch never loaded. Keep the original action
            // pending rather than turn uncertainty into permission to retry.
            action.DispatchOutcomeUnknown = true;
            action.UnknownReason ??= _sessions.FlightCheckpointAdoptionError
                + " Reconcile only the original checkpoint action; do not rekey or replay.";
            result.State = NormalActionStates.OutcomeUnknown;
            result.Message = action.UnknownReason;
            _sessions.QuarantineWritesOnMainThread(action.ActionId, action.UnknownReason);
        }

        return true;
    }

    private static void RetainReturnOnlyMetadataFailure(ReloadAction action, ActionResultSnapshot result,
        SessionState session, string predicate, string detail)
    {
        var e = new NativeResumeDecisionEvidence("return_only_recovery_persistence", session.GameTick, DateTimeOffset.UtcNow, true);
        e.Number("new_tick_cap", action.ReturnOnlyTask!.MaximumGameTicks);
        e.Number("source_checkpoint_tick", action.Ticket.SavedGameTick);
        e.Require(predicate, null); // A persistence failure does not prove its final disk state.
        e.NotReached("new_task_granted", "native_return", "home_save");
        var cut = e.Failure(BridgeErrorCodes.ActionOutcomeUnknown);
        cut.Observations["persistence_result"] = detail;
        action.FirstFailure ??= cut;
        result.NativeFirstFailure = action.FirstFailure.Copy();
    }

    private Spherewright.Contracts.Players.NativeResumeFailureSnapshot? ValidateReturnOnlyTask(
        FlightCheckpointTicket ticket, VoyagerReturnOnlyRecoveryRequest? request, out string originalJourneyJson)
    {
        originalJourneyJson = "";
        if (request is null) return null;
        var now = DateTimeOffset.UtcNow;
        var invalid = VoyagerReturnOnlyRecoveryPolicy.RequestFailure(request, now);
        if (invalid is not null) return invalid;
        var session = _sessions.CaptureOnMainThread();
        var j = _tickets.VoyagerJourney;
        var e = new NativeResumeDecisionEvidence("return_only_checkpoint_binding", session.GameTick, now, true);
        e.Number("checkpoint_tick", ticket.SavedGameTick);
        e.Number("original_spent_ticks", j?.SpentGameTicks);
        e.Number("original_maximum_ticks", j?.MaximumGameTicks);
        e.Number("new_tick_cap", request.MaximumGameTicks);
        e.Number("new_wall_seconds_remaining", (request.DeadlineUtc - now).TotalSeconds);
        var checks = new (string Name, bool? Value)[] {
            ("idle_main_menu", !session.GameLoaded),
            ("exact_approved_checkpoint", FlightCheckpointStore.CheckpointMatchesReturnTask(ticket, request)),
            ("original_journey_observed", j is not null),
            ("original_return_leg", j?.ReturnLeg),
            ("original_interrupted_phase", j is null ? null : j.Phase == "return" || j.Phase == "recovery_required" || j.Phase == "outcome_unknown"),
            ("no_previous_return_only_grant", j is null ? null : j.ReturnOnlyTask is null),
            ("original_journey_checkpoint", j is null ? null : j.JourneyId == ticket.VoyagerJourneyId && j.ActiveCheckpointId == ticket.CheckpointId && j.ActiveActionId == ticket.LastAttemptActionId),
            ("original_home_direction", j is null ? null : j.HomePlanetId == ticket.DestinationPlanetId && j.HomeStarId == ticket.DestinationStarId && j.RemotePlanetId == ticket.OriginPlanetId && j.DestinationStarId == ticket.OriginStarId),
            ("original_owned_native", j is null ? null : j.OwnedSaveName == ticket.OwnedSaveName && j.GameVersion == ticket.GameVersion),
            ("native_launch_was_armed", ticket.NativeLaunchArmed),
        };
        e.NotReached(checks.Select(c => c.Name).ToArray());
        e.NotReached("native_load", "healthy_takeover", "native_return", "home_save");
        foreach (var check in checks)
            if (!e.Require(check.Name, check.Value)) return e.Failure(BridgeErrorCodes.StaleState);
        originalJourneyJson = PluginJson.Serialize(j);
        return null;
    }

    private bool TryValidateOriginalReturnReloadContext(FlightCheckpointTicket ticket, out string rejection)
    {
        rejection = "Original-return continuation can be prepared only from a ready idle main menu.";
        var session = _sessions.CaptureOnMainThread();
        if (session.GameLoaded || _tickets.HasUnreconciledReload) return false;
        var readiness = TestWorldCoordinator.ValidateMainMenuReady();
        if (readiness is not null) { rejection = readiness.Message; return false; }
        if (!_tickets.TryValidateCheckpointFile(ticket, out rejection)) return false;
        return _normalActions.CanReloadFlightCheckpointOnMainThread(ticket, out rejection);
    }

    private static BridgeError OriginalReturnContinuationError(
        Spherewright.Contracts.Players.NativeResumeFailureSnapshot? failure, string detail)
    {
        var error = BridgeError.Create(failure?.Code ?? BridgeErrorCodes.StaleState,
            "The exact original-return continuation could not be proved. " + detail,
            false,
            "Preserve the original failed action, return checkpoint, current resume ticket, Journal and save files. Do not load a different source.");
        error.NativeFirstFailure = failure;
        return error;
    }

    private static bool OriginalContinuationSessionMatches(ReloadAction action, SessionState session)
        => action.LoadSourceKind == "fixed_last_exit"
            && action.LoadSourceGameTick.HasValue
            && action.LoadSourceFileFingerprint is not null
            && action.LoadSourceContentFingerprint is not null
            && session.FlightCheckpointLoadSourceKind == action.LoadSourceKind
            && session.FlightCheckpointLoadSourceGameTick == action.LoadSourceGameTick
            && session.FlightCheckpointLoadSourceFileFingerprint == action.LoadSourceFileFingerprint
            && session.FlightCheckpointLoadSourceContentFingerprint == action.LoadSourceContentFingerprint;

    private static BridgeError ReturnOnlyError(Spherewright.Contracts.Players.NativeResumeFailureSnapshot failure)
    {
        var error = BridgeError.Create(failure.Code, "The fresh return-only recovery premise failed: " + failure.FirstFailedPredicate,
            false, "Preserve the original checkpoint, action and ledger. Do not load or renew the old task.");
        error.NativeFirstFailure = failure;
        return error;
    }

    private bool TryValidateReloadContext(FlightCheckpointTicket ticket, out string rejection)
    {
        if (!_tickets.TryValidateCheckpointFile(ticket, out rejection))
        {
            return false;
        }

        var session = _sessions.CaptureOnMainThread();
        if (session.GameLoaded)
        {
            if (!session.OwnedBySpherewright
                || !string.Equals(session.SaveName, ticket.OwnedSaveName, StringComparison.Ordinal))
            {
                rejection = "An active game may be replaced only by a checkpoint bound to that exact owned save.";
                return false;
            }

            if (!FlightCheckpointStore.IsRecoveryRequired(ticket))
            {
                rejection = "The bound flight has not reached a persisted recovery-required state.";
                return false;
            }

            if (!session.CurrentSessionLoadedFromFlightCheckpoint
                && !_normalActions.HasRecoveryRequiredFlightOnMainThread(ticket.CheckpointId))
            {
                rejection = "The current process has no terminal failed-flight evidence for this checkpoint.";
                return false;
            }
        }
        else
        {
            var readiness = TestWorldCoordinator.ValidateMainMenuReady();
            if (readiness is not null)
            {
                rejection = readiness.Message;
                return false;
            }

            if (!FlightCheckpointStore.IsRecoveryRequired(ticket)
                && !(FlightCheckpointStore.IsAttemptInFlight(ticket)
                     && !IsLiveDspProcess(ticket.SourceProcessId)))
            {
                rejection = "The checkpoint is neither recovery-required nor an interrupted in-flight attempt from a terminated DSP process.";
                return false;
            }
        }

        return _normalActions.CanReloadFlightCheckpointOnMainThread(ticket, out rejection);
    }

    private static bool IsLiveDspProcess(int processId)
    {
        try
        {
            using (var process = Process.GetProcessById(processId))
            {
                return !process.HasExited
                    && string.Equals(process.ProcessName, "DSPGAME", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception exception) when (
            exception is ArgumentException
            || exception is InvalidOperationException
            || exception is Win32Exception)
        {
            return false;
        }
    }

    private static ActionResultSnapshot CopyResult(ActionResultSnapshot result) =>
        PluginJson.Deserialize<ActionResultSnapshot>(PluginJson.Serialize(result))
            ?? throw new InvalidOperationException("A completed return recovery snapshot could not be copied.");

    private static FlightCheckpointReloadResult CloneAsReplay(FlightCheckpointReloadResult result) =>
        new FlightCheckpointReloadResult
        {
            ActionId = result.ActionId,
            CheckpointId = result.CheckpointId,
            Accepted = result.Accepted,
            IdempotentReplay = true,
            State = result.State,
            LoadSourceKind = result.LoadSourceKind,
            LoadSourceGameTick = result.LoadSourceGameTick,
            LoadSourceFileFingerprint = result.LoadSourceFileFingerprint,
            LoadSourceContentFingerprint = result.LoadSourceContentFingerprint,
        };

    private sealed class ReloadPlanPayload
    {
        public ReloadPlanPayload(FlightCheckpointTicket ticket, VoyagerReturnOnlyRecoveryRequest? returnOnlyTask = null,
            string originalJourneyJson = "", bool continueOriginalReturn = false,
            DateTimeOffset? returnContinuationDeadlineUtc = null, string? originalReturnSourceFingerprint = null,
            string expectedJourneyId = "", string expectedFlightActionId = "", string expectedCheckpointId = "",
            long? expectedCheckpointGameTick = null, string expectedCheckpointFileFingerprint = "",
            long? loadSourceGameTick = null, string? loadSourceFileFingerprint = null,
            string? loadSourceContentFingerprint = null, string? journalId = null,
            long? journalMinimumDurableThroughSequence = null, DateTimeOffset? originalVoyagerDeadlineUtc = null,
            long? originalSpentGameTicks = null, long? originalMaximumGameTicks = null,
            long? originalReturnReserveGameTicks = null)
        {
            Ticket = ticket;
            ReturnOnlyTask = returnOnlyTask is null ? null
                : PluginJson.Deserialize<VoyagerReturnOnlyRecoveryRequest>(PluginJson.Serialize(returnOnlyTask));
            OriginalJourneyJson = originalJourneyJson;
            ContinueOriginalReturn = continueOriginalReturn;
            ReturnContinuationDeadlineUtc = returnContinuationDeadlineUtc;
            OriginalReturnSourceFingerprint = originalReturnSourceFingerprint;
            ExpectedJourneyId = expectedJourneyId;
            ExpectedFlightActionId = expectedFlightActionId;
            ExpectedCheckpointId = expectedCheckpointId;
            ExpectedCheckpointGameTick = expectedCheckpointGameTick;
            ExpectedCheckpointFileFingerprint = expectedCheckpointFileFingerprint;
            LoadSourceGameTick = loadSourceGameTick;
            LoadSourceFileFingerprint = loadSourceFileFingerprint;
            LoadSourceContentFingerprint = loadSourceContentFingerprint;
            JournalId = journalId;
            JournalMinimumDurableThroughSequence = journalMinimumDurableThroughSequence;
            OriginalVoyagerDeadlineUtc = originalVoyagerDeadlineUtc;
            OriginalSpentGameTicks = originalSpentGameTicks;
            OriginalMaximumGameTicks = originalMaximumGameTicks;
            OriginalReturnReserveGameTicks = originalReturnReserveGameTicks;
            Fingerprint = CanonicalStateHash.Combine(
                "reload-flight-checkpoint",
                ticket.CheckpointId,
                ticket.ReloadToken,
                ticket.CheckpointSaveName,
                ticket.OwnedSaveName,
                ticket.SourceSessionId,
                ticket.SourceRevision,
                ticket.GameVersion,
                ticket.OriginPlanetId,
                ticket.DestinationPlanetId,
                ticket.OriginStarId,
                ticket.DestinationStarId,
                ticket.VoyagerJourneyId,
                ticket.NativeLaunchArmed,
                ticket.SavedGameTick,
                ticket.CheckpointFileFingerprint,
                ticket.LifecycleState,
                ticket.LastAttemptActionId,
                ticket.RecoveryRequiredAtGameTick,
                ticket.ReloadActionId,
                ticket.PlayerStateHash,
                ticket.StarSystemStateHash,
                ticket.IssuedAtUtc, PluginJson.Serialize(ReturnOnlyTask), OriginalJourneyJson,
                ContinueOriginalReturn, ReturnContinuationDeadlineUtc, OriginalReturnSourceFingerprint,
                ExpectedJourneyId, ExpectedFlightActionId, ExpectedCheckpointId, ExpectedCheckpointGameTick,
                ExpectedCheckpointFileFingerprint, LoadSourceGameTick, LoadSourceFileFingerprint,
                LoadSourceContentFingerprint, JournalId, JournalMinimumDurableThroughSequence,
                OriginalVoyagerDeadlineUtc, OriginalSpentGameTicks, OriginalMaximumGameTicks,
                OriginalReturnReserveGameTicks);
        }

        public FlightCheckpointTicket Ticket { get; }

        public string Fingerprint { get; }
        public VoyagerReturnOnlyRecoveryRequest? ReturnOnlyTask { get; }
        public string OriginalJourneyJson { get; }
        public bool ContinueOriginalReturn { get; }
        public DateTimeOffset? ReturnContinuationDeadlineUtc { get; }
        public string? OriginalReturnSourceFingerprint { get; }
        public string ExpectedJourneyId { get; }
        public string ExpectedFlightActionId { get; }
        public string ExpectedCheckpointId { get; }
        public long? ExpectedCheckpointGameTick { get; }
        public string ExpectedCheckpointFileFingerprint { get; }
        public long? LoadSourceGameTick { get; }
        public string? LoadSourceFileFingerprint { get; }
        public string? LoadSourceContentFingerprint { get; }
        public string? JournalId { get; }
        public long? JournalMinimumDurableThroughSequence { get; }
        public DateTimeOffset? OriginalVoyagerDeadlineUtc { get; }
        public long? OriginalSpentGameTicks { get; }
        public long? OriginalMaximumGameTicks { get; }
        public long? OriginalReturnReserveGameTicks { get; }
    }

    private sealed class ReloadAction
    {
        public string ActionId { get; set; } = string.Empty;

        public FlightCheckpointTicket Ticket { get; set; } = null!;

        public string? SourceSessionId { get; set; }
        public long? SourceGameTick { get; set; }
        public string IdempotencyKey { get; set; } = string.Empty;
        public bool DispatchEntered { get; set; }
        public bool DispatchOutcomeUnknown { get; set; }
        public string? UnknownReason { get; set; }
        public string? PreDispatchFailure { get; set; }
        public ActionResultSnapshot? CompletedSnapshot { get; set; }
        public VoyagerReturnOnlyRecoveryRequest? ReturnOnlyTask { get; set; }
        public string OriginalJourneyJson { get; set; } = "";
        public bool ContinueOriginalReturn { get; set; }
        public DateTimeOffset? ReturnContinuationDeadlineUtc { get; set; }
        public string LoadSourceKind { get; set; } = "flight_checkpoint";
        public long? LoadSourceGameTick { get; set; }
        public string? LoadSourceFileFingerprint { get; set; }
        public string? LoadSourceContentFingerprint { get; set; }
        public string? PlanDigest { get; set; }
        public Spherewright.Contracts.Players.NativeResumeFailureSnapshot? FirstFailure { get; set; }
        public bool ReturnOnlyAccountingReconciled { get; set; }
        public DateTimeOffset? ReturnOnlyHealthStartedUtc { get; set; }
    }
}
