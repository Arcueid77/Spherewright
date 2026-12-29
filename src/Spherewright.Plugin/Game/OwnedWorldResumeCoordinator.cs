using System.ComponentModel;
using System.Diagnostics;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.RuntimeDescriptor;

namespace Spherewright.Plugin.Game;

internal sealed partial class OwnedWorldResumeCoordinator
{
    private const string IdempotencyScope = "resume-owned-world";
    private readonly bool _writesConfigured;
    private readonly GameSessionTracker _sessions;
    private readonly OwnedWorldResumeTicketStore _tickets;
    private readonly PreparedPlanStore<OwnedWorldResumePlanPayload> _plans;
    private readonly IdempotencyCache<OwnedWorldResumeResult> _idempotency;
    private readonly Dictionary<string, OwnedWorldResumeAction> _actions =
        new Dictionary<string, OwnedWorldResumeAction>(StringComparer.Ordinal);

    public OwnedWorldResumeCoordinator(
        bool writesConfigured,
        int planLifetimeSeconds,
        int idempotencyRetentionMinutes,
        int idempotencyCapacity,
        GameSessionTracker sessions,
        OwnedWorldResumeTicketStore tickets)
    {
        _writesConfigured = writesConfigured;
        _sessions = sessions;
        _tickets = tickets;
        _plans = new PreparedPlanStore<OwnedWorldResumePlanPayload>(
            TimeSpan.FromSeconds(planLifetimeSeconds),
            4);
        _idempotency = new IdempotencyCache<OwnedWorldResumeResult>(
            idempotencyCapacity,
            TimeSpan.FromMinutes(idempotencyRetentionMinutes));
    }

    public GameCallResult<PreparedOwnedWorldResumePlan> PrepareOnMainThread(PrepareOwnedWorldResumeRequest request)
    {
        var requestError = OwnedWorldRecoveryPolicy.ValidateRequest(request);
        if (requestError is not null)
        {
            var invalid = BridgeError.Create(
                BridgeErrorCodes.InvalidRequest, requestError, false,
                "Use a supported explicit recovery mode. Reauthorization requires a fresh disclosure before confirmation; arbitrary save selection is unavailable.");
            if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery)
                invalid.NativeFirstFailure = VoyagerRemotePrimaryRecoveryPolicy.RequestFailure(request, DateTimeOffset.UtcNow);
            if (request.RecoveryMode == OwnedWorldResumeModes.ResumeReturnOnlyTask)
                invalid.NativeFirstFailure = VoyagerReturnOnlyContinuationPolicy.RequestFailure(request);
            return GameCallResult<PreparedOwnedWorldResumePlan>.Failed(invalid);
        }
        var readinessError = TestWorldCoordinator.ValidateMainMenuReady();
        if (readinessError is not null)
        {
            return GameCallResult<PreparedOwnedWorldResumePlan>.Failed(readinessError);
        }

        if (!TryGetTicket(request, request.ResumeToken, out var ticket, out var provenance,
                out var consumedSavedDataIdentity, out var consumedSavedDataAncestryFingerprint, out var ticketRejection)
            || ticket is null)
        {
            return GameCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.SessionNotOwned,
                ticketRejection,
                false,
                "Use only the one-time restartResumeToken issued for the exact quarantined Spherewright-owned session."));
        }

        if (!TryResolvePayload(ticket, request, provenance, consumedSavedDataIdentity,
                consumedSavedDataAncestryFingerprint,
                out var payload, out var lease, out var primaryLease, out var rejection))
        {
            var error = BridgeError.Create(
                BridgeErrorCodes.StaleState,
                rejection,
                false,
                "Keep the ticket and inspect the exact normal shutdown or latest healthy owned-save evidence.");
            if (request.RecoveryMode == OwnedWorldResumeModes.ContinueCompletedRemoteLastExit)
                error.NativeFirstFailure = _sessions.CompletedContinuationFailure;
            if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery)
                error.NativeFirstFailure = _sessions.RemotePrimaryRecoveryFailure;
            if (request.RecoveryMode == OwnedWorldResumeModes.ResumeReturnOnlyTask)
                error.NativeFirstFailure = _returnOnlyContinuationFailure?.Copy();
            if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeFailedLandingLastExit)
                error.NativeFirstFailure = _failedLandingSourceFailure?.Copy();
            return GameCallResult<PreparedOwnedWorldResumePlan>.Failed(error);
        }

        lease?.Dispose(); // Prepare never keeps a handle or starts loading.
        primaryLease?.Dispose();
        payload!.RemoteEvidence?.Dispose();
        payload.RemoteJournalLease?.Dispose();
        payload.RemoteCredentialLease?.Dispose();
        if (payload.Request.SurfaceRecoveryTarget is not null
            && !VoyagerSurfaceRecoveryPolicy.HasExactSavedSource(payload.RemoteEvidence?.RemotePrimaryRecovery == true,
                payload.RemoteEvidence?.CompletedSavedLandingAdmissionUsed == true,
                payload.RemoteEvidence?.SuccessfulOutboundSurfaceSourceUsed == true))
            return GameCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                "Surface recovery requires a completed saved landing admission or a no-loss saved successful outbound source.", false,
                "Retain the original action and use only a supported fresh owned-world recovery plan."));
        PreparedPlan<OwnedWorldResumePlanPayload> plan;
        try
        {
            plan = _plans.Add(payload!.Fingerprint, payload);
        }
        catch (InvalidOperationException)
        {
            return GameCallResult<PreparedOwnedWorldResumePlan>.Failed(BridgeError.Create(
                BridgeErrorCodes.ServerBusy,
                "Too many owned-world resume plans are active.",
                true,
                "Wait for old plans to expire, then prepare the one-time resume again."));
        }

        var blockers = new List<WriteBlocker>();
        if (payload!.RequiresConfirmation)
            blockers.Add(new WriteBlocker
            {
                Code = BridgeErrorCodes.UserConfirmationRequired,
                Message = payload.HomePrimaryDiscard || payload.ActiveFixedAutosaveRecovery || payload.PreapprovedExpiredAutosaveRecovery || payload.FailedRemoteReauthorization || payload.CompletedRemoteContinuation || payload.LegacyLocalMoveUnknown || payload.ReturnOnlyContinuation
                    ? "Verify this exact disclosed owned candidate is covered by explicit conversation authority; an existing matching grant needs no repeated question."
                    : "Display this plan's disclosure and wait for subsequent explicit conversation confirmation before commit.",
            });
        if (!_writesConfigured)
        {
            blockers.Add(new WriteBlocker
            {
                Code = BridgeErrorCodes.WritesDisabled,
                Message = "Owned-world resume is blocked because Safety.AllowWrites is false.",
            });
        }

        var completedHomeSaveEcho = payload.CompletedHomeSaveContinuation
            ?? payload.ClosedHomeSaveContinuation?.AsCompletedHomeSaveProofEcho();

        return GameCallResult<PreparedOwnedWorldResumePlan>.Succeeded(new PreparedOwnedWorldResumePlan
        {
            Prepared = true,
            PlanToken = plan.Token,
            ExpiresAtUtc = plan.ExpiresAtUtc,
            ExpectedPlanetId = payload.ExpectedPlanetId,
            MinimumGameTick = payload!.MinimumGameTick,
            RequiredProgressFloorGameTick = payload.RequiredProgressFloorGameTick,
            RecoveryMode = payload.Request.RecoveryMode,
            RecoveryEvidenceVersion = payload.ExactLastExitOpen ? OwnedLastExitOpenPolicy.EvidenceVersion
                : payload.SavedWorldOpenOnly ? OwnedSavedWorldOpenPolicy.EvidenceVersion
                : payload.HomePrimaryDiscard ? OwnedHomePrimaryDiscardPolicy.EvidenceVersion
                : payload.RemotePrimaryRecovery ? VoyagerRemotePrimaryRecoveryPolicy.EvidenceVersion
                : payload.CompletedRemoteContinuation ? VoyagerCompletedRemoteContinuationPolicy.EvidenceVersion
                : payload.FailedRemoteReauthorization ? VoyagerFailedRemoteReauthorizationPolicy.EvidenceVersion
                : payload.RemoteContinuation ? VoyagerRemoteResumePolicy.EvidenceVersion
                : payload.VersionChangedPrimary ? OwnedWorldPrimaryMigrationPolicy.EvidenceVersionFor(ticket.GameVersion, _tickets.CurrentGameVersion)
                : payload.FixedAutosaveRecovery ? OwnedWorldAutosaveRecoveryPolicy.EvidenceVersionFor(payload.Request.RecoveryMode)
                : payload.Reauthorizing ? OwnedWorldReauthorizationPolicy.EvidenceVersion
                : payload.VerifiedRecovery ? OwnedWorldRecoveryPolicy.EvidenceVersion : 0,
            CandidateGameTick = payload.VerifiedRecovery || payload.RequiresConfirmation ? payload.MinimumGameTick : (long?)null,
            SuccessfulFlightWitnessRetiredAtGameTick = payload.RemoteEvidence?.SuccessfulFlightWitnessRetiredAtGameTick,
            OriginalJourneyDeadlineUtc = payload.RemoteEvidence?.Journey.DeadlineUtc,
            EffectiveRecoveryDeadlineUtc = payload.RemoteEvidence?.RecoveryProposal?.DeadlineUtc,
            RecoveryScope = payload.ReturnOnlyContinuation ? VoyagerReturnOnlyContinuationPolicy.Scope
                : payload.RemoteEvidence?.RecoveryProposal?.Scope ?? payload.Request.RecoveryScope,
            MaximumChargeGameTicks = payload.RemoteEvidence?.RecoveryProposal?.MaximumChargeGameTicks ?? payload.Request.MaximumChargeGameTicks,
            MaximumChargeWallSeconds = payload.RemoteEvidence?.RecoveryProposal?.MaximumChargeWallSeconds ?? payload.Request.MaximumChargeWallSeconds,
            AdditionalVoyagerGameTicks = payload.RemoteEvidence?.RecoveryProposal?.AdditionalVoyagerGameTicks ?? 0,
            CompletedHomeSaveContinuationUsed = completedHomeSaveEcho is not null,
            CompletedHomeSaveJourneyId = completedHomeSaveEcho?.JourneyId ?? string.Empty,
            CompletedHomeSaveReturnActionId = completedHomeSaveEcho?.ReturnActionId ?? string.Empty,
            CompletedHomeSaveOriginalFailedActionId = completedHomeSaveEcho?.OriginalFailedActionId ?? string.Empty,
            CompletedHomeSaveNativeContinuationActionId = completedHomeSaveEcho?.NativeContinuationActionId ?? string.Empty,
            CompletedHomeSaveCheckpointId = completedHomeSaveEcho?.CheckpointId ?? string.Empty,
            CompletedHomeSaveCheckpointGameTick = completedHomeSaveEcho?.CheckpointGameTick,
            CompletedHomeSaveNativeHealthVerifiedGameTick = completedHomeSaveEcho?.NativeHealthVerifiedGameTick,
            CompletedHomeSaveLastAttemptStartedGameTick = completedHomeSaveEcho?.LastAttemptStartedGameTick,
            CompletedHomeSaveSuccessfulFlightGameTick = completedHomeSaveEcho?.SuccessfulFlightGameTick,
            CompletedHomeSaveLastLandedGameTick = completedHomeSaveEcho?.LastLandedGameTick,
            CompletedHomeSaveSourceFileFingerprint = completedHomeSaveEcho?.SourceFileFingerprint ?? string.Empty,
            CompletedHomeSaveSourceContentFingerprint = completedHomeSaveEcho?.SourceContentFingerprint ?? string.Empty,
            ClosedHomeSaveContinuationUsed = payload.ClosedHomeSaveContinuation is not null,
            ClosedHomeSaveJourneyId = payload.ClosedHomeSaveContinuation?.JourneyId ?? string.Empty,
            ClosedHomeSaveCompletedSaveActionId = payload.ClosedHomeSaveContinuation?.CompletedSaveActionId ?? string.Empty,
            ClosedHomeSaveCompletedSaveGameTick = payload.ClosedHomeSaveContinuation?.CompletedSaveGameTick,
            ClosedHomeSaveCompletedSaveFingerprint = payload.ClosedHomeSaveContinuation?.CompletedSaveFingerprint ?? string.Empty,
            ClosedHomeSavePriorOpenActionId = payload.ClosedHomeSaveContinuation?.PriorOpenActionId ?? string.Empty,
            ClosedHomeSaveCheckpointId = payload.ClosedHomeSaveContinuation?.CheckpointId ?? string.Empty,
            ClosedHomeSaveCheckpointGameTick = payload.ClosedHomeSaveContinuation?.CheckpointGameTick,
            ClosedHomeSaveLastLandedGameTick = payload.ClosedHomeSaveContinuation?.LastLandedGameTick,
            ClosedHomeSaveOriginalTicketMinimumGameTick = payload.ClosedHomeSaveContinuation?.OriginalTicketMinimumGameTick,
            ClosedHomeSaveJournalId = payload.ClosedHomeSaveContinuation?.JournalId ?? string.Empty,
            ClosedHomeSaveJournalMinimumDurableThroughSequence = payload.ClosedHomeSaveContinuation?.JournalMinimumDurableThroughSequence,
            ClosedHomeSaveSourceFileFingerprint = payload.ClosedHomeSaveContinuation?.SourceFileFingerprint ?? string.Empty,
            ClosedHomeSaveSourceContentFingerprint = payload.ClosedHomeSaveContinuation?.SourceContentFingerprint ?? string.Empty,
            ClosedHomeSaveCurrentPrimaryGameTick = payload.ClosedHomeSaveContinuation?.CurrentPrimaryGameTick,
            ClosedHomeSaveCurrentPrimaryFileFingerprint = payload.ClosedHomeSaveContinuation?.CurrentPrimaryFileFingerprint ?? string.Empty,
            SurfaceRecoveryTarget = VoyagerSurfaceRecoveryPolicy.CopyTarget(payload.Request.SurfaceRecoveryTarget),
            SurfaceRecoveryExpectedSourceGameTick = payload.Request.SurfaceRecoveryExpectedSourceGameTick,
            RenamedLastExitIdentityRestorationPlanned = payload.RemoteEvidence?.RenamedLastExitIdentityRestoration == true,
            ExpectedRenamedLastExitContentHash = payload.Request.ExpectedRenamedLastExitContentHash,
            SurfaceRecoveryMaximumWorkGameTicks = payload.Request.SurfaceRecoveryTarget is null ? 0 : VoyagerSurfaceRecoveryPolicy.MaximumWorkGameTicks,
            SurfaceRecoveryMaximumWallSeconds = payload.Request.SurfaceRecoveryTarget is null ? 0d : VoyagerSurfaceRecoveryPolicy.MaximumWallSeconds,
            OriginalJourneyMaximumGameTicks = payload.RemoteEvidence?.Journey.MaximumGameTicks,
            EffectiveJourneyMaximumGameTicks = payload.RemoteEvidence is { } budgetEvidence
                ? VoyagerRecoveryWindowPolicy.EffectiveMaximumGameTicks(budgetEvidence.Journey.MaximumGameTicks, budgetEvidence.RecoveryProposal) : null,
            NativeChargeFeasibilityRequiresFreshCapture = !payload.CompletedRemoteContinuation && !payload.ReturnOnlyContinuation
                && payload.RemoteEvidence?.RecoveryProposal is not null,
            PriorFailedResumeProvenanceUsed = payload.RemoteEvidence?.PriorConsumedResumeTokenHash is not null,
            PriorFailedResumeV2ProvenanceUsed = payload.RemoteEvidence?.PriorV2ProvenanceUsed == true,
            PriorFailedResumeV3ProvenanceUsed = payload.RemoteEvidence?.PriorV3ProvenanceUsed == true,
            PriorActionTerminalFailureAttested = (payload.FailedLandingRecovery || payload.FailedRemoteReauthorization || payload.RemoteEvidence?.PriorConsumedResumeTokenHash is not null)
                && payload.Request.PriorActionKnownTerminalFailed == true,
            FailedRemoteLastExitReauthorizationUsed = payload.RemoteEvidence?.FailedRemoteLastExitReauthorization == true,
            CompletedRemoteLastExitContinuationUsed = payload.CompletedRemoteContinuation,
            RemotePrimaryRecoveryAuthorizationUsed = payload.RemotePrimaryRecovery,
            FailedLandingRecoveryAuthorizationUsed = payload.FailedLandingRecovery,
            CompletedSavedLandingAdmissionUsed = payload.RemoteEvidence?.CompletedSavedLandingAdmissionUsed == true,
            SuccessfulOutboundSurfaceSourceUsed = payload.RemoteEvidence?.SuccessfulOutboundSurfaceSourceUsed == true,
            SavedLandingAccountingAnchorGameTick = payload.RemoteEvidence?.FailedLandingAccountingAnchorGameTick,
            OriginalFailedFlightActionId = payload.FailedLandingRecovery || payload.RemoteEvidence?.CompletedSavedLandingAdmissionUsed == true
                ? payload.RemoteEvidence!.Journey.ActiveActionId : string.Empty,
            PriorActionTerminalCompletionAttested = payload.CompletedRemoteContinuation && payload.Request.PriorActionKnownTerminalCompleted == true,
            NewChargingProhibited = payload.SavedWorldOpenOnly || payload.HomePrimaryDiscard || payload.CompletedRemoteContinuation || payload.ReturnOnlyContinuation,
            ReturnOnlyContinuation = payload.RemoteEvidence?.ReturnOnlySource is { } returnSource
                ? new ReturnOnlyContinuationPreview {
                    OriginalTaskId=returnSource.Journey.ReturnOnlyTask!.TaskId,
                    SourceGameTick=returnSource.Source.Prefix.GameTick,
                    OriginalMaximumGameTicks=returnSource.Journey.ReturnOnlyTask.MaximumGameTicks,
                    RemainingGameTicks=returnSource.RemainingGameTicks,
                    OriginalDeadlineUtc=returnSource.Journey.ReturnOnlyTask.DeadlineUtc,
                    EffectiveDeadlineUtc=returnSource.DeadlineUtc,NewWallAuthorityRequired=returnSource.RequiresNewWallAuthority,
                } : null,
            OpensSavedWorldOnly = payload.SavedWorldOpenOnly,
            OpensExactLastExitOnly = payload.ExactLastExitOpen,
            PreviousAutomationRemainsStopped = payload.SavedWorldOpenOnly,
            DiscardedUnstoredProgressGameTicks = payload.SavedWorldOpenOnly || payload.HomePrimaryDiscard || payload.RemotePrimaryRecovery
                ? Math.Max(0, payload.SavedOpenKnownProgressTick - payload.MinimumGameTick) : (long?)null,
            ConservedObservedProgressDebitGameTicks = payload.RemotePrimaryRecovery && payload.RemoteEvidence?.KnownPrimaryProgressTick is { } floor
                ? Math.Max(0, floor - payload.MinimumGameTick) : (long?)null,
            InheritedWindowConfirmedAtUtc = payload.RemoteEvidence?.InheritedWindowConfirmedAtUtc,
            RemoteRecoveryContextFingerprint = payload.RemoteEvidence?.RemoteRecoveryContextFingerprint ?? string.Empty,
            LegacyLocalMoveUnknownProvenanceUsed = payload.LegacyLocalMoveUnknown,
            LegacyLocalMoveUnknownEvidenceHash = payload.RemoteEvidence?.LegacyLocalMoveUnknownEvidenceHash ?? string.Empty,
            LegacyLocalMoveUnknownKindCallerAttested = payload.LegacyLocalMoveUnknown,
            ExactEmbeddedIdentityVerified = payload.VerifiedRecovery || payload.RequiresConfirmation,
            ExactNativeWorldIdentityVerified = payload.ActiveFixedAutosaveRecovery,
            UserConfirmationRequired = payload.RequiresConfirmation,
            SourceGameVersion = ticket.GameVersion,
            TargetGameVersion = _tickets.CurrentGameVersion,
            TrialGameVersion = _tickets.Admission.IsTrial ? _tickets.CurrentGameVersion : null,
            ConfirmationPrompt = (payload.RemoteEvidence?.RenamedLastExitIdentityRestoration == true
                ? "The exact fixed LastExit was normally saved under a different name. Its full-file hash, Native world-creation identity and current tick match the selected owned world; after the exact native load, the original managed name is restored in memory before adoption. The user-named save and original action outcome remain unchanged. " : string.Empty)
                + (payload.Request.SurfaceRecoveryTarget is { } surfaceTarget
                ? $"This NEW resume task may issue one normal Native Move toward ({surfaceTarget.X}, {surfaceTarget.Y}, {surfaceTarget.Z}), at most600 work ticks/20 wall seconds inside the original budget, after fresh Native landing and cost proof. It does not replay or change any old unknown Move. General work requires strict grounded Walk and zero physical tails; exact Native-paused preservation remains separately available. " : string.Empty)
                + (payload.RemoteEvidence?.SuccessfulOutboundSurfaceSourceUsed == true
                ? $"The separately bound source is a no-loss saved remote world after a proved successful outbound, not a completed failed-landing admission. Its Native file tick must equal the caller-observed boundary {payload.Request.SurfaceRecoveryExpectedSourceGameTick}; the caller's earlier live observation is not authenticated by this file check. The saved source alone proves neither dry ground nor the prior unknown Move's outcome. " : string.Empty)
                + (payload.RemoteEvidence?.SuccessfulFlightWitnessRetiredAtGameTick is { } coveredTick
                ? $"The original successful-flight checkpoint was retired by primary coverage at tick {coveredTick}. It is a bound historical witness only and will never be loaded. " : string.Empty)
                + (payload.RemotePrimaryRecovery && payload.Request.AdditionalVoyagerGameTicks > 0
                ? $"Separately authorize {payload.Request.AdditionalVoyagerGameTicks} additional game ticks above the original {payload.RemoteEvidence!.Journey.MaximumGameTicks}-tick journey cap. This addition is not stacked with a previous proposal; all observed spent time stays charged, the original deadline and cap remain recorded, and return ticks, energy and warpers stay reserved. " : string.Empty)
                + (payload.RemotePrimaryRecovery && payload.RemoteEvidence?.CompletedSavedLandingAdmissionUsed == true
                ? $"Review the exact complete current owned {payload.ResumeSource} save at tick {payload.MinimumGameTick}. Its separate completed saved-landing admission and covering primary prove the current boundary; the original outbound remains failed. This NEW finite authorization preserves all original budgets and observed time. No successful-flight witness, old action replay or checkpoint rollback is claimed. "
                : payload.RemotePrimaryRecovery
                ? $"Review the exact complete current owned {payload.ResumeSource} save at tick {payload.MinimumGameTick}. This is a NEW finite automation authorization, not ordinary file opening or continuation of an old action. Known progress floor: {payload.SavedOpenKnownProgressTick}; explicitly discarded progress: {Math.Max(0, payload.SavedOpenKnownProgressTick - payload.MinimumGameTick)} ticks. Total conserved observed-time debit: {Math.Max(0, payload.RemoteEvidence!.KnownPrimaryProgressTick!.Value - payload.MinimumGameTick)} ticks, including any previous approved loss. Historical completed/failed/unknown outcomes and every old consumption record remain unchanged. Native initialization, projection, contact, any permitted natural charging and strict healthy takeover must all succeed. "
                : payload.LegacyLocalMoveUnknown
                ? VoyagerLegacyLocalMoveUnknownPolicy.Disclosure + " "
                : payload.CompletedRemoteContinuation
                ? "The caller attests that the immediately prior resume was observed known terminally completed, not failed or unknown. Consumed replicas are authorization evidence, not a Native outcome certificate. This attempt inherits the identical absolute recovery window and its original clock origin; it cannot add a charging phase or renew any cap. "
                : payload.FailedRemoteReauthorization
                ? $"Review this fixed LastExit at tick {payload.MinimumGameTick} and the exact owner-supplied current context fingerprint. This is new explicit authority for the current zero-progress remote context, not an opening or extension of an old authorization. The caller attests only that the immediately prior action was observed known terminally failed; its two consumed records are not a Native outcome certificate. No ancestor is followed. "
                : payload.RemoteEvidence?.PriorConsumedResumeTokenHash is not null
                ? "The caller attests that the exact prior resume action was observed terminally failed without an unknown outcome. The fixed consumed records prove authorization/provenance, not a durable Native action outcome. This is one compatibility hop only; the old proposal is proof-only and grants no execution or renewed budget. " : string.Empty)
                + (payload.FailedLandingRecovery
                ? $"Authorize a NEW Native safety admission from the exact complete LastExit at tick {payload.MinimumGameTick}, on planet {payload.ExpectedPlanetId}. The original outbound remains terminally failed; no old successful-flight or landing witness is claimed. All observed time remains charged against the original cap and return reserve. Only the disclosed finite recovery window and bounded natural charging apply; fresh initialization/contact/strict501 admission and a covering normal Save must succeed. No checkpoint rollback or old action replay."
                : payload.ReturnOnlyContinuation && payload.RemoteEvidence?.ReturnOnlySource is { } returnSourceDisclosure
                ? $"Resume only the existing return-only task from the exact current LastExit at tick {payload.MinimumGameTick}. Remaining original tick allowance: {returnSourceDisclosure.RemainingGameTicks}; no ticks, energy, items or charging are granted. Original task deadline: {returnSourceDisclosure.Journey.ReturnOnlyTask!.DeadlineUtc:O}; effective wall deadline: {returnSourceDisclosure.DeadlineUtc:O}. A proposed new wall window requires new explicit owner authority and this digest confirmation. Historical completed/failed/unknown results and consumed records remain unchanged. The checkpoint is proof-only and will not load. Native initialization/contact and fresh strict idle must succeed before normal Save and the original-home return; failure pauses and ends this attempt."
                : payload.CompletedRemoteContinuation && payload.RemoteEvidence?.RecoveryProposal is { } inheritedWindow
                ? $"Review the same absolute deadline {inheritedWindow.DeadlineUtc:O} and original window origin {payload.RemoteEvidence.InheritedWindowConfirmedAtUtc:O}. Strict funded first-frame/contact admission remains mandatory, without new charging. If either original window or return reserve is exhausted, do not load; this disclosure is not new budget authority."
                : payload.RemoteEvidence?.RecoveryProposal is { } recoveryWindow
                ? $"Confirm one finite attempt to continue the original bounded task until {recoveryWindow.DeadlineUtc:O}. The original deadline {payload.RemoteEvidence.Journey.DeadlineUtc:O} and original tick cap remain recorded. Only a separately disclosed addition changes this attempt's effective tick cap; spent time, return ticks, energy and warpers remain charged/reserved. Natural charging is capped at {recoveryWindow.MaximumChargeGameTicks} game ticks / {recoveryWindow.MaximumChargeWallSeconds} wall seconds within the five-minute adoption lease; Native P/g and feasibility remain unknown until fresh capture. No promised admission or flight, automatic renewal, checkpoint load or Resume of isolated RAM."
                : payload.RemoteContinuation
                ? "Confirm this exact fixed LastExit candidate after reviewing its disclosed tick and full-file proof. It retains the original successful flight, Journal and unchanged journey deadline/reserves; it does not load the successful pre-flight checkpoint."
                : payload.ClosedHomeSaveContinuation is { } closedHomeSavePrompt
                ? $"Open the exact fixed LastExit at tick {payload.MinimumGameTick} for one fresh, explicitly confirmed ordinary Home Save. The existing Journey is already completed; its earlier successful Save, return checkpoint and original Journal are proof-only and will not load. Preserve all ticket, action, history and budget records; no task, flight, charge or extra ticks are granted."
                : payload.CompletedHomeSaveContinuation is { } completedHomeSavePrompt
                ? $"Open the exact fixed LastExit at tick {payload.MinimumGameTick} only to close the durably completed return to home planet {completedHomeSavePrompt.HomePlanetId}. The successful return and pre-flight checkpoint are proof-only and will not load. After Native pauses at this exact source and the original Journal is confirmed, the only permitted write is one ordinary Home Save. No task, flight, charge or extra ticks are granted."
                : payload.SavedWorldOpenOnly
                ? $"Open only the exact complete owned {payload.ResumeSource} at tick {payload.MinimumGameTick}, pausing at Native load completion. Discarded progress: {Math.Max(0, payload.SavedOpenKnownProgressTick - payload.MinimumGameTick)} ticks, from known floor {payload.SavedOpenKnownProgressTick}. Existing applicable conversation authority may cover this exact disclosed choice. Old automation remains stopped; no automatic Save, Resume, charging, flight, task renewal or action replay."
                : payload.HomePrimaryDiscard
                ? $"Load the latest protected Home primary at tick {payload.MinimumGameTick} and start a fresh ordinary owned session after discarding {payload.SavedOpenKnownProgressTick - payload.MinimumGameTick} observed ticks. Confirm only the owner's exact discard and continuation grant. The original quarantined action and all travel records are retained."
                : payload.VersionChangedPrimary ? OwnedWorldPrimaryMigrationPolicy.ConfirmationPromptFor(ticket.GameVersion, _tickets.CurrentGameVersion)
                : payload.FixedAutosaveRecovery ? OwnedWorldAutosaveRecoveryPolicy.ConfirmationPromptFor(payload.Request.RecoveryMode,
                    _tickets.Admission.IsTrial ? _tickets.CurrentGameVersion : null)
                : payload.Reauthorizing ? OwnedWorldReauthorizationPolicy.ConfirmationPrompt : string.Empty),
            ConfirmationDigest = payload.RequiresConfirmation ? payload.Fingerprint : string.Empty,
            CommitAllowedNow = blockers.Count == 0,
            CommitBlockers = blockers,
            CompletionCondition = payload.ClosedHomeSaveContinuation is not null
                ? "The exact current LastExit, original healthy-ticket lineage, completed Journey, retired return checkpoint and Journal are independently revalidated. Native opens paused at home. Only one ordinary Home Save is permitted; after its exact full-file readback, the saved-open quarantine is closed and a current-tick healthy restart credential is issued. No Journey fields, flight actions, budgets or historical Save proof are rewritten."
                : payload.CompletedHomeSaveContinuation is not null
                ? "The exact fixed LastExit covering the successful home landing and its original Journal are revalidated. Native opens paused. Only one ordinary Home Save at the home planet may close the existing journey and issue a current-tick healthy restart credential; no flight checkpoint, old action or budget is replayed."
                : payload.FailedLandingRecovery
                ? "The exact saved failed-landing boundary and original Journal are adopted into a new session. Fresh Native initialization/contact/strict501 idle control and conserved accounting are proved, followed by a covering normal primary Save and renewed credential. The old outbound failure remains failed."
                : payload.ReturnOnlyContinuation
                ? "The exact current saved boundary and original return-only task are adopted; the original Native initialization/contact/idle chain proves control before a normal Save. Only the original-home return, cancellation and normal Save are permitted; old outcomes, tick grants and original deadlines remain unchanged."
                : payload.SavedWorldOpenOnly
                ? "Exact owned source and durable Journal verified; Native load completed and paused at the saved tick. Reads are available; generic automated writes remain blocked. Opening does not change any original task result, Journey, spent amount or deadline, and does not resave the world."
                : payload.HomePrimaryDiscard
                ? "The exact same-Native Home primary and original Journal are adopted into a fresh owned session. An ordinary Save and renewed healthy credential confirm readiness for fresh actions."
                : payload.RemotePrimaryRecovery && payload.RemoteEvidence?.CompletedSavedLandingAdmissionUsed == true
                ? "The exact saved world, Journal and separate healthy landing admission are revalidated under new finite authority. Fresh Native contact/idle control, conserved accounting and a covering normal Save are required; the original outbound failure remains failed."
                : payload.RemotePrimaryRecovery && payload.RemoteEvidence?.SuccessfulOutboundSurfaceSourceUsed == true
                ? "The exact no-loss saved remote world, successful outbound and Journal are revalidated under new finite authority. A distinct bounded surface task, fresh Native contact/strict idle, conserved accounting and a covering normal Save are required; no prior Move outcome is claimed or replayed."
                : payload.RemotePrimaryRecovery
                ? "Only the exact complete current primary may load after new finite authorization and this disclosure's digest confirmation. Original Journey/Journal/successful-outbound evidence and any matching LastExit are held; old outcomes remain unchanged. Discarded observed progress remains charged against the original finite ticks. Existing Native initialization, first-frame, contact, charge, strict idle and 2P/13P gates remain; healthy takeover, conservative debit persistence, normal primary Save and a matching fresh credential are all required for success. No old action or checkpoint is replayed."
                : payload.LegacyLocalMoveUnknown
                ? "Only this exact fixed LastExit and immutable caller-attested legacy local-Move capture may proceed under the disclosed authority and digest. Original outcome_unknown remains unknown; the raw hash is not Native authentication. Current source/primary/checkpoint/Journal and active credentials are rechecked before durable consumption. The existing first-frame and strict501 ground/scene/energy handoff still decides admission, without successful-checkpoint loading, isolated-RAM Resume, renewed ticks or rewritten original deadlines."
                : payload.CompletedRemoteContinuation
                ? "Only the exact fixed LastExit/current primary/Journal and immediate consumed authorization may continue after the disclosed confirmation. The prior completed result remains completed; no charging phase or deadline/cap renewal is permitted. Fresh strict Native contact/idle admission, normal save and a renewed credential are required. Exhausted authority rejects before Load."
                : payload.FailedRemoteReauthorization
                ? "Only the disclosed zero-progress fixed LastExit and independently supplied exact current-context fingerprint may load under applicable explicit authority and this plan's digest. The immediate consumed pair proves prior authorization, not its Native terminal outcome. Active credentials are durably consumed once; original ticks, elapsed accounting, energy/warper floors and checkpoint remain unchanged. Original strict contact/first-frame/2P/13P gates still apply. Normal owned primary save and a matching renewed credential are required for success; no replay or automatic renewal."
                : payload.RemoteEvidence?.RecoveryProposal is not null
                ? "Only this fixed LastExit, exact immutable one-shot UTC authorization and original task limits may continue after subsequent explicit confirmation. Native guarded charging remains pending until full original strict13 idle admission; the original return core minimum remains an independent fresh return-flight gate. Fresh positive route proof precedes flight. A failed attempt pauses and cannot rekey or renew."
                : payload.RemoteContinuation
                ? $"Only the fixed LastExit at tick {payload.MinimumGameTick} may continue this exact quarantined remote journey after subsequent explicit confirmation of this disclosure. Source, current primary, original successful checkpoint and Journal are held and rechecked. The old credential is durably consumed before normal loading; ownership and Journal confirmation precede a new strict idle owner and any normal primary resave. No automatic Resume, checkpoint rollback, renewed budget or deadline."
                : payload.VersionChangedPrimary
                ? $"Only the exact active-credential owned primary at the recorded tick may migrate from {ticket.GameVersion} to {_tickets.CurrentGameVersion} after subsequent explicit confirmation of this disclosure. Unchanged ticket replicas, full primary evidence and original durable Journal are rechecked and held read-only. Provenance is durably consumed before loading; the exact transition preserves Journal origin/history before normal primary resave and a target-version credential. No expiry edits, alternate source, fallback or replay."
                : payload.FixedAutosaveRecovery
                ? "Only the fixed native AutoSave0 at this exact verified tick may load under explicit conversation authority for this candidate. Identity, known progress floor, current version, file evidence and original Journal are rechecked; protected provenance is durably consumed before loading without editing expiry. Adoption and Journal continuity precede normal save to the original owned primary and a fresh credential. No fallback, slot selection or replay after interruption."
                : payload.Reauthorizing
                ? "Only the exact primary and original Journal at this checkpoint may continue after subsequent explicit consent. Commit revalidates all evidence, consumes expired provenance before loading, and normal save alone issues a fresh credential. No fallback or import."
                : payload.VerifiedRecovery
                ? "Only the explicitly approved fixed LastExit may load: exact embedded identity, current version, peaceful mode, durable Journal, full-file evidence and the candidate tick are bound and rechecked; no fallback. Adoption must cover the candidate tick before normal primary resave."
                : string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
                ? "A healthy planned restart loads only the exact primary owned save named inside the protected ticket after its header proves the minimum game tick and its protected per-save journal proves the ticket's durable checkpoint; adoption still requires the embedded high-entropy owned name, planet, and peaceful mode. Sandbox state and resource multiplier are preserved and reported but do not gate adoption."
                : "Quarantine recovery loads only the fresh fixed LastExit slot after its header proves the minimum game tick and its protected per-save journal proves the ticket's durable checkpoint; adoption still requires the embedded high-entropy owned name, planet, and peaceful mode. Sandbox state and resource multiplier are preserved and reported but do not gate adoption.",
        });
    }

    public GameCallResult<OwnedWorldResumeResult> CommitOnMainThread(CommitOwnedWorldResumeRequest request)
    {
        if (!Guid.TryParse(request.IdempotencyKey, out _))
        {
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.InvalidRequest,
                "A UUID idempotency key is required.",
                false,
                "Generate one UUID and reuse it for retries of this exact resume commit."));
        }

        var fingerprint = CanonicalStateHash.Combine("commit-resume-owned-world", request.PlanToken,
            request.UserConfirmedInConversation, request.ConfirmationDigest);
        if (_idempotency.TryGet(
            IdempotencyScope,
            request.IdempotencyKey,
            fingerprint,
            out var replay,
            out var conflict))
        {
            return GameCallResult<OwnedWorldResumeResult>.Succeeded(CloneAsReplay(replay!));
        }

        if (conflict)
        {
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.IdempotencyConflict,
                "The idempotency key is already bound to a different owned-world resume request.",
                false,
                "Reuse it only for the original resume commit."));
        }

        if (!_writesConfigured)
        {
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.WritesDisabled,
                "Owned-world resume is blocked because Safety.AllowWrites is false.",
                false,
                "Enable writes, restart DSP at the main menu, and prepare the one-time resume again."));
        }

        if (!_idempotency.HasCapacity(IdempotencyScope))
        {
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.IdempotencyCapacityExceeded,
                "The idempotency cache has no capacity for another owned-world resume action.",
                false,
                "Restart the Plugin at the main menu before preparing the one-time resume again; no LastExit load was started."));
        }

        if (!_plans.TryTake(request.PlanToken, out var plan, out var expired) || plan is null)
        {
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                expired ? BridgeErrorCodes.PlanExpired : BridgeErrorCodes.PlanNotFound,
                expired ? "The owned-world resume plan expired." : "The owned-world resume plan was not found or was already consumed.",
                true,
                "Prepare the exact one-time resume again and commit it once."));
        }

        var readinessError = TestWorldCoordinator.ValidateMainMenuReady();
        var payload = plan.Payload;
        if (payload.RequiresConfirmation
            ? !OwnedWorldReauthorizationPolicy.MatchesConfirmation(request.UserConfirmedInConversation,
                payload.Fingerprint, request.ConfirmationDigest)
            : request.UserConfirmedInConversation || !string.IsNullOrEmpty(request.ConfirmationDigest))
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.UserConfirmationRequired,
                "Protected recovery requires explicit conversation authority and the exact prepared disclosure digest; other resume modes do not accept this flag.",
                false, "Prepare a fresh disclosure. Use only an explicit grant matching this candidate, never a generic development request."));
        var rejection = "The one-time resume ticket changed after prepare.";
        OwnedSaveRecoveryLease? sourceLease = null;
        OwnedSaveRecoveryLease? primaryLease = null;
        OwnedWorldResumePlanPayload? currentPayload = null;
        if (payload.CompletedRemoteContinuation) _sessions.BeginCompletedContinuationDecision();
        if (readinessError is not null
            || !TryGetTicket(payload.Request,
                string.IsNullOrEmpty(payload.ConsumedSavedDataParentToken)
                    ? payload.Ticket.ResumeToken : payload.ConsumedSavedDataParentToken,
                out var currentTicket, out var provenance, out var consumedSavedDataIdentity,
                out var consumedSavedDataAncestryFingerprint, out _)
            || currentTicket is null
            || !TryResolvePayload(currentTicket, payload.Request, provenance, consumedSavedDataIdentity,
                consumedSavedDataAncestryFingerprint,
                out currentPayload, out sourceLease, out primaryLease, out rejection)
            || !string.Equals(currentPayload!.Fingerprint, payload.Fingerprint, StringComparison.Ordinal))
        {
            sourceLease?.Dispose();
            primaryLease?.Dispose();
            currentPayload?.RemoteEvidence?.Dispose();
            currentPayload?.RemoteJournalLease?.Dispose();
            currentPayload?.RemoteCredentialLease?.Dispose();
            var error = BridgeError.Create(
                BridgeErrorCodes.StaleState,
                readinessError?.Message ?? (string.IsNullOrWhiteSpace(rejection)
                    ? "The protected source evidence changed after prepare; no load was started." : rejection),
                false,
                "Do not load a save; return to an idle main menu and prepare from the exact current ticket.");
            if (payload.CompletedRemoteContinuation) error.NativeFirstFailure = _sessions.CompletedContinuationFailure;
            if (payload.RemotePrimaryRecovery) error.NativeFirstFailure = _sessions.RemotePrimaryRecoveryFailure;
            if (payload.ReturnOnlyContinuation) error.NativeFirstFailure = _returnOnlyContinuationFailure?.Copy();
            if (payload.FailedLandingRecovery) error.NativeFirstFailure = _failedLandingSourceFailure?.Copy();
            return GameCallResult<OwnedWorldResumeResult>.Failed(error);
        }

        var action = new OwnedWorldResumeAction
        {
            Reauthorizing = payload.Reauthorizing,
            FreshRequiresRenewedTicket = payload.Reauthorizing || payload.RemotePrimaryRecovery || payload.FailedLandingRecovery || payload.ReturnOnlyContinuation || payload.FailedRemoteReauthorization || payload.CompletedRemoteContinuation,
            FailedRemoteReauthorization = payload.FailedRemoteReauthorization,
            SavedWorldOpenOnly = payload.SavedWorldOpenOnly,
            HomePrimaryDiscard = payload.HomePrimaryDiscard,
            ActionId = Guid.NewGuid().ToString("D"),
            Ticket = currentTicket,
            ExpectedPlanetId = payload.ExpectedPlanetId,
            ResumeSource = payload.ResumeSource,
            MinimumGameTick = payload.MinimumGameTick,
            RemoteContinuation = payload.RemoteContinuation,
        };
        FileStream? journalLease = null;
        var nativeLoadAttempted = false;
        VoyagerRecoveryAuthorization? recoveryAuthorization = null;
        try
        {
            if (payload.RemoteContinuation && currentPayload!.RemoteEvidence is { } preflightEvidence
                && !GameSessionTracker.RemoteResumeLeaseHandoffMatches(currentTicket, sourceLease, primaryLease,
                    currentPayload.RemoteJournalLease, preflightEvidence, action.ActionId, payload.ResumeSource,
                    payload.Reauthorizing, payload.FixedAutosaveRecovery))
                return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(BridgeErrorCodes.StaleState,
                    "remote_resume_full_lease_handoff_unproved_before_consumption", false,
                    "No credential was consumed and no Native load was entered; preserve the original plan and inspect its exact source leases."));
            if(payload.ReturnOnlyContinuation)
            {
                var native=currentPayload!.RemoteEvidence!;
                if(native.ReturnOnlySource is not { } returnSource
                    ||!_sessions.RegisterReturnOnlyContinuation(returnSource,action.ActionId,
                        request.UserConfirmedInConversation,payload.Fingerprint,DateTimeOffset.UtcNow,out var registerRejection))
                    return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(BridgeErrorCodes.StaleState,
                        "return_only_continuation_registration_unproved",false,"No Native load was started; preserve the exact original task."));
                native.BindRegisteredReturnOnlyJourney(_sessions.ReturnOnlyContinuationJourneyJson());
            }
            if (payload.FailedLandingRecovery)
            {
                var native = currentPayload!.RemoteEvidence!;
                if (native.FailedLandingSource is not { } source || !_sessions.RegisterFailedLandingAdmission(source,
                    action.ActionId, request.UserConfirmedInConversation, payload.Fingerprint, DateTimeOffset.UtcNow, out _))
                    return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(BridgeErrorCodes.StaleState,
                        "failed_landing_admission_registration_unproved", false, "No Native Load was started; preserve the original source."));
                native.BindRegisteredFailedLandingJourney(_sessions.FailedLandingAdmissionJourneyJson());
            }
            if (payload.RemoteContinuation)
            {
                journalLease = currentPayload!.RemoteJournalLease;
                if (currentPayload.RemoteEvidence?.RecoveryProposal is { } proposal)
                    recoveryAuthorization = new VoyagerRecoveryAuthorization(action.ActionId, currentPayload.RemoteEvidence.Fingerprint,
                        payload.Fingerprint, DateTimeOffset.UtcNow, proposal,
                        currentPayload.RemoteEvidence.CompletedContinuationTokenHash ?? currentPayload.RemoteEvidence.PriorConsumedResumeTokenHash,
                        currentPayload.RemoteEvidence.InheritedWindowConfirmedAtUtc);
                var consumed = currentPayload.RemoteEvidence is not null && (payload.RemotePrimaryRecovery || payload.FailedLandingRecovery || payload.ReturnOnlyContinuation
                    ? recoveryAuthorization is not null && _tickets.TryConsumeReauthorization(currentTicket.ResumeToken,
                        payload.Provenance, action.ActionId, payload.Fingerprint, savedWorldOpenOnly: true,
                        recoveryAuthorization: recoveryAuthorization)
                    : _tickets.TryConsumeRemoteCredential(currentTicket.ResumeToken, currentPayload.RemoteCredentialFingerprint,
                        recoveryAuthorization, currentPayload.RemoteCredentialLease));
                if (currentPayload.RemoteEvidence is null || !consumed)
                {
                    currentPayload.RemoteEvidence?.Dispose();
                    journalLease?.Dispose(); sourceLease?.Dispose(); primaryLease?.Dispose();
                    var consumptionError=BridgeError.Create(BridgeErrorCodes.StaleState,
                        "remote_resume_durable_credential_consumption_failed", false,
                        "No load was dispatched; preserve the original candidate and credential evidence.");
                    if(payload.ReturnOnlyContinuation)
                        consumptionError.NativeFirstFailure=_sessions.RecordReturnOnlyPreloadConsumptionFailure(action.ActionId);
                    if (payload.FailedLandingRecovery)
                        consumptionError.NativeFirstFailure = _sessions.RecordFailedLandingPreloadConsumptionFailure(action.ActionId);
                    return GameCallResult<OwnedWorldResumeResult>.Failed(consumptionError);
                }
            }
            if (payload.Reauthorizing)
                journalLease = _tickets.OpenReauthorizationJournalLease(currentTicket, payload.Provenance,
                    payload.ActiveCredentialReauthorization, payload.VersionChangedPrimary,
                    payload.SavedWorldOpenOnly || payload.HomePrimaryDiscard, payload.ActiveFixedAutosaveRecovery);
            if (payload.Reauthorizing && !_tickets.TryConsumeReauthorization(currentTicket.ResumeToken,
                payload.Provenance, action.ActionId, payload.Fingerprint,
                payload.ActiveCredentialReauthorization, payload.VersionChangedPrimary,
                payload.SavedWorldOpenOnly || payload.HomePrimaryDiscard,
                allowFixedAutosaveJournalTail: payload.ActiveFixedAutosaveRecovery))
                return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                    BridgeErrorCodes.StaleState,
                    "The exact provenance changed or durable consumption failed; no load was started.",
                    false, "Keep the current main menu and investigate; do not replay with another save."));
            var acceptedOpenedProgressLossProof = payload.SavedWorldOpenOnly && !payload.ExactLastExitOpen
                && payload.Request.AcceptUnstoredProgressLoss
                ? _tickets.CreateAcceptedOpenedProgressLossProof(currentTicket, payload.Provenance,
                    action.ActionId, payload.Fingerprint, payload.Request, sourceLease!, primaryLease,
                    payload.SavedOpenKnownProgressTick)
                : null;
            _sessions.ExpectNextSessionToBeResumed(currentTicket, sourceLease, payload.Reauthorizing, journalLease,
                payload.FixedAutosaveRecovery, primaryLease, currentPayload!.RemoteEvidence,
                payload.RemoteContinuation ? action.ActionId : null, payload.ResumeSource, recoveryAuthorization,
                payload.SavedWorldOpenOnly, payload.SavedWorldOpenOnly ? action.ActionId : null,
                payload.SavedWorldOpenOnly ? payload.SavedOpenKnownProgressTick : (long?)null, payload.ExactLastExitOpen,
                homePrimaryDiscard: payload.HomePrimaryDiscard,
                trialRestart: _tickets.Admission.IsTrial && payload.Request.RecoveryMode == OwnedWorldResumeModes.Default
                    && !payload.RemoteContinuation,
                completedHomeSaveContinuation: payload.CompletedHomeSaveContinuation?.WithOpenAction(action.ActionId),
                closedHomeSaveContinuation: payload.ClosedHomeSaveContinuation?.WithOpenAction(action.ActionId),
                acceptedOpenedProgressLossProof: acceptedOpenedProgressLossProof,
                verifyFixedAutosaveNativeWorldIdentity: payload.ActiveFixedAutosaveRecovery);
            sourceLease = null; // Tracker owns the lease through adoption/Journal confirmation.
            journalLease = null;
            primaryLease = null;
            if (payload.RemoteContinuation) _sessions.PrepareRemoteResumeNativeLoadObserver();
            if (payload.SavedWorldOpenOnly) _sessions.PrepareSavedWorldOpenNativeObserver(payload.ExactLastExitOpen);
            // The source is an internal enum bound by the prepared fingerprint,
            // never a caller-supplied path/name or an automatic fallback.
            nativeLoadAttempted = true;
            DSPGame.StartGame(ResolveNativeResumeSource(payload.ResumeSource, currentTicket.OwnedSaveName));
            if (payload.RemoteContinuation) _sessions.BindRemoteResumeNativeLoaderAfterDispatch();
            if (payload.SavedWorldOpenOnly) _sessions.BindSavedWorldOpenNativeObserver();
        }
        catch (Exception exception)
        {
            if (payload.HomePrimaryDiscard && nativeLoadAttempted)
            {
                // A Native loader may have been created before the exception. Keep the
                // original unknown action, and prevent later unobserved adoption.
                _sessions.CancelExpectedResumedSession();
                action.NativeLoadObservationError = "home_primary_discard_native_dispatch_outcome_unknown:" + exception.GetType().Name;
            }
            else if ((payload.RemoteContinuation || payload.SavedWorldOpenOnly) && nativeLoadAttempted)
            {
                // The Native call was entered and may already have accepted or
                // published a loader. Never infer no dispatch or use a new key.
                action.NativeLoadObservationError = "remote_resume_postdispatch_loader_observation_failed:" + exception.GetType().Name;
                try
                {
                    if (payload.SavedWorldOpenOnly) _sessions.RecordSavedWorldOpenDispatchFailure(exception.GetType().Name);
                    else _sessions.RecordRemoteResumeNativeDispatchObservationFailure(exception.GetType().Name);
                }
                catch (Exception captureException) { action.NativeLoadObservationError += ":record:" + captureException.GetType().Name; }
            }
            else
            {
                _sessions.CancelExpectedResumedSession();
                currentPayload?.RemoteEvidence?.Dispose();
                if(payload.SavedWorldOpenOnly || payload.HomePrimaryDiscard)
                {
                    // The authorization attempt may already be durably consumed.
                    // Retain its original handle even though Native StartGame was
                    // never entered; this is known failure, not ambiguous dispatch.
                    action.TerminalResult=new ActionResultSnapshot {
                        ActionId=action.ActionId,ActionKind="resume-owned-game",State=NormalActionStates.ActionFailed,
                        Terminal=true,Succeeded=false,
                        Message="The saved-world opening attempt failed before Native load dispatch; retain this original handle and consumed authorization evidence.",
                        NativeFirstFailure=new Spherewright.Contracts.Players.NativeResumeFailureSnapshot {
                            Code=BridgeErrorCodes.ActionFailed,Stage="saved_world_open_pre_dispatch",
                            FirstFailedPredicate="native_load_dispatch_not_entered",FactsState="observed",CapturedAtUtc=DateTimeOffset.UtcNow,
                            Predicates=new Dictionary<string,string>{{"native_load_dispatch_entered","false"}},
                            Observations=new Dictionary<string,string>{{"exception_type",exception.GetType().Name}} }};
                }
                else return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                    BridgeErrorCodes.ActionFailed,
                    $"DSP rejected the exact protected owned-world resume through its normal loader ({exception.GetType().Name}).",
                    false,
                    "Inspect the local Spherewright and Unity logs; do not load another save."));
            }
        }
        finally
        {
            sourceLease?.Dispose();
            journalLease?.Dispose();
            primaryLease?.Dispose();
            currentPayload?.RemoteCredentialLease?.Dispose();
        }

        var result = new OwnedWorldResumeResult
        {
            ActionId = action.ActionId,
            Accepted = true,
            IdempotentReplay = false,
            State = action.TerminalResult?.State ?? (action.NativeLoadObservationError is null ? NormalActionStates.WaitingForGame : NormalActionStates.OutcomeUnknown),
        };
        if (!_idempotency.TryAdd(IdempotencyScope, request.IdempotencyKey, fingerprint, result))
        {
            return GameCallResult<OwnedWorldResumeResult>.Failed(BridgeError.Create(
                BridgeErrorCodes.IdempotencyCapacityExceeded,
                "The idempotency cache reached capacity after DSP accepted the resume.",
                false,
                "Do not retry with a new key; poll session state and the returned action ID."));
        }

        _actions[action.ActionId] = action;
        return GameCallResult<OwnedWorldResumeResult>.Succeeded(result);
    }

    public bool TryGetActionResultOnMainThread(string actionId, out ActionResultSnapshot? result)
    {
        if (!_actions.TryGetValue(actionId, out var action))
        {
            result = null;
            return false;
        }
        if ((action.RemoteContinuation || action.SavedWorldOpenOnly || action.HomePrimaryDiscard) && action.TerminalResult is { } terminal)
        {
            result = CloneResumeReadback(terminal);
            return true;
        }

        var session = _sessions.CaptureOnMainThread();
        result = new ActionResultSnapshot
        {
            ActionId = action.ActionId,
            ActionKind = "resume-owned-game",
            State = NormalActionStates.WaitingForGame,
            Terminal = false,
            Succeeded = false,
            Message = action.ResumeSource == OwnedWorldResumeSourceKind.FixedAutoSave0
                ? "DSP accepted only the fixed AutoSave0 candidate; Spherewright is validating its owned provenance and original Journal."
                : action.ResumeSource == OwnedWorldResumeSourceKind.LastExit
                ? "DSP accepted the fixed LastExit load; Spherewright is validating the one-time owned-world provenance proof."
                : "DSP accepted the exact ticket-bound primary owned save; Spherewright is validating the one-time provenance proof.",
        };
        if (action.NativeLoadObservationError is not null)
        {
            result.State = NormalActionStates.OutcomeUnknown;
            result.Message = action.NativeLoadObservationError;
            if (action.HomePrimaryDiscard)
            {
                result.Terminal = true;
                action.TerminalResult = CloneResumeReadback(result);
            }
            if (action.SavedWorldOpenOnly) result.NativeFirstFailure = _sessions.SavedWorldOpenFirstFailure;
            else if (action.RemoteContinuation) result.NativeFirstFailure = _sessions.RemoteResumeFailureForAction(action.ActionId);
            return true;
        }
        if (action.SavedWorldOpenOnly)
        {
            if (_sessions.SavedWorldOpenCompleted(action.ActionId))
            {
                result.State = NormalActionStates.Completed; result.Terminal = true; result.Succeeded = true;
                result.SessionId = _sessions.SavedWorldOpenSessionId; result.PlanetId = session.LocalPlanetId;
                result.Message = "The exact saved owned world opened paused. Previous automation remains stopped; no automatic Save or task continuation was performed.";
                if (result.SessionId is { Length: > 0 } openedSessionId
                    && !_tickets.TryMarkSavedWorldOpenActionTerminalCompleted(action.ActionId, openedSessionId,
                        session.GameTick ?? -1, out var terminalProvenanceRejection))
                    result.Message += " Persistent terminal provenance for a later Home Save continuation was not recorded ("
                        + terminalProvenanceRejection + "); that continuation will remain unavailable.";
            }
            else if (!string.IsNullOrEmpty(_sessions.ResumeAdoptionError))
            {
                result.State = NormalActionStates.ActionFailed; result.Terminal = true;
                result.Message = _sessions.ResumeAdoptionError;
                result.NativeFirstFailure = _sessions.SavedWorldOpenFirstFailure;
            }
            if (result.Terminal) action.TerminalResult = CloneResumeReadback(result);
            return true;
        }
        if (action.RemoteContinuation && !string.IsNullOrWhiteSpace(_sessions.ResumeAdoptionError))
        {
            result.NativeFirstFailure = _sessions.RemoteResumeFailureForAction(action.ActionId);
            result.State = NormalActionStates.ActionFailed;
            result.Terminal = true;
            result.Message = _sessions.ResumeAdoptionError;
            if (session.OwnedBySpherewright)
            { result.SessionId = session.SessionId; result.PlanetId = session.LocalPlanetId; }
            RememberRemoteReauthorizationTerminal(action, result);
            return true; // Reconcile this accepted load; never replay the consumed capability.
        }
        if (session.OwnedBySpherewright
            && session.LocalPlanetId == action.ExpectedPlanetId
            && session.GameTick >= action.MinimumGameTick)
        {
            result.SessionId = session.SessionId;
            result.PlanetId = session.LocalPlanetId;
            if (string.Equals(session.OwnedSaveState, OwnedSaveStates.Saved, StringComparison.Ordinal)
                && session.LastOwnedSaveGameTick >= action.MinimumGameTick
                && (!action.HomePrimaryDiscard || session.WritesAllowed))
            {
                if (action.FreshRequiresRenewedTicket
                    && (string.IsNullOrWhiteSpace(_tickets.CurrentResumeToken)
                        || !_tickets.TryGetActiveTicket(_tickets.CurrentResumeToken!, out var renewed, out _)
                        || renewed is null || renewed.ResumeToken == action.Ticket.ResumeToken
                        || renewed.OwnedSaveName != action.Ticket.OwnedSaveName
                        || renewed.SourceSessionId != session.SessionId
                        || renewed.MinimumGameTick != session.LastOwnedSaveGameTick
                        || renewed.GameVersion != _tickets.CurrentGameVersion))
                {
                    result.State = NormalActionStates.ActionFailed;
                    result.Terminal = true;
                    result.Message = "The owned world was normally saved, but no matching fresh restart credential was proven. Reconcile this saved state; never replay the consumed resume.";
                    RememberRemoteReauthorizationTerminal(action, result);
                    return true;
                }
                result.State = NormalActionStates.Completed;
                result.Terminal = true;
                result.Succeeded = true;
                result.Message = action.ResumeSource == OwnedWorldResumeSourceKind.FixedAutoSave0
                    ? "The exact fixed AutoSave0 passed owned provenance and Journal checks and was normally saved under the original owned primary identity. Reconcile prior successful construction before new writes."
                    : action.ResumeSource == OwnedWorldResumeSourceKind.LastExit
                    ? "The exact owned LastExit payload passed provenance checks and was resaved under its high-entropy Spherewright name."
                    : "The exact ticket-bound primary owned save passed provenance checks and was resaved under the same high-entropy Spherewright name.";
            }
            else if (string.Equals(session.OwnedSaveState, OwnedSaveStates.SaveFailed, StringComparison.Ordinal))
            {
                result.State = NormalActionStates.ActionFailed;
                result.Terminal = true;
                result.Message = "The protected world was adopted but its normal primary resave failed; inspect the current world without replaying resume.";
            }
            else
            {
                result.Message = "The exact owned payload was adopted and is waiting for its high-entropy normal save to complete.";
            }
        }
        else if (!string.IsNullOrWhiteSpace(_sessions.ResumeAdoptionError))
        {
            result.State = NormalActionStates.ActionFailed;
            result.Terminal = true;
            result.Message = _sessions.ResumeAdoptionError;
        }

        RememberRemoteReauthorizationTerminal(action, result);
        return true;
    }

    private static void RememberRemoteReauthorizationTerminal(OwnedWorldResumeAction action, ActionResultSnapshot result)
    {
        if (action.HomePrimaryDiscard && result.Terminal)
            action.TerminalResult = CloneResumeReadback(result);
        if (action.RemoteContinuation && result.Terminal && action.TerminalResult is null)
            action.TerminalResult = CloneResumeReadback(result);
    }

    private static ActionResultSnapshot CloneResumeReadback(ActionResultSnapshot result) => new ActionResultSnapshot
    {
        ActionId = result.ActionId, ActionKind = result.ActionKind, State = result.State,
        Terminal = result.Terminal, Succeeded = result.Succeeded, Message = result.Message,
        SessionId = result.SessionId, PlanetId = result.PlanetId, NativeFirstFailure = result.NativeFirstFailure?.Copy(),
    };

    private bool TryGetTicket(PrepareOwnedWorldResumeRequest request, string token,
        out OwnedWorldResumeTicket? ticket, out string provenance, out bool consumedSavedDataIdentity,
        out string consumedSavedDataAncestryFingerprint, out string rejection)
    {
        provenance = string.Empty;
        consumedSavedDataIdentity = false;
        consumedSavedDataAncestryFingerprint = string.Empty;
        if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeFailedLandingLastExit)
        {
            if (_actions.Values.Any(action => action.TerminalResult?.Terminal != true))
            { ticket = null; rejection = "A previous resume is pending or unknown; reconcile its original action before preparing another source."; return false; }
            if (_tickets.TryGetSavedWorldOpenProvenance(token, out ticket, out provenance, out rejection)) return true;
            return _tickets.TryGetFreshRemoteFileAccessProvenance(token, out ticket, out provenance, out rejection, request.ExpectedRecoveryGameTick);
        }
        if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery)
        {
            if (_actions.Values.Any(action => action.TerminalResult?.Terminal != true))
            { ticket = null; provenance = string.Empty; rejection = "A previous resume is still pending or unknown; no saved-file identity reconciliation is permitted."; return false; }
            var exactNewer = !request.AcceptUnstoredProgressLoss && request.MinimumRecoveryGameTick == request.ExpectedRecoveryGameTick
                ? request.ExpectedRecoveryGameTick : null;
            return _tickets.TryGetFreshRemoteFileAccessProvenance(token, out ticket, out provenance, out rejection, exactNewer);
        }
        if(request.RecoveryMode==OwnedWorldResumeModes.OpenSavedLastExit)
        {
            if(_tickets.TryGetSavedWorldOpenProvenance(token,out ticket,out provenance,out rejection))return true;
            if(OwnedLastExitOpenPolicy.ValidateRequest(request) is not null
                || _actions.Values.Any(a=>a.TerminalResult?.Terminal!=true) || request.MinimumRecoveryGameTick!=request.ExpectedRecoveryGameTick
                || request.ExpectedRecoveryGameTick is not long exactTick)return false;
            consumedSavedDataIdentity = _tickets.TryGetConsumedCurrentSavedData(token, exactTick,
                out ticket, out provenance, out consumedSavedDataAncestryFingerprint, out rejection);
            return consumedSavedDataIdentity;
        }
        if (request.RecoveryMode is OwnedWorldResumeModes.OpenSavedPrimary
            || request.RecoveryMode == OwnedWorldResumeModes.ResumeReturnOnlyTask)
            return _tickets.TryGetSavedWorldOpenProvenance(token, out ticket, out provenance, out rejection);
        if (request.RecoveryMode == OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard)
        {
            if (_actions.Values.Any(action => action.HomePrimaryDiscard
                && (action.TerminalResult?.Terminal != true || action.TerminalResult.State == NormalActionStates.OutcomeUnknown)))
            { ticket = null; rejection = "An earlier Home load is unresolved; retain its original result."; return false; }
            return _tickets.TryGetSavedWorldOpenProvenance(token, out ticket, out provenance, out rejection);
        }
        if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeVersionChangedPrimary)
            return _tickets.TryGetVersionChangedPrimaryProvenance(token, out ticket, out provenance, out rejection);
        if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFixedAutosave0)
            return _tickets.TryGetFixedAutosaveProvenance(token, out ticket, out provenance, out rejection);
        return request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeExpiredPrimary
            || request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeExpiredAutosave0
            || request.RecoveryMode == OwnedWorldResumeModes.ReauthorizePreapprovedExpiredAutosave0
            ? _tickets.TryGetExpiredPrimaryProvenance(token, out ticket, out provenance, out rejection)
            : _tickets.TryGetActiveTicket(token, out ticket, out rejection);
    }

    private bool TryResolvePayload(OwnedWorldResumeTicket ticket, PrepareOwnedWorldResumeRequest request, string provenance,
        bool consumedSavedDataIdentity, string consumedSavedDataAncestryFingerprint,
        out OwnedWorldResumePlanPayload? payload, out OwnedSaveRecoveryLease? lease,
        out OwnedSaveRecoveryLease? primaryLease, out string rejection)
    {
        payload = null;
        lease = null;
        primaryLease = null;
        rejection = string.Empty;
        if (request.RecoveryMode == OwnedWorldResumeModes.OpenSavedLastExit)
        {
            long expectedHomeSourceTick = 0;
            if (request.ContinueCompletedHomeSave || request.ContinueClosedHomeSave)
            {
                if (OwnedLastExitOpenPolicy.ValidateRequest(request) is not null
                    || request.MinimumRecoveryGameTick != request.ExpectedRecoveryGameTick
                    || request.ExpectedRecoveryGameTick is not long expectedHomeTick)
                { rejection = "home_save_continuation_requires_exact_fixed_last_exit_tick"; return false; }
                expectedHomeSourceTick = expectedHomeTick;
            }
            if (ticket.SourceProcessId != Process.GetCurrentProcess().Id && IsLiveDspProcess(ticket.SourceProcessId))
            { rejection = "Another source game is running; exact LastExit opening requires one writer and an idle menu."; return false; }
            try
            {
                lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit), ticket.OwnedSaveName, _tickets.Admission);
                primaryLease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName), ticket.OwnedSaveName, _tickets.Admission);
                var known = Math.Max(ticket.MinimumGameTick,Math.Max(ticket.ObservedProgressGameTickFloor ?? 0,primaryLease.Prefix.GameTick));
                rejection = OwnedLastExitOpenPolicy.ValidateCandidate(request,known,_tickets.CurrentGameVersion,lease.Prefix) ?? string.Empty;
                if (rejection.Length != 0) { lease.Dispose();lease=null;primaryLease.Dispose();primaryLease=null;return false; }
                CompletedHomeSaveContinuationProof? completedHomeSave = null;
                if (request.ContinueCompletedHomeSave
                    && !_sessions.TryCaptureCompletedHomeSaveContinuation(ticket, lease, primaryLease,
                        expectedHomeSourceTick, consumedSavedDataIdentity, out completedHomeSave, out rejection))
                { lease.Dispose(); lease = null; primaryLease.Dispose(); primaryLease = null; return false; }
                ClosedHomeSaveContinuationProof? closedHomeSave = null;
                if (request.ContinueClosedHomeSave
                    && (!_tickets.TryGetClosedHomeSaveReauthorizationLineage(ticket, out var originalHealthyTicket,
                            out var ancestryFingerprint, out rejection)
                        || originalHealthyTicket is null
                        || !_sessions.TryCaptureClosedHomeSaveContinuation(ticket, originalHealthyTicket,
                            ancestryFingerprint, lease, primaryLease, expectedHomeSourceTick,
                            out closedHomeSave, out rejection)))
                { lease.Dispose(); lease = null; primaryLease.Dispose(); primaryLease = null; return false; }
                payload = new OwnedWorldResumePlanPayload(ticket,OwnedWorldResumeSourceKind.LastExit,request,lease,
                    provenance,_sessions.Revision,primaryLease.Fingerprint,savedOpenKnownProgressTick:known,
                    completedHomeSaveContinuation: completedHomeSave,
                    consumedSavedDataParentToken: consumedSavedDataIdentity ? request.ResumeToken : string.Empty,
                    consumedSavedDataAncestryFingerprint: consumedSavedDataAncestryFingerprint,
                    closedHomeSaveContinuation: closedHomeSave);
                return true;
            }
            catch(Exception exception)
            { lease?.Dispose();lease=null;primaryLease?.Dispose();primaryLease=null;rejection="exact_lastexit_open_full_evidence_unavailable:"+OwnedSavePrefixReader.FailureReason(exception);return false; }
        }
        if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeFailedLandingLastExit)
            return TryResolveFailedLandingPayload(ticket, request, provenance, out payload, out lease, out primaryLease, out rejection);
        if (request.RecoveryMode == OwnedWorldResumeModes.ResumeReturnOnlyTask)
            return TryResolveReturnOnlyPayload(ticket,request,provenance,out payload,out lease,out primaryLease,out rejection);
        if (request.RecoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery)
            return TryResolveRemotePrimaryPayload(ticket, request, provenance, out payload, out lease, out primaryLease, out rejection);
        var homeDiscard = request.RecoveryMode == OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard;
        if (request.RecoveryMode == OwnedWorldResumeModes.OpenSavedPrimary || homeDiscard)
        {
            if (ticket.SourceProcessId != Process.GetCurrentProcess().Id && IsLiveDspProcess(ticket.SourceProcessId))
            { rejection = "Another source game process is still running; opening requires an idle menu with one game writer."; return false; }
            if (homeDiscard && (ticket.SourceProcessId == Process.GetCurrentProcess().Id
                || ticket.SavedWorldOpenOnly == true || string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
                || !_sessions.CanResumeHomePrimaryAfterDiscard(ticket)))
            { rejection = "Home recovery requires the stopped quarantined owner and no open travel or checkpoint operation."; return false; }
            try
            {
                lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName), ticket.OwnedSaveName, _tickets.Admission);
                if (!homeDiscard && request.AcceptUnstoredProgressLoss && ticket.SavedWorldOpenOnly == true
                    && (ticket.SavedWorldOpenExactLastExit == true
                        || ticket.SavedWorldOpenActionTerminalCompleted != true
                        || ticket.SavedWorldOpenActionTerminalGameTick != ticket.MinimumGameTick
                        || !Guid.TryParse(ticket.QuarantineActionId, out _)
                        || ticket.MinimumGameTick < 0 || lease.Prefix.GameTick != ticket.MinimumGameTick
                        || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(ticket.SavedWorldOpenSourceFileFingerprint)
                        || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(ticket.SavedWorldOpenSourceContentFingerprint)
                        || lease.Fingerprint != ticket.SavedWorldOpenSourceFileFingerprint
                        || lease.ContentFingerprint != ticket.SavedWorldOpenSourceContentFingerprint))
                {
                    rejection = "accepted_primary_loss_reopen_requires_successful_unchanged_primary_open_provenance";
                    lease.Dispose(); lease = null;
                    return false;
                }
                var lastExitPath = GameSave.SavePath(GameSave.LastExit);
                if (File.Exists(lastExitPath))
                {
                    using var prefixStream = new FileStream(lastExitPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var prefix = OwnedSavePrefixReader.Read(prefixStream, ticket.OwnedSaveName, _tickets.Admission);
                    if (prefix.MatchesExpectedIdentity) primaryLease = OwnedSaveRecoveryLease.Open(lastExitPath, ticket.OwnedSaveName, _tickets.Admission);
                }
                var knownProgress = Math.Max(ticket.MinimumGameTick, primaryLease?.Prefix.GameTick ?? 0);
                if (homeDiscard)
                {
                    knownProgress = Math.Max(knownProgress, ticket.ObservedProgressGameTickFloor ?? 0);
                    rejection = primaryLease is not null && !lease.HasSameNativeWorldIdentity(primaryLease)
                        ? "The fixed LastExit and primary do not prove the same protected world."
                        : OwnedHomePrimaryDiscardPolicy.ValidateCandidate(request, knownProgress, ticket.GameVersion,
                            _tickets.CurrentGameVersion, lease.Prefix, primaryLease?.Prefix) ?? string.Empty;
                }
                else
                {
                    // A saved-world-only open does not grant execution. Its persisted observed
                    // floor is historical accounting for a later Journey, not a fresh loss each
                    // time the same save is opened. Explicit loss acceptance must still cover the
                    // protected observation, any matching newer LastExit, and the owner disclosure.
                    if (request.AcceptUnstoredProgressLoss)
                    {
                        knownProgress = Math.Max(knownProgress, ticket.ObservedProgressGameTickFloor ?? 0);
                        if (request.MinimumRecoveryGameTick is { } disclosedFloor)
                            knownProgress = Math.Max(knownProgress, disclosedFloor);
                    }
                    rejection = OwnedSavedWorldOpenPolicy.ValidateCandidate(request, knownProgress,
                        _tickets.CurrentGameVersion, lease.Prefix) ?? string.Empty;
                }
                if (rejection.Length != 0) { lease.Dispose(); lease = null; primaryLease?.Dispose(); primaryLease = null; return false; }
                payload = new OwnedWorldResumePlanPayload(ticket, OwnedWorldResumeSourceKind.OwnedPrimary,
                    request, lease, provenance, _sessions.Revision, primaryLease?.Fingerprint ?? string.Empty,
                    savedOpenKnownProgressTick: homeDiscard ? request.MinimumRecoveryGameTick : knownProgress);
                return true;
            }
            catch (Exception exception)
            { lease?.Dispose(); lease = null; primaryLease?.Dispose(); primaryLease = null; rejection = "saved_primary_open_full_evidence_unavailable:" + OwnedSavePrefixReader.FailureReason(exception); return false; }
        }
        var hasRecoveryWindow = request.RecoveryDeadlineUtc.HasValue || !string.IsNullOrEmpty(request.RecoveryScope)
            || request.MaximumChargeGameTicks != 0 || request.MaximumChargeWallSeconds != 0d;
        var hasPriorFailedProof = OwnedWorldRecoveryPolicy.HasPriorFailedResumeWitness(request);
        var legacyLocalMoveUnknown = VoyagerLegacyLocalMoveUnknownPolicy.HasEvidence(request);
        var failedRemoteReauthorization = request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFailedRemoteLastExit;
        var completedRemoteContinuation = request.RecoveryMode == OwnedWorldResumeModes.ContinueCompletedRemoteLastExit;
        if (hasRecoveryWindow && (!request.RecoveryDeadlineUtc.HasValue
            || request.RecoveryMode != OwnedWorldResumeModes.Default && !failedRemoteReauthorization))
        { rejection = "remote_resume_recovery_window_default_only"; return false; }
        if (request.RecoveryMode == OwnedWorldResumeModes.Default || failedRemoteReauthorization || completedRemoteContinuation)
        {
            if (!TryResolveResumeSource(ticket, out var source, out rejection)) return false;
            if (source == OwnedWorldResumeSourceKind.LastExit && !string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
                && _sessions.RequiresRemoteResumeEvidence)
            {
                FileStream? remoteJournal = null;
                VoyagerRemoteResumeEvidence? remoteEvidence = null;
                ConsumedRemoteResumeProof? priorConsumedProof = null;
                RemoteResumeCredentialLease? credentialLease = null;
                try
                {
                    lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit), ticket.OwnedSaveName, _tickets.Admission);
                    primaryLease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName), ticket.OwnedSaveName, _tickets.Admission);
                    if (_tickets.Admission.IsTrial && !ValidateTrialRestart(ticket, source, lease, out rejection))
                        return false;
                    remoteJournal = _tickets.OpenRemoteResumeJournalLease(ticket, out var journalFingerprint,
                        failedRemoteReauthorization || completedRemoteContinuation || legacyLocalMoveUnknown);
                    string credentialFingerprint;
                    if (failedRemoteReauthorization || completedRemoteContinuation)
                    {
                        if (!_tickets.TryOpenRemoteCredential(ticket.ResumeToken, out credentialLease, out rejection)) return false;
                        credentialFingerprint = credentialLease!.Fingerprint;
                        if (!_tickets.TryOpenImmediateRemoteConsumption(request.PriorConsumedResumeToken, ticket,
                            out priorConsumedProof, out rejection)) return false;
                    }
                    else if (legacyLocalMoveUnknown)
                    {
                        if (!_tickets.TryOpenRemoteCredential(ticket.ResumeToken, out credentialLease, out rejection)) return false;
                        credentialFingerprint = credentialLease!.Fingerprint;
                    }
                    else if (!_tickets.TryCaptureRemoteCredential(ticket.ResumeToken, out credentialFingerprint, out rejection)) return false;
                    if (!failedRemoteReauthorization && !completedRemoteContinuation && hasPriorFailedProof && !_tickets.TryOpenPriorFailedResumeProof(request.PriorConsumedResumeToken,
                        ticket.QuarantineActionId, out priorConsumedProof, out rejection,
                        requireV2Predecessor: !string.IsNullOrEmpty(request.PriorLegacySourceFingerprint),
                        requireV3Predecessor: !string.IsNullOrEmpty(request.PriorIntermediateSourceFingerprint))) return false;
                    var proposal = completedRemoteContinuation ? priorConsumedProof!.Authorization.Proposal
                        : request.RecoveryDeadlineUtc is { } proposedDeadline
                        ? new VoyagerRecoveryWindowProposal(proposedDeadline, request.RecoveryScope,
                            request.MaximumChargeGameTicks, request.MaximumChargeWallSeconds) : null;
                    if (!_sessions.TryOpenRemoteResumeEvidence(ticket, lease, primaryLease, out remoteEvidence, out rejection, proposal,
                        priorConsumedProof, request.PriorSourceFingerprint, request.PriorActionKnownTerminalFailed == true,
                        request.PriorLegacySourceFingerprint, request.PriorIntermediateSourceFingerprint,
                        failedRemoteReauthorization, request.ExpectedRemoteRecoveryContextFingerprint,
                        // Legacy raw captures bind the complete Journal file bytes; existing modes retain their text fingerprint.
                        legacyLocalMoveUnknown ? FlightCheckpointStore.HashResumeRecord(remoteJournal) : journalFingerprint,
                        request.LegacyLocalMoveUnknownEvidenceJson, request.ExpectedLegacyLocalMoveUnknownEvidenceHash,
                        credentialLease?.RawFingerprint ?? string.Empty, completedRemoteContinuation,
                        request.PriorActionKnownTerminalCompleted == true))
                        return false;
                    priorConsumedProof = null; // The fresh evidence now owns both prior consumption leases.
                    payload = new OwnedWorldResumePlanPayload(ticket, source, request, lease, provenance, _sessions.Revision,
                        primaryLease.Fingerprint, remoteEvidence, remoteJournal, journalFingerprint, credentialFingerprint, credentialLease);
                    remoteEvidence = null; remoteJournal = null; credentialLease = null;
                    return true;
                }
                catch (Exception exception)
                { rejection = "remote_resume_full_evidence_unavailable:" + OwnedSavePrefixReader.FailureReason(exception); return false; }
                finally
                {
                    remoteEvidence?.Dispose(); remoteJournal?.Dispose(); priorConsumedProof?.Dispose(); credentialLease?.Dispose();
                    if (payload is null) { lease?.Dispose(); lease = null; primaryLease?.Dispose(); primaryLease = null; }
                }
            }
            if (failedRemoteReauthorization) { rejection = "remote_reauthorization_active_quarantined_remote_last_exit_required"; return false; }
            if (completedRemoteContinuation) { rejection = "completed_remote_active_quarantined_last_exit_required"; return false; }
            if (legacyLocalMoveUnknown) { rejection = "legacy_local_move_active_quarantined_remote_last_exit_required"; return false; }
            if (hasRecoveryWindow) { rejection = "remote_resume_recovery_window_quarantined_remote_only"; return false; }
            if (hasPriorFailedProof) { rejection = "remote_resume_prior_failed_quarantined_remote_only"; return false; }
            if (_tickets.Admission.IsTrial)
            {
                try
                {
                    lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ResolveNativeResumeSource(source, ticket.OwnedSaveName)),
                        ticket.OwnedSaveName, _tickets.Admission);
                    if (!ValidateTrialRestart(ticket, source, lease, out rejection))
                    { lease.Dispose(); lease = null; return false; }
                }
                catch (Exception error)
                {
                    lease?.Dispose(); lease = null;
                    rejection = "Trial restart source verification failed. " + OwnedSavePrefixReader.FailureReason(error);
                    return false;
                }
            }
            payload = new OwnedWorldResumePlanPayload(ticket, source, request, lease, provenance, _sessions.Revision);
            return true;
        }
        if (IsLiveDspProcess(ticket.SourceProcessId))
        {
            rejection = "The source DSP process is still running; no recovery load is permitted.";
            return false;
        }
        if (!string.IsNullOrWhiteSpace(ticket.QuarantineActionId) || ticket.GameplayJournalCheckpoint is null)
        {
            rejection = "Verified recovery requires a healthy ticket with a verified durable Journal checkpoint.";
            return false;
        }
        try
        {
            // No caller-supplied path or autosave enumeration. Ticket/Journal already validated by the store.
            if (OwnedWorldAutosaveRecoveryPolicy.IsFixedAutosaveMode(request.RecoveryMode))
            {
                // This mode does not combine autosave recovery with version migration.
                if (!string.Equals(ticket.GameVersion, _tickets.CurrentGameVersion, StringComparison.Ordinal))
                {
                    rejection = "Fixed AutoSave0 recovery requires the recorded and current game versions to match.";
                    return false;
                }
                lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.AutoSave0), ticket.OwnedSaveName, _tickets.Admission);
                // The eventual overwrite target must itself be the exact original
                // owned primary, not merely a filename or an unreadable header.
                primaryLease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName), ticket.OwnedSaveName, _tickets.Admission);
                if (primaryLease.Prefix.GameVersion != ticket.GameVersion || !primaryLease.Prefix.Peaceful)
                    throw new InvalidDataException("The protected primary changed native version or peaceful state.");
                if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFixedAutosave0
                    && !lease.HasSameNativeWorldIdentity(primaryLease))
                {
                    rejection = "Fixed AutoSave0 and the exact protected primary do not prove the same native world identity.";
                    lease.Dispose();
                    lease = null;
                    primaryLease.Dispose();
                    primaryLease = null;
                    return false;
                }
                var requiredProgressFloor = Math.Max(ticket.MinimumGameTick,
                    ticket.ObservedProgressGameTickFloor ?? ticket.MinimumGameTick);
                if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFixedAutosave0)
                {
                    if (!_tickets.TryGetFixedAutosaveProvenance(ticket.ResumeToken, out _, out var currentProvenance,
                            out var journalBoundProgressFloor, out var journalRejection)
                        || !string.Equals(provenance, currentProvenance, StringComparison.Ordinal))
                    {
                        rejection = string.IsNullOrWhiteSpace(journalRejection)
                            ? "The complete Journal changed while disclosing fixed AutoSave0 progress."
                            : journalRejection;
                        lease.Dispose();
                        lease = null;
                        primaryLease.Dispose();
                        primaryLease = null;
                        return false;
                    }
                    requiredProgressFloor = journalBoundProgressFloor;
                }
                if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFixedAutosave0
                    && (request.MinimumRecoveryGameTick is not long disclosedFloor
                        || disclosedFloor < requiredProgressFloor))
                {
                    rejection = "The fixed AutoSave0 disclosure does not cover the protected known-progress floor.";
                    lease.Dispose();
                    lease = null;
                    primaryLease.Dispose();
                    primaryLease = null;
                    return false;
                }
                rejection = OwnedWorldAutosaveRecoveryPolicy.ValidateCandidate(request, ticket.MinimumGameTick,
                    ticket.IssuedAtUtc, ticket.GameVersion, _tickets.CurrentGameVersion,
                    lease.Prefix, lease.WrittenAtUtc, primaryLease.Prefix.GameTick) ?? string.Empty;
                if (rejection.Length == 0)
                {
                    payload = new OwnedWorldResumePlanPayload(ticket, OwnedWorldResumeSourceKind.FixedAutoSave0,
                        request, lease, provenance, _sessions.Revision, primaryLease.Fingerprint);
                    if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFixedAutosave0)
                        payload.BindRequiredProgressFloor(requiredProgressFloor);
                    return true;
                }
                lease.Dispose();
                lease = null;
                primaryLease.Dispose();
                primaryLease = null;
                return false;
            }
            if (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeExpiredPrimary
                || request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeVersionChangedPrimary)
            {
                var expiredPrimary = request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeExpiredPrimary;
                var allowTrialMigrationSource = expiredPrimary && _tickets.Admission.IsTrial
                    && OwnedWorldVersionCompatibilityPolicy.IsTrialPrimaryMigration(ticket.GameVersion, _tickets.CurrentGameVersion);
                lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName), ticket.OwnedSaveName,
                    _tickets.Admission, allowTrialMigrationSource);
                rejection = (request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeVersionChangedPrimary
                    ? OwnedWorldPrimaryMigrationPolicy.ValidateCandidate(ticket.MinimumGameTick,
                        ticket.GameVersion, _tickets.CurrentGameVersion, lease.Prefix)
                    : OwnedWorldReauthorizationPolicy.ValidateCandidate(ticket.MinimumGameTick, ticket.GameVersion, lease.Prefix))
                    ?? string.Empty;
                if (rejection.Length == 0 && expiredPrimary && ticket.GameVersion != _tickets.CurrentGameVersion
                    && !_tickets.CanAppendExpiredPrimaryJournalTransition(ticket, provenance, lease.Prefix.GameTick))
                    rejection = "The exact expired-primary Journal cannot record its next supported version transition within the durable checkpoint and bounded size limit.";
                if (rejection.Length == 0)
                {
                    payload = new OwnedWorldResumePlanPayload(ticket, OwnedWorldResumeSourceKind.OwnedPrimary,
                        request, lease, provenance, _sessions.Revision);
                    return true;
                }
                lease.Dispose();
                lease = null;
                return false;
            }
            lease = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit), ticket.OwnedSaveName, _tickets.Admission);
            long? primaryTick;
            if (_tickets.Admission.IsTrial)
            {
                using var primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(ticket.OwnedSaveName),
                    ticket.OwnedSaveName, _tickets.Admission);
                if (!primary.Prefix.Peaceful) throw new InvalidDataException("The existing primary must be peaceful.");
                primaryTick = primary.Prefix.GameTick;
            }
            else TryReadSaveEvidence(ticket.OwnedSaveName, out _, out primaryTick);
            rejection = OwnedWorldRecoveryPolicy.ValidateCandidate(request,
                string.IsNullOrWhiteSpace(ticket.QuarantineActionId), ticket.GameplayJournalCheckpoint is not null,
                ticket.MinimumGameTick, ticket.IssuedAtUtc, ticket.GameVersion,
                lease.Prefix, lease.WrittenAtUtc, primaryTick) ?? string.Empty;
            if (rejection.Length == 0)
            {
                payload = new OwnedWorldResumePlanPayload(ticket, OwnedWorldResumeSourceKind.LastExit, request, lease, provenance, _sessions.Revision);
                return true;
            }
        }
        catch (Exception exception) when (exception is IOException || exception is InvalidDataException
            || exception is UnauthorizedAccessException || exception is ArgumentException
            || exception is NotSupportedException || exception is System.Security.SecurityException
            || exception is System.Security.Cryptography.CryptographicException)
        {
            rejection = $"The exact recovery source could not prove bounded protected evidence ({OwnedSavePrefixReader.FailureReason(exception)}).";
        }
        lease?.Dispose();
        lease = null;
        primaryLease?.Dispose();
        primaryLease = null;
        return false;
    }

    // The legacy default uses only a native header on researched builds. A
    // trial must bind the entire selected file at prepare and again at commit,
    // preserving the source selector's progress and freshness constraints.
    private static bool ValidateTrialRestart(OwnedWorldResumeTicket ticket, OwnedWorldResumeSourceKind source,
        OwnedSaveRecoveryLease lease, out string rejection)
    {
        var lastExit = source == OwnedWorldResumeSourceKind.LastExit;
        var selected = OwnedWorldResumeSourceSelector.Select(!string.IsNullOrWhiteSpace(ticket.QuarantineActionId),
            ticket.MinimumGameTick, ticket.IssuedAtUtc,
            lastExit ? lease.WrittenAtUtc : null, lastExit ? lease.Prefix.GameTick : null,
            lastExit ? null : lease.WrittenAtUtc, lastExit ? null : lease.Prefix.GameTick, TimeSpan.FromSeconds(2));
        GameSave.ReadHeader(ResolveNativeResumeSource(source, ticket.OwnedSaveName), false, out var header);
        if (ticket.GameplayJournalCheckpoint is null || selected != source || !lease.Prefix.Peaceful
            || lease.Prefix.GameVersion != ticket.GameVersion || header?.gameTick != lease.Prefix.GameTick)
        {
            rejection = "Trial restart needs the original Journal, matching peaceful version, fresh file and exact native tick.";
            return false;
        }
        rejection = string.Empty;
        return true;
    }

    private bool TryResolveResumeSource(
        OwnedWorldResumeTicket ticket,
        out OwnedWorldResumeSourceKind resumeSource,
        out string rejection)
    {
        resumeSource = OwnedWorldResumeSourceKind.None;
        rejection = string.Empty;
        if (IsLiveDspProcess(ticket.SourceProcessId))
        {
            rejection = "The source DSP process is still running; no restart source can yet prove a completed shutdown.";
            return false;
        }

        if (_tickets.Admission.IsTrial)
        {
            // No speculative ReadHeader on an unknown layout or unrelated slot.
            // ValidateTrialRestart checks the selected lease before any dispatch.
            resumeSource = string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
                ? OwnedWorldResumeSourceKind.OwnedPrimary : OwnedWorldResumeSourceKind.LastExit;
            return true;
        }

        TryReadSaveEvidence(GameSave.LastExit, out var lastExitWrittenAt, out var lastExitGameTick);
        TryReadSaveEvidence(ticket.OwnedSaveName, out var ownedPrimaryWrittenAt, out var ownedPrimaryGameTick);
        resumeSource = OwnedWorldResumeSourceSelector.Select(
            !string.IsNullOrWhiteSpace(ticket.QuarantineActionId),
            ticket.MinimumGameTick,
            ticket.IssuedAtUtc,
            lastExitWrittenAt,
            lastExitGameTick,
            ownedPrimaryWrittenAt,
            ownedPrimaryGameTick,
            TimeSpan.FromSeconds(2));
        if (resumeSource == OwnedWorldResumeSourceKind.None)
        {
            rejection = string.IsNullOrWhiteSpace(ticket.QuarantineActionId)
                ? "The exact ticket-bound primary owned save is not fresh enough or its header is older than the planned-restart minimum game tick."
                : "DSP's fixed LastExit slot is not fresh enough or its header is older than the quarantine-recovery minimum game tick.";
            return false;
        }

        return true;
    }

    private bool TryResolveRemotePrimaryPayload(OwnedWorldResumeTicket ticket, PrepareOwnedWorldResumeRequest request,
        string provenance, out OwnedWorldResumePlanPayload? payload, out OwnedSaveRecoveryLease? source,
        out OwnedSaveRecoveryLease? primary, out string rejection)
    {
        payload = null; source = null; primary = null; rejection = string.Empty;
        _sessions.BeginRemotePrimaryDecision();
        if (!_sessions.RequiresRemoteResumeEvidence)
        {
            rejection = "remote_primary_original_remote_journey_required";
            _sessions.RecordRemotePrimarySourceFailure(rejection, "original_remote_journey_present"); return false;
        }
        if (ticket.SourceProcessId != Process.GetCurrentProcess().Id && IsLiveDspProcess(ticket.SourceProcessId))
        {
            rejection = "The source DSP process is still running; no remote-primary recovery is permitted.";
            _sessions.RecordRemotePrimarySourceFailure(rejection, "single_source_process"); return false;
        }
        FileStream? journal = null;
        OwnedSaveRecoveryLease? progress = null;
        VoyagerRemoteResumeEvidence? evidence = null;
        try
        {
            var primaryPath = GameSave.SavePath(ticket.OwnedSaveName);
            if (request.RestoreRenamedLastExitIdentity && (File.GetAttributes(primaryPath) & FileAttributes.ReparsePoint) != 0)
            { rejection = "remote_primary_renamed_primary_not_regular"; return false; }
            source = OwnedSaveRecoveryLease.Open(primaryPath, ticket.OwnedSaveName, _tickets.Admission);
            primary = OwnedSaveRecoveryLease.Open(primaryPath, ticket.OwnedSaveName, _tickets.Admission);
            var lastExitPath = GameSave.SavePath(GameSave.LastExit);
            if (request.RestoreRenamedLastExitIdentity)
            {
                if (!File.Exists(lastExitPath))
                { rejection = "remote_primary_renamed_last_exit_missing"; return false; }
                progress = OwnedSaveRecoveryLease.OpenForRenamedLastExit(lastExitPath, ticket.OwnedSaveName, _tickets.Admission);
                if (progress.Prefix.MatchesExpectedIdentity || !progress.IsBoundToIdentity(ticket.OwnedSaveName)
                    || progress.ContentFingerprint != request.ExpectedRenamedLastExitContentHash
                    || progress.Prefix.GameTick != request.SurfaceRecoveryExpectedSourceGameTick
                    || progress.Prefix.GameTick <= primary.Prefix.GameTick
                    || !progress.HasSameNativeWorldIdentity(primary))
                { rejection = "remote_primary_renamed_last_exit_identity_or_progress_unproved"; return false; }
            }
            else if (File.Exists(lastExitPath))
            {
                using var prefix = new FileStream(lastExitPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (OwnedSavePrefixReader.Read(prefix, ticket.OwnedSaveName, _tickets.Admission).MatchesExpectedIdentity)
                    progress = OwnedSaveRecoveryLease.Open(lastExitPath, ticket.OwnedSaveName, _tickets.Admission);
            }
            var knownProgress = Math.Max(ticket.MinimumGameTick, progress?.Prefix.GameTick ?? 0);
            if(request.AcceptUnstoredProgressLoss && request.MinimumRecoveryGameTick is { } disclosed)
                knownProgress=Math.Max(knownProgress,disclosed);
            var sourceKind = OwnedWorldResumeSourceKind.OwnedPrimary;
            // A normal shutdown can cover frames after the last ordinary Save.
            // Use only the fixed LastExit at this exact current credential's
            // boundary; a merely larger tick from another branch is not eligible.
            if (progress is not null && primary.Prefix.GameTick < progress.Prefix.GameTick
                && (request.RestoreRenamedLastExitIdentity || (!request.AcceptUnstoredProgressLoss ? progress.Prefix.GameTick == ticket.MinimumGameTick
                    : request.ExpectedRecoveryGameTick == progress.Prefix.GameTick
                        && progress.Prefix.GameTick <= ticket.MinimumGameTick))
                && progress.Prefix.GameVersion == ticket.GameVersion && progress.Prefix.Peaceful)
            {
                source.Dispose();
                source = request.RestoreRenamedLastExitIdentity
                    ? OwnedSaveRecoveryLease.OpenForRenamedLastExit(lastExitPath, ticket.OwnedSaveName, _tickets.Admission)
                    : OwnedSaveRecoveryLease.Open(lastExitPath, ticket.OwnedSaveName, _tickets.Admission);
                sourceKind = OwnedWorldResumeSourceKind.LastExit;
            }
            journal = _tickets.OpenReauthorizationJournalLease(ticket, provenance, savedWorldOpenOnly: true);
            var journalHash = FlightCheckpointStore.HashResumeRecord(journal);
            var proposal = new VoyagerRecoveryWindowProposal(request.RecoveryDeadlineUtc!.Value, request.RecoveryScope,
                request.MaximumChargeGameTicks, request.MaximumChargeWallSeconds, request.AdditionalVoyagerGameTicks, request.SurfaceRecoveryTarget);
            if (!_sessions.TryOpenRemoteResumeEvidence(ticket, source, primary, out evidence, out rejection, proposal,
                validatedJournalHash: journalHash, remotePrimaryRequest: request, progressLastExit: progress)) return false;
            progress = null; // The fresh evidence holds any matching fixed LastExit through admission.
            payload = new OwnedWorldResumePlanPayload(ticket, sourceKind, request,
                source, provenance, _sessions.Revision, primary.Fingerprint, evidence, journal, journalHash,
                savedOpenKnownProgressTick: knownProgress);
            return true;
        }
        catch (Exception exception)
        {
            rejection = "remote_primary_full_evidence_unavailable:" + OwnedSavePrefixReader.FailureReason(exception);
            _sessions.RecordRemotePrimarySourceFailure(rejection, "complete_primary_source_and_journal_leases", exception.GetType().Name);
            return false;
        }
        finally
        {
            if (payload is null)
            { source?.Dispose(); source = null; primary?.Dispose(); primary = null; journal?.Dispose(); evidence?.Dispose(); progress?.Dispose(); }
        }
    }

    private static void TryReadSaveEvidence(
        string saveName,
        out DateTimeOffset? writtenAtUtc,
        out long? gameTick)
    {
        writtenAtUtc = null;
        gameTick = null;
        try
        {
            var path = GameSave.SavePath(saveName);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            GameSave.ReadHeader(saveName, false, out var header);
            if (header is null || header.gameTick < 0)
            {
                return;
            }

            writtenAtUtc = new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
            gameTick = header.gameTick;
        }
        catch (Exception exception) when (
            exception is IOException
            || exception is UnauthorizedAccessException
            || exception is ArgumentException
            || exception is NotSupportedException)
        {
            writtenAtUtc = null;
            gameTick = null;
        }
    }

    private static string ResolveNativeResumeSource(OwnedWorldResumeSourceKind source, string ownedSaveName)
    {
        switch (source)
        {
            case OwnedWorldResumeSourceKind.OwnedPrimary: return ownedSaveName;
            case OwnedWorldResumeSourceKind.LastExit: return GameSave.LastExit;
            case OwnedWorldResumeSourceKind.FixedAutoSave0: return GameSave.AutoSave0;
            default: throw new InvalidOperationException("No supported exact recovery source was prepared.");
        }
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

    private static OwnedWorldResumeResult CloneAsReplay(OwnedWorldResumeResult result) =>
        new OwnedWorldResumeResult
        {
            ActionId = result.ActionId,
            Accepted = result.Accepted,
            IdempotentReplay = true,
            State = result.State,
        };

    private sealed class OwnedWorldResumePlanPayload
    {
        private readonly int? _expectedPlanetId;
        public OwnedWorldResumePlanPayload(
            OwnedWorldResumeTicket ticket,
            OwnedWorldResumeSourceKind resumeSource,
            PrepareOwnedWorldResumeRequest request,
            OwnedSaveRecoveryLease? lease,
            string provenance,
            long revision,
            string primaryFingerprint = "", VoyagerRemoteResumeEvidence? remoteEvidence = null,
            FileStream? remoteJournalLease = null, string remoteJournalFingerprint = "", string remoteCredentialFingerprint = "",
            RemoteResumeCredentialLease? remoteCredentialLease = null, long? savedOpenKnownProgressTick = null,
            CompletedHomeSaveContinuationProof? completedHomeSaveContinuation = null, int? expectedPlanetId = null,
            string consumedSavedDataParentToken = "", string consumedSavedDataAncestryFingerprint = "",
            ClosedHomeSaveContinuationProof? closedHomeSaveContinuation = null)
        {
            if (string.IsNullOrEmpty(consumedSavedDataParentToken) != string.IsNullOrEmpty(consumedSavedDataAncestryFingerprint))
                throw new InvalidOperationException("consumed_saved_data_parent_binding_incomplete");
            Ticket = ticket;
            SavedOpenKnownProgressTick = savedOpenKnownProgressTick ?? ticket.MinimumGameTick;
            CompletedHomeSaveContinuation = completedHomeSaveContinuation?.Copy();
            ClosedHomeSaveContinuation = closedHomeSaveContinuation?.Copy();
            _expectedPlanetId = expectedPlanetId;
            Provenance = provenance;
            ResumeSource = resumeSource;
            RemoteEvidence = remoteEvidence;
            RemoteJournalLease = remoteJournalLease;
            RemoteCredentialFingerprint = remoteCredentialFingerprint;
            RemoteCredentialLease = remoteCredentialLease;
            ConsumedSavedDataParentToken = consumedSavedDataParentToken;
            ConsumedSavedDataAncestryFingerprint = consumedSavedDataAncestryFingerprint;
            Request = new PrepareOwnedWorldResumeRequest
            {
                ResumeToken = request.ResumeToken,
                RecoveryMode = request.RecoveryMode,
                ContinueCompletedHomeSave = request.ContinueCompletedHomeSave,
                ContinueClosedHomeSave = request.ContinueClosedHomeSave,
                UserConfirmedInConversation = request.UserConfirmedInConversation,
                AcceptUnstoredProgressLoss = request.AcceptUnstoredProgressLoss,
                MinimumRecoveryGameTick = request.MinimumRecoveryGameTick,
                ExpectedRecoveryGameTick = request.ExpectedRecoveryGameTick,
                RecoveryDeadlineUtc = request.RecoveryDeadlineUtc, RecoveryScope = request.RecoveryScope,
                MaximumChargeGameTicks = request.MaximumChargeGameTicks, MaximumChargeWallSeconds = request.MaximumChargeWallSeconds,
                AdditionalVoyagerGameTicks = request.AdditionalVoyagerGameTicks,
                SurfaceRecoveryTarget = VoyagerSurfaceRecoveryPolicy.CopyTarget(request.SurfaceRecoveryTarget),
                SurfaceRecoveryExpectedSourceGameTick = request.SurfaceRecoveryExpectedSourceGameTick,
                RestoreRenamedLastExitIdentity = request.RestoreRenamedLastExitIdentity,
                ExpectedRenamedLastExitContentHash = request.ExpectedRenamedLastExitContentHash,
                PriorConsumedResumeToken = request.PriorConsumedResumeToken, PriorSourceFingerprint = request.PriorSourceFingerprint,
                PriorLegacySourceFingerprint = request.PriorLegacySourceFingerprint,
                PriorIntermediateSourceFingerprint = request.PriorIntermediateSourceFingerprint,
                PriorActionKnownTerminalFailed = request.PriorActionKnownTerminalFailed,
                PriorActionKnownTerminalCompleted = request.PriorActionKnownTerminalCompleted,
                ExpectedRemoteRecoveryContextFingerprint = request.ExpectedRemoteRecoveryContextFingerprint,
                LegacyLocalMoveUnknownEvidenceJson = request.LegacyLocalMoveUnknownEvidenceJson,
                ExpectedLegacyLocalMoveUnknownEvidenceHash = request.ExpectedLegacyLocalMoveUnknownEvidenceHash,
            };
            MinimumGameTick = lease?.Prefix.GameTick ?? ticket.MinimumGameTick;
            var fingerprint = CanonicalStateHash.Combine(
                "resume-owned-world",
                provenance,
                revision,
                ticket.ResumeToken,
                ticket.OwnedSaveName,
                ticket.SourceSessionId,
                ticket.SourceProcessId,
                ticket.SourceBridgeInstanceId,
                ticket.GameVersion,
                ticket.ExpectedPlanetId,
                ticket.MinimumGameTick,
                ticket.GameplayJournalCheckpoint?.Version ?? 0,
                ticket.GameplayJournalCheckpoint?.JournalId ?? string.Empty,
                ticket.GameplayJournalCheckpoint?.TrackingMode ?? string.Empty,
                ticket.GameplayJournalCheckpoint?.HistoricalCoverageComplete ?? false,
                ticket.GameplayJournalCheckpoint?.TrackingStartedAtGameTick ?? 0L,
                ticket.GameplayJournalCheckpoint?.MinimumDurableThroughSequence ?? 0L,
                ticket.QuarantineActionId,
                ticket.IssuedAtUtc,
                ticket.ExpiresAtUtc,
                resumeSource,
                Request.RecoveryMode,
                Request.UserConfirmedInConversation,
                Request.MinimumRecoveryGameTick,
                Request.ExpectedRecoveryGameTick,
                lease?.Fingerprint ?? string.Empty,
                primaryFingerprint, remoteEvidence?.Fingerprint ?? string.Empty, remoteJournalFingerprint, remoteCredentialFingerprint,
                Request.RecoveryDeadlineUtc, Request.RecoveryScope, Request.MaximumChargeGameTicks, Request.MaximumChargeWallSeconds);
            Fingerprint = ReturnOnlyContinuation ? remoteEvidence!.ReturnOnlySource!.Fingerprint : SavedWorldOpenOnly
                ? CanonicalStateHash.Combine(ExactLastExitOpen ? "open-saved-last-exit-v1" : "open-saved-primary-v1", fingerprint, SavedOpenKnownProgressTick, Request.AcceptUnstoredProgressLoss,
                    Request.MinimumRecoveryGameTick, Request.ExpectedRecoveryGameTick)
                : RemotePrimaryRecovery
                ? CanonicalStateHash.Combine("authorize-remote-primary-recovery-v1", fingerprint, SavedOpenKnownProgressTick,
                    Request.AcceptUnstoredProgressLoss, Request.MinimumRecoveryGameTick, Request.ExpectedRecoveryGameTick)
                : CompletedRemoteContinuation
                ? CanonicalStateHash.Combine("resume-owned-world-completed-remote-continuation-v1", fingerprint,
                    Request.ExpectedRemoteRecoveryContextFingerprint, Request.PriorConsumedResumeToken, Request.PriorActionKnownTerminalCompleted,
                    remoteCredentialLease?.RawFingerprint ?? string.Empty)
                : FailedRemoteReauthorization
                ? CanonicalStateHash.Combine("resume-owned-world-failed-remote-reauthorization-v1", fingerprint,
                    Request.ExpectedRemoteRecoveryContextFingerprint, Request.PriorConsumedResumeToken, Request.PriorActionKnownTerminalFailed,
                    remoteCredentialLease?.RawFingerprint ?? string.Empty)
                : !OwnedWorldRecoveryPolicy.HasPriorFailedResumeWitness(Request) ? fingerprint
                : CanonicalStateHash.Combine("resume-owned-world-prior-failed-v1", fingerprint,
                    Request.PriorConsumedResumeToken, Request.PriorSourceFingerprint, Request.PriorActionKnownTerminalFailed);
            if (!string.IsNullOrEmpty(ConsumedSavedDataAncestryFingerprint))
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-consumed-saved-data-ancestry-v1",
                    Fingerprint, ConsumedSavedDataAncestryFingerprint,
                    CanonicalStateHash.Combine("consumed-saved-data-parent-v1", ConsumedSavedDataParentToken));
            if (!string.IsNullOrEmpty(Request.PriorLegacySourceFingerprint))
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-prior-failed-v2", Fingerprint,
                    Request.PriorLegacySourceFingerprint);
            if (!string.IsNullOrEmpty(Request.PriorIntermediateSourceFingerprint))
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-prior-failed-v3", Fingerprint,
                    Request.PriorIntermediateSourceFingerprint);
            if (CompletedHomeSaveContinuation is { } homeSave)
            {
                Fingerprint = CanonicalStateHash.Combine("completed-home-save-only-v1", Fingerprint,
                    homeSave.JourneyId, homeSave.ReturnActionId, homeSave.OriginalFailedActionId,
                    homeSave.NativeContinuationActionId,
                    homeSave.CheckpointId, homeSave.CheckpointFingerprint, homeSave.CheckpointGameTick,
                    homeSave.NativeHealthVerifiedGameTick, homeSave.LastAttemptStartedGameTick,
                    homeSave.SuccessfulFlightGameTick, homeSave.LastLandedGameTick, homeSave.HomePlanetId,
                    homeSave.SourceGameTick, homeSave.SourceFileFingerprint, homeSave.SourceContentFingerprint,
                    homeSave.JournalId, homeSave.JournalMinimumDurableThroughSequence);
                homeSave.PlanDigest = Fingerprint;
            }
            if (ClosedHomeSaveContinuation is { } closedHomeSave)
            {
                Fingerprint = CanonicalStateHash.Combine("closed-home-save-only-v1", Fingerprint,
                    closedHomeSave.JourneyId, closedHomeSave.CompletedSaveActionId,
                    closedHomeSave.CompletedSaveGameTick, closedHomeSave.CompletedSaveFingerprint,
                    closedHomeSave.PriorOpenActionId, closedHomeSave.CheckpointId,
                    closedHomeSave.CheckpointFingerprint, closedHomeSave.CheckpointGameTick,
                    closedHomeSave.LastLandedGameTick, closedHomeSave.HomePlanetId,
                    closedHomeSave.OriginalTicketMinimumGameTick,
                    closedHomeSave.OriginalTicketFingerprint, closedHomeSave.AncestryFingerprint,
                    closedHomeSave.JourneyFingerprint, closedHomeSave.CheckpointRecordFingerprint,
                    closedHomeSave.CurrentPrimaryGameTick, closedHomeSave.CurrentPrimaryFileFingerprint,
                    closedHomeSave.SourceGameTick, closedHomeSave.SourceFileFingerprint,
                    closedHomeSave.SourceContentFingerprint, closedHomeSave.JournalId,
                    closedHomeSave.JournalMinimumDurableThroughSequence);
                closedHomeSave.PlanDigest = Fingerprint;
            }
            if (LegacyLocalMoveUnknown)
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-legacy-local-move-unknown-v1", Fingerprint,
                    Request.ExpectedLegacyLocalMoveUnknownEvidenceHash);
            if (Request.SurfaceRecoveryTarget is { } surfaceTarget)
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-surface-recovery-v1", Fingerprint,
                    surfaceTarget.X, surfaceTarget.Y, surfaceTarget.Z, VoyagerSurfaceRecoveryPolicy.MaximumWorkGameTicks,
                    VoyagerSurfaceRecoveryPolicy.MaximumWallSeconds);
            if (Request.SurfaceRecoveryExpectedSourceGameTick.HasValue)
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-surface-expected-tick-v1", Fingerprint,
                    Request.SurfaceRecoveryExpectedSourceGameTick);
            if (Request.RestoreRenamedLastExitIdentity)
                Fingerprint = CanonicalStateHash.Combine("resume-owned-world-renamed-last-exit-v1", Fingerprint,
                    Request.ExpectedRenamedLastExitContentHash);
        }

        public OwnedWorldResumeTicket Ticket { get; }
        public long SavedOpenKnownProgressTick { get; }
        public string ConsumedSavedDataParentToken { get; }
        public string ConsumedSavedDataAncestryFingerprint { get; }

        public OwnedWorldResumeSourceKind ResumeSource { get; }

        public PrepareOwnedWorldResumeRequest Request { get; }

        public bool VerifiedRecovery => Request.RecoveryMode == OwnedWorldResumeModes.VerifiedNewerLastExit;
        public VoyagerRemoteResumeEvidence? RemoteEvidence { get; }
        public CompletedHomeSaveContinuationProof? CompletedHomeSaveContinuation { get; }
        public ClosedHomeSaveContinuationProof? ClosedHomeSaveContinuation { get; }
        public FileStream? RemoteJournalLease { get; }
        public string RemoteCredentialFingerprint { get; }
        public RemoteResumeCredentialLease? RemoteCredentialLease { get; }
        public bool FailedRemoteReauthorization => Request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFailedRemoteLastExit;
        public bool CompletedRemoteContinuation => Request.RecoveryMode == OwnedWorldResumeModes.ContinueCompletedRemoteLastExit;
        public bool ExactLastExitOpen => Request.RecoveryMode == OwnedWorldResumeModes.OpenSavedLastExit;
        public bool SavedWorldOpenOnly => Request.RecoveryMode == OwnedWorldResumeModes.OpenSavedPrimary || ExactLastExitOpen;
        public bool HomePrimaryDiscard => Request.RecoveryMode == OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard;
        public bool RemotePrimaryRecovery => Request.RecoveryMode == OwnedWorldResumeModes.AuthorizeRemotePrimaryRecovery;
        public bool FailedLandingRecovery => Request.RecoveryMode == OwnedWorldResumeModes.AuthorizeFailedLandingLastExit;
        public int ExpectedPlanetId => FailedLandingRecovery ? RemoteEvidence!.Journey.RemotePlanetId!.Value
            : ClosedHomeSaveContinuation?.HomePlanetId ?? CompletedHomeSaveContinuation?.HomePlanetId ?? _expectedPlanetId ?? Ticket.ExpectedPlanetId;
        public bool ReturnOnlyContinuation => Request.RecoveryMode == OwnedWorldResumeModes.ResumeReturnOnlyTask;
        public bool RemoteContinuation => RemoteEvidence is not null;
        public bool LegacyLocalMoveUnknown => !string.IsNullOrEmpty(RemoteEvidence?.LegacyLocalMoveUnknownEvidenceHash);
        public bool RequiresConfirmation => Reauthorizing || RemoteContinuation;

        public bool FixedAutosaveRecovery => OwnedWorldAutosaveRecoveryPolicy.IsFixedAutosaveMode(Request.RecoveryMode);

        public bool ActiveFixedAutosaveRecovery => Request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeFixedAutosave0;

        public bool PreapprovedExpiredAutosaveRecovery => Request.RecoveryMode == OwnedWorldResumeModes.ReauthorizePreapprovedExpiredAutosave0;

        public bool VersionChangedPrimary => Request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeVersionChangedPrimary;

        public bool ActiveCredentialReauthorization => ActiveFixedAutosaveRecovery || VersionChangedPrimary;

        public bool Reauthorizing => Request.RecoveryMode == OwnedWorldResumeModes.ReauthorizeExpiredPrimary
            || FixedAutosaveRecovery || VersionChangedPrimary || SavedWorldOpenOnly || HomePrimaryDiscard;

        public string Provenance { get; }

        public long MinimumGameTick { get; }

        public long? RequiredProgressFloorGameTick { get; private set; }

        public string Fingerprint { get; private set; }

        public void BindRequiredProgressFloor(long requiredProgressFloorGameTick)
        {
            if (!ActiveFixedAutosaveRecovery || requiredProgressFloorGameTick < 0 || RequiredProgressFloorGameTick.HasValue)
                throw new InvalidOperationException("fixed_autosave_progress_floor_binding_invalid");
            RequiredProgressFloorGameTick = requiredProgressFloorGameTick;
            Fingerprint = CanonicalStateHash.Combine("fixed-autosave0-required-progress-floor-v1",
                Fingerprint, requiredProgressFloorGameTick);
        }
    }

    private sealed class OwnedWorldResumeAction
    {
        public int ExpectedPlanetId { get; set; }
        public string? NativeLoadObservationError { get; set; }
        public bool RemoteContinuation { get; set; }
        public bool SavedWorldOpenOnly { get; set; }
        public bool HomePrimaryDiscard { get; set; }
        public bool Reauthorizing { get; set; }
        public bool FreshRequiresRenewedTicket { get; set; }
        public bool FailedRemoteReauthorization { get; set; }
        public ActionResultSnapshot? TerminalResult { get; set; }

        public string ActionId { get; set; } = string.Empty;

        public OwnedWorldResumeTicket Ticket { get; set; } = null!;

        public OwnedWorldResumeSourceKind ResumeSource { get; set; }

        public long MinimumGameTick { get; set; }
    }
}
