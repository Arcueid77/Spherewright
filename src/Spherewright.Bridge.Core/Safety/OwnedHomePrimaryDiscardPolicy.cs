using Spherewright.Contracts.Sessions;

namespace Spherewright.Bridge.Core.Safety;

/// <summary>Resume the latest durable Home primary after the owner discards only live progress.</summary>
public static class OwnedHomePrimaryDiscardPolicy
{
    public const int EvidenceVersion = 1;

    public static string? ValidateRequest(PrepareOwnedWorldResumeRequest request)
    {
        if (request.RecoveryMode != OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard
            || !request.AcceptUnstoredProgressLoss || request.AdditionalVoyagerGameTicks != 0
            || request.SurfaceRecoveryTarget is not null || request.SurfaceRecoveryExpectedSourceGameTick.HasValue
            || request.RestoreRenamedLastExitIdentity || !string.IsNullOrEmpty(request.ExpectedRenamedLastExitContentHash))
            return "Home recovery requires explicit acceptance of the discarded live interval and adds no travel, charge or time authority.";
        return OwnedSavedWorldOpenPolicy.ValidatePrimaryAccessFields(request);
    }

    public static string? ValidateCandidate(PrepareOwnedWorldResumeRequest request, long knownProgressFloor,
        string ticketVersion, string currentVersion, OwnedSavePrefixEvidence source, OwnedSavePrefixEvidence? sameWorldLastExit)
    {
        if (ValidateRequest(request) is { } error) return error;
        if (!source.MatchesExpectedIdentity || !source.Peaceful || source.Sandbox || source.GameVersion != currentVersion
            || ticketVersion != currentVersion)
            return "Home recovery requires the complete protected primary in the same Native version.";
        if (sameWorldLastExit is not null && (sameWorldLastExit.GameTick > source.GameTick
            || sameWorldLastExit.GameVersion != currentVersion || !sameWorldLastExit.Peaceful || sameWorldLastExit.Sandbox))
            return "A newer or incompatible durable LastExit prevents discarding only the unsaved interval.";
        if (request.ExpectedRecoveryGameTick != source.GameTick || request.MinimumRecoveryGameTick < knownProgressFloor)
            return "The disclosed primary tick or the observed progress floor no longer covers the protected source.";
        return null;
    }

    public static bool HasMatchingEcho(PrepareOwnedWorldResumeRequest request, PreparedOwnedWorldResumePlan plan) =>
        plan.Prepared && plan.RecoveryMode == OwnedWorldResumeModes.ResumeHomePrimaryAfterDiscard
        && plan.RecoveryEvidenceVersion == EvidenceVersion && plan.ExactEmbeddedIdentityVerified
        && plan.UserConfirmationRequired && !plan.CommitAllowedNow && !plan.OpensSavedWorldOnly
        && !plan.RemotePrimaryRecoveryAuthorizationUsed && plan.NewChargingProhibited
        && plan.CandidateGameTick == plan.MinimumGameTick && plan.MinimumGameTick == request.ExpectedRecoveryGameTick
        && plan.DiscardedUnstoredProgressGameTicks == request.MinimumRecoveryGameTick - request.ExpectedRecoveryGameTick
        && !string.IsNullOrWhiteSpace(plan.ConfirmationDigest);
}
