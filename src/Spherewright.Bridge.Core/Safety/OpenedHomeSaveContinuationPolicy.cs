namespace Spherewright.Bridge.Core.Safety;

/// <summary>
/// Admits one normal, exact-file-verified Home Save after a saved LastExit was
/// opened paused. It is a handoff from file-open-only authority to a fresh
/// current-tick credential; it never resumes or replays a prior action.
/// </summary>
public static class OpenedHomeSaveContinuationPolicy
{
    public static string? Validate(OpenedHomeSaveContinuationEvidence evidence)
    {
        if (evidence is null) return "opened_home_continuation_evidence_missing";
        if (!Guid.TryParse(evidence.OpenActionId, out _) || !Guid.TryParse(evidence.SessionId, out _)
            || !Guid.TryParse(evidence.TicketSessionId, out _))
            return "opened_home_continuation_identity_missing";
        if (evidence.OpenActionId != evidence.QuarantineActionId
            || evidence.SessionId != evidence.TicketSessionId)
            return "opened_home_continuation_action_or_session_changed";
        var acceptedPrimaryOpen = evidence.ExactSavedPrimary && evidence.AcceptedPrimaryLossProofValid
            && evidence.LastExitComparisonUnchanged;
        if ((!evidence.ExactLastExit && !acceptedPrimaryOpen)
            || !evidence.NativeOpenCompleted || !evidence.OriginalActionTerminalCompleted)
            return "opened_home_continuation_requires_completed_exact_last_exit_or_accepted_primary";
        if (!evidence.NativePaused || evidence.SourceGameTick < 0 || evidence.CurrentGameTick != evidence.SourceGameTick)
            return "opened_home_continuation_native_tick_or_pause_changed";
        if (!evidence.ProgressFloorCovered && !acceptedPrimaryOpen)
            return "opened_home_continuation_observed_progress_floor_unproved";
        if (evidence.HomePlanetId <= 0 || evidence.NativeHomePlanetId != evidence.HomePlanetId
            || evidence.RequestedPlanetId != evidence.HomePlanetId
            || evidence.LocalPlanetId != evidence.HomePlanetId || evidence.PlayerPlanetId != evidence.HomePlanetId)
            return "opened_home_continuation_home_identity_changed";
        if (!evidence.OwnedIdentityMatches || !evidence.Peaceful || !evidence.CurrentVersionMatches)
            return "opened_home_continuation_owned_native_identity_unproved";
        if (!OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(evidence.ExpectedSourceFileFingerprint)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(evidence.CurrentSourceFileFingerprint)
            || evidence.ExpectedSourceFileFingerprint != evidence.CurrentSourceFileFingerprint
                && !(acceptedPrimaryOpen && evidence.AllowSavedPrimaryAfterSave)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(evidence.ExpectedSourceContentFingerprint)
            || !OwnedWorldRecoveryPolicy.IsCanonicalFingerprint(evidence.CurrentSourceContentFingerprint)
            || evidence.ExpectedSourceContentFingerprint != evidence.CurrentSourceContentFingerprint
                && !(acceptedPrimaryOpen && evidence.AllowSavedPrimaryAfterSave))
            return evidence.ExactSavedPrimary
                ? "opened_home_continuation_opened_primary_full_file_changed"
                : "opened_home_continuation_last_exit_full_file_changed";
        if (!evidence.JournalMatches || !evidence.OnlySavedOpenQuarantine)
            return "opened_home_continuation_journal_or_quarantine_unproved";
        if (!evidence.NoPendingNativeWork)
            return "opened_home_continuation_native_work_pending";
        if (!evidence.NoActiveVoyagerBudget)
            return "opened_home_continuation_active_or_unknown_voyager_budget";
        return null;
    }
}

public sealed class OpenedHomeSaveContinuationEvidence
{
    public string OpenActionId { get; set; } = string.Empty;
    public string QuarantineActionId { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public string TicketSessionId { get; set; } = string.Empty;
    public bool ExactLastExit { get; set; }
    public bool ExactSavedPrimary { get; set; }
    public bool AcceptedPrimaryLossProofValid { get; set; }
    public bool LastExitComparisonUnchanged { get; set; }
    public bool AllowSavedPrimaryAfterSave { get; set; }
    public bool NativeOpenCompleted { get; set; }
    public bool OriginalActionTerminalCompleted { get; set; }
    public bool NativePaused { get; set; }
    public long SourceGameTick { get; set; }
    public long CurrentGameTick { get; set; }
    public bool ProgressFloorCovered { get; set; }
    public int HomePlanetId { get; set; }
    public int NativeHomePlanetId { get; set; }
    public int RequestedPlanetId { get; set; }
    public int LocalPlanetId { get; set; }
    public int PlayerPlanetId { get; set; }
    public bool OwnedIdentityMatches { get; set; }
    public bool Peaceful { get; set; }
    public bool CurrentVersionMatches { get; set; }
    public string ExpectedSourceFileFingerprint { get; set; } = string.Empty;
    public string CurrentSourceFileFingerprint { get; set; } = string.Empty;
    public string ExpectedSourceContentFingerprint { get; set; } = string.Empty;
    public string CurrentSourceContentFingerprint { get; set; } = string.Empty;
    public bool JournalMatches { get; set; }
    public bool OnlySavedOpenQuarantine { get; set; }
    public bool NoPendingNativeWork { get; set; }
    public bool NoActiveVoyagerBudget { get; set; }
}
