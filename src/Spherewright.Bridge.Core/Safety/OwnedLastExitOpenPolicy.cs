using Spherewright.Contracts.Sessions;

namespace Spherewright.Bridge.Core.Safety;

/// <summary>Exact latest owned LastExit data access, paused and without execution authority.</summary>
public static class OwnedLastExitOpenPolicy
{
    public const int EvidenceVersion = 1;

    public static string? ValidateRequest(PrepareOwnedWorldResumeRequest r)
    {
        if (r.RecoveryMode != OwnedWorldResumeModes.OpenSavedLastExit || r.UserConfirmedInConversation
            || r.AcceptUnstoredProgressLoss || r.MinimumRecoveryGameTick is not long floor || floor < 0
            || r.ExpectedRecoveryGameTick != floor || r.RecoveryDeadlineUtc.HasValue || !string.IsNullOrEmpty(r.RecoveryScope)
            || r.MaximumChargeGameTicks != 0 || r.MaximumChargeWallSeconds != 0 || r.AdditionalVoyagerGameTicks != 0
            || r.ContinueCompletedHomeSave && r.ContinueClosedHomeSave
            || r.SurfaceRecoveryTarget is not null || OwnedWorldRecoveryPolicy.HasPriorFailedResumeWitness(r)
            || r.PriorActionKnownTerminalCompleted.HasValue || !string.IsNullOrEmpty(r.ExpectedRemoteRecoveryContextFingerprint)
            || !string.IsNullOrEmpty(r.LegacyLocalMoveUnknownEvidenceJson) || !string.IsNullOrEmpty(r.ExpectedLegacyLocalMoveUnknownEvidenceHash))
            return "Exact LastExit opening requires equal disclosed current tick/floor and accepts no rollback, execution, charging or outcome authority.";
        return null;
    }

    public static string? ValidateCandidate(PrepareOwnedWorldResumeRequest r,long knownProgress,
        string nativeVersion,OwnedSavePrefixEvidence source)
    {
        if (ValidateRequest(r) is {} error) return error;
        return source.MatchesExpectedIdentity && source.Peaceful && source.GameVersion == nativeVersion
            && source.GameTick == r.ExpectedRecoveryGameTick && source.GameTick >= knownProgress
            ? null : "The complete fixed LastExit must be the exact owned, current-version peaceful source covering all known progress.";
    }

    public static bool ConfirmsEcho(PreparedOwnedWorldResumePlan p) => p.Prepared
        && p.RecoveryMode == OwnedWorldResumeModes.OpenSavedLastExit && p.RecoveryEvidenceVersion == EvidenceVersion
        && p.OpensExactLastExitOnly && p.OpensSavedWorldOnly && p.PreviousAutomationRemainsStopped
        && p.NewChargingProhibited && p.ExactEmbeddedIdentityVerified && p.UserConfirmationRequired
        && !p.CommitAllowedNow && p.CandidateGameTick == p.MinimumGameTick
        && p.DiscardedUnstoredProgressGameTicks == 0 && p.EffectiveRecoveryDeadlineUtc is null
        && p.MaximumChargeGameTicks == 0 && p.MaximumChargeWallSeconds == 0
        && string.IsNullOrEmpty(p.RecoveryScope) && !string.IsNullOrEmpty(p.ConfirmationDigest)
        && (!p.ClosedHomeSaveContinuationUsed || p.CompletedHomeSaveContinuationUsed)
        && (p.CompletedHomeSaveContinuationUsed ? HasCompletedHomeSaveEcho(p) : HasNoCompletedHomeSaveEcho(p))
        && (p.ClosedHomeSaveContinuationUsed ? HasClosedHomeSaveEcho(p) : HasNoClosedHomeSaveEcho(p));

    private static bool HasCompletedHomeSaveEcho(PreparedOwnedWorldResumePlan p) =>
        !string.IsNullOrWhiteSpace(p.CompletedHomeSaveJourneyId)
        && !string.IsNullOrWhiteSpace(p.CompletedHomeSaveReturnActionId)
        && !string.IsNullOrWhiteSpace(p.CompletedHomeSaveOriginalFailedActionId)
        && !string.IsNullOrWhiteSpace(p.CompletedHomeSaveNativeContinuationActionId)
        && p.CompletedHomeSaveReturnActionId != p.CompletedHomeSaveOriginalFailedActionId
        && p.CompletedHomeSaveReturnActionId != p.CompletedHomeSaveNativeContinuationActionId
        && p.CompletedHomeSaveOriginalFailedActionId != p.CompletedHomeSaveNativeContinuationActionId
        && !string.IsNullOrWhiteSpace(p.CompletedHomeSaveCheckpointId)
        && p.CompletedHomeSaveCheckpointGameTick is >= 0
        && p.CompletedHomeSaveNativeHealthVerifiedGameTick is { } healthTick
        && p.CompletedHomeSaveLastAttemptStartedGameTick is { } attemptStartedTick
        && healthTick <= attemptStartedTick
        && p.CompletedHomeSaveSuccessfulFlightGameTick is { } successTick
        && attemptStartedTick <= successTick
        && p.CompletedHomeSaveLastLandedGameTick == successTick
        && p.CompletedHomeSaveCheckpointGameTick <= successTick
        && p.CandidateGameTick >= successTick
        && !string.IsNullOrWhiteSpace(p.CompletedHomeSaveSourceFileFingerprint)
        && !string.IsNullOrWhiteSpace(p.CompletedHomeSaveSourceContentFingerprint);

    private static bool HasNoCompletedHomeSaveEcho(PreparedOwnedWorldResumePlan p) =>
        string.IsNullOrEmpty(p.CompletedHomeSaveJourneyId)
        && string.IsNullOrEmpty(p.CompletedHomeSaveReturnActionId)
        && string.IsNullOrEmpty(p.CompletedHomeSaveOriginalFailedActionId)
        && string.IsNullOrEmpty(p.CompletedHomeSaveNativeContinuationActionId)
        && string.IsNullOrEmpty(p.CompletedHomeSaveCheckpointId)
        && !p.CompletedHomeSaveCheckpointGameTick.HasValue
        && !p.CompletedHomeSaveNativeHealthVerifiedGameTick.HasValue
        && !p.CompletedHomeSaveLastAttemptStartedGameTick.HasValue
        && !p.CompletedHomeSaveSuccessfulFlightGameTick.HasValue
        && !p.CompletedHomeSaveLastLandedGameTick.HasValue
        && string.IsNullOrEmpty(p.CompletedHomeSaveSourceFileFingerprint)
        && string.IsNullOrEmpty(p.CompletedHomeSaveSourceContentFingerprint);

    private static bool HasClosedHomeSaveEcho(PreparedOwnedWorldResumePlan p) =>
        !string.IsNullOrWhiteSpace(p.ClosedHomeSaveJourneyId)
        && p.ClosedHomeSaveJourneyId == p.CompletedHomeSaveJourneyId
        && !string.IsNullOrWhiteSpace(p.ClosedHomeSaveCompletedSaveActionId)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(p.ClosedHomeSaveCompletedSaveFingerprint)
        && !string.IsNullOrWhiteSpace(p.ClosedHomeSavePriorOpenActionId)
        && p.ClosedHomeSavePriorOpenActionId != p.ClosedHomeSaveCompletedSaveActionId
        && p.ClosedHomeSaveCheckpointId == p.CompletedHomeSaveCheckpointId
        && p.ClosedHomeSaveCheckpointGameTick == p.CompletedHomeSaveCheckpointGameTick
        && p.ClosedHomeSaveLastLandedGameTick == p.CompletedHomeSaveLastLandedGameTick
        && p.ClosedHomeSaveCompletedSaveGameTick is { } completedSaveTick
        && p.ClosedHomeSaveLastLandedGameTick is { } landedTick
        && p.ClosedHomeSaveCheckpointGameTick is { } checkpointTick
        && p.ClosedHomeSaveOriginalTicketMinimumGameTick is { } originalMinimumTick
        && p.ClosedHomeSaveCurrentPrimaryGameTick is { } primaryTick
        && p.CandidateGameTick is { } lastExitTick
        && checkpointTick <= landedTick && landedTick <= completedSaveTick
        && completedSaveTick <= originalMinimumTick && originalMinimumTick <= primaryTick
        && primaryTick <= lastExitTick
        && !string.IsNullOrWhiteSpace(p.ClosedHomeSaveJournalId)
        && p.ClosedHomeSaveJournalId.Length <= 128
        && p.ClosedHomeSaveJournalMinimumDurableThroughSequence is >= 0
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(p.ClosedHomeSaveSourceFileFingerprint)
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(p.ClosedHomeSaveSourceContentFingerprint)
        && p.ClosedHomeSaveSourceFileFingerprint == p.CompletedHomeSaveSourceFileFingerprint
        && p.ClosedHomeSaveSourceContentFingerprint == p.CompletedHomeSaveSourceContentFingerprint
        && OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(p.ClosedHomeSaveCurrentPrimaryFileFingerprint);

    private static bool HasNoClosedHomeSaveEcho(PreparedOwnedWorldResumePlan p) =>
        string.IsNullOrEmpty(p.ClosedHomeSaveJourneyId)
        && string.IsNullOrEmpty(p.ClosedHomeSaveCompletedSaveActionId)
        && !p.ClosedHomeSaveCompletedSaveGameTick.HasValue
        && string.IsNullOrEmpty(p.ClosedHomeSaveCompletedSaveFingerprint)
        && string.IsNullOrEmpty(p.ClosedHomeSavePriorOpenActionId)
        && string.IsNullOrEmpty(p.ClosedHomeSaveCheckpointId)
        && !p.ClosedHomeSaveCheckpointGameTick.HasValue
        && !p.ClosedHomeSaveLastLandedGameTick.HasValue
        && !p.ClosedHomeSaveOriginalTicketMinimumGameTick.HasValue
        && string.IsNullOrEmpty(p.ClosedHomeSaveJournalId)
        && !p.ClosedHomeSaveJournalMinimumDurableThroughSequence.HasValue
        && string.IsNullOrEmpty(p.ClosedHomeSaveSourceFileFingerprint)
        && string.IsNullOrEmpty(p.ClosedHomeSaveSourceContentFingerprint)
        && !p.ClosedHomeSaveCurrentPrimaryGameTick.HasValue
        && string.IsNullOrEmpty(p.ClosedHomeSaveCurrentPrimaryFileFingerprint);
}
