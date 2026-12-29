namespace Spherewright.Contracts.Sessions;

public static class OwnedWorldResumeModes
{
    public const string Default = "default";
    public const string VerifiedNewerLastExit = "verified_newer_lastexit";
    public const string ReauthorizeExpiredPrimary = "reauthorize_expired_primary";
    public const string ReauthorizeExpiredAutosave0 = "reauthorize_expired_autosave0";
    public const string ReauthorizeFixedAutosave0 = "reauthorize_fixed_autosave0";
    public const string ReauthorizePreapprovedExpiredAutosave0 = "reauthorize_preapproved_expired_autosave0";
    public const string ReauthorizeVersionChangedPrimary = "reauthorize_version_changed_primary";
    public const string ReauthorizeFailedRemoteLastExit = "reauthorize_failed_remote_last_exit";
    public const string ContinueCompletedRemoteLastExit = "continue_completed_remote_last_exit";
    public const string OpenSavedPrimary = "open_saved_primary";
    public const string ResumeHomePrimaryAfterDiscard = "resume_home_primary_after_discard";
    public const string OpenSavedLastExit = "open_saved_last_exit";
    public const string AuthorizeRemotePrimaryRecovery = "authorize_remote_primary_recovery";
    public const string ResumeReturnOnlyTask = "resume_return_only_task";
    public const string AuthorizeFailedLandingLastExit = "authorize_failed_landing_last_exit";
}

public sealed class PrepareOwnedWorldResumeRequest
{
    public string ResumeToken { get; set; } = string.Empty;

    public string RecoveryMode { get; set; } = OwnedWorldResumeModes.Default;

    /// <summary>Opt in to opening the exact fixed LastExit only to make one normal Save that closes a durably successful home return.</summary>
    public bool ContinueCompletedHomeSave { get; set; }

    /// <summary>Opt in to opening the exact fixed LastExit only to finish one normal Home Save after a previously completed and durably recorded Home Save.</summary>
    public bool ContinueClosedHomeSave { get; set; }

    public bool UserConfirmedInConversation { get; set; }

    /// <summary>Only an exact disclosed primary rollback; never an automatic fallback or task grant.</summary>
    public bool AcceptUnstoredProgressLoss { get; set; }

    public long? MinimumRecoveryGameTick { get; set; }

    public long? ExpectedRecoveryGameTick { get; set; }
    public DateTimeOffset? RecoveryDeadlineUtc { get; set; }
    public string RecoveryScope { get; set; } = string.Empty;
    public long MaximumChargeGameTicks { get; set; }
    public double MaximumChargeWallSeconds { get; set; }
    /// <summary>Separately confirmed allowance above the original journey cap; primary recovery only, never stacked.</summary>
    public long AdditionalVoyagerGameTicks { get; set; }
    /// <summary>Opt-in new bounded Native Move during current-world recovery; never an old Move replay.</summary>
    public Factory.Vector3Snapshot? SurfaceRecoveryTarget { get; set; }
    /// <summary>Caller-observed exact saved tick for a successful-outbound surface source; not authentication of a former live snapshot.</summary>
    public long? SurfaceRecoveryExpectedSourceGameTick { get; set; }
    /// <summary>Explicit fixed-LastExit recovery after a managed world was normally saved under another name; no arbitrary save selection.</summary>
    public bool RestoreRenamedLastExitIdentity { get; set; }
    /// <summary>Exact complete-file SHA-256 independently observed for that fixed LastExit.</summary>
    public string ExpectedRenamedLastExitContentHash { get; set; } = string.Empty;
    public string PriorConsumedResumeToken { get; set; } = string.Empty;
    public string PriorSourceFingerprint { get; set; } = string.Empty;
    public string PriorLegacySourceFingerprint { get; set; } = string.Empty;
    public string PriorIntermediateSourceFingerprint { get; set; } = string.Empty;
    public bool? PriorActionKnownTerminalFailed { get; set; }
    public bool? PriorActionKnownTerminalCompleted { get; set; }
    public string ExpectedRemoteRecoveryContextFingerprint { get; set; } = string.Empty;
    public string LegacyLocalMoveUnknownEvidenceJson { get; set; } = string.Empty;
    public string ExpectedLegacyLocalMoveUnknownEvidenceHash { get; set; } = string.Empty;
}

public sealed class CommitOwnedWorldResumeRequest
{
    public string PlanToken { get; set; } = string.Empty;

    public string IdempotencyKey { get; set; } = string.Empty;

    public bool UserConfirmedInConversation { get; set; }

    public string ConfirmationDigest { get; set; } = string.Empty;
}

public sealed class PreparedOwnedWorldResumePlan
{
    public bool OpensExactLastExitOnly { get; set; }
    public Factory.Vector3Snapshot? SurfaceRecoveryTarget { get; set; }
    public long? SurfaceRecoveryExpectedSourceGameTick { get; set; }
    public bool RenamedLastExitIdentityRestorationPlanned { get; set; }
    public string ExpectedRenamedLastExitContentHash { get; set; } = string.Empty;
    public int SurfaceRecoveryMaximumWorkGameTicks { get; set; }
    public double SurfaceRecoveryMaximumWallSeconds { get; set; }
    public long AdditionalVoyagerGameTicks { get; set; }
    /// <summary>True only when this exact fixed LastExit can be opened for a single ordinary Home Save after a proved completed return.</summary>
    public bool CompletedHomeSaveContinuationUsed { get; set; }
    public string CompletedHomeSaveJourneyId { get; set; } = string.Empty;
    /// <summary>The successful return action that ended at Home.</summary>
    public string CompletedHomeSaveReturnActionId { get; set; } = string.Empty;
    /// <summary>The older failed return action retained by the quarantine ticket.</summary>
    public string CompletedHomeSaveOriginalFailedActionId { get; set; } = string.Empty;
    /// <summary>The Native checkpoint reload action that created this continuation session.</summary>
    public string CompletedHomeSaveNativeContinuationActionId { get; set; } = string.Empty;
    public string CompletedHomeSaveCheckpointId { get; set; } = string.Empty;
    public long? CompletedHomeSaveCheckpointGameTick { get; set; }
    public long? CompletedHomeSaveNativeHealthVerifiedGameTick { get; set; }
    public long? CompletedHomeSaveLastAttemptStartedGameTick { get; set; }
    public long? CompletedHomeSaveSuccessfulFlightGameTick { get; set; }
    public long? CompletedHomeSaveLastLandedGameTick { get; set; }
    public string CompletedHomeSaveSourceFileFingerprint { get; set; } = string.Empty;
    public string CompletedHomeSaveSourceContentFingerprint { get; set; } = string.Empty;
    /// <summary>True only for the one-shot closed-Home-Save continuation of an exact fixed LastExit.</summary>
    public bool ClosedHomeSaveContinuationUsed { get; set; }
    public string ClosedHomeSaveJourneyId { get; set; } = string.Empty;
    public string ClosedHomeSaveCompletedSaveActionId { get; set; } = string.Empty;
    public long? ClosedHomeSaveCompletedSaveGameTick { get; set; }
    public string ClosedHomeSaveCompletedSaveFingerprint { get; set; } = string.Empty;
    public string ClosedHomeSavePriorOpenActionId { get; set; } = string.Empty;
    public string ClosedHomeSaveCheckpointId { get; set; } = string.Empty;
    public long? ClosedHomeSaveCheckpointGameTick { get; set; }
    public long? ClosedHomeSaveLastLandedGameTick { get; set; }
    public long? ClosedHomeSaveOriginalTicketMinimumGameTick { get; set; }
    public string ClosedHomeSaveJournalId { get; set; } = string.Empty;
    public long? ClosedHomeSaveJournalMinimumDurableThroughSequence { get; set; }
    public string ClosedHomeSaveSourceFileFingerprint { get; set; } = string.Empty;
    public string ClosedHomeSaveSourceContentFingerprint { get; set; } = string.Empty;
    public long? ClosedHomeSaveCurrentPrimaryGameTick { get; set; }
    public string ClosedHomeSaveCurrentPrimaryFileFingerprint { get; set; } = string.Empty;
    public long? OriginalJourneyMaximumGameTicks { get; set; }
    public long? EffectiveJourneyMaximumGameTicks { get; set; }
    public bool Prepared { get; set; }

    public string PlanToken { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAtUtc { get; set; }

    public int ExpectedPlanetId { get; set; }

    public long MinimumGameTick { get; set; }

    /// <summary>Ticket-bound known progress floor that an AutoSave0 recovery candidate must cover.</summary>
    public long? RequiredProgressFloorGameTick { get; set; }

    public string RecoveryMode { get; set; } = OwnedWorldResumeModes.Default;

    public int RecoveryEvidenceVersion { get; set; }
    public DateTimeOffset? OriginalJourneyDeadlineUtc { get; set; }
    public DateTimeOffset? EffectiveRecoveryDeadlineUtc { get; set; }
    public string RecoveryScope { get; set; } = string.Empty;
    public long MaximumChargeGameTicks { get; set; }
    public double MaximumChargeWallSeconds { get; set; }
    public bool NativeChargeFeasibilityRequiresFreshCapture { get; set; }
    public bool PriorFailedResumeProvenanceUsed { get; set; }
    public bool PriorFailedResumeV2ProvenanceUsed { get; set; }
    public bool PriorFailedResumeV3ProvenanceUsed { get; set; }
    public bool PriorActionTerminalFailureAttested { get; set; }
    public bool FailedRemoteLastExitReauthorizationUsed { get; set; }
    public bool CompletedRemoteLastExitContinuationUsed { get; set; }
    public bool RemotePrimaryRecoveryAuthorizationUsed { get; set; }
    public bool FailedLandingRecoveryAuthorizationUsed { get; set; }
    public bool CompletedSavedLandingAdmissionUsed { get; set; }
    // Separate source role: an exact saved remote world after a proved successful outbound.
    public bool SuccessfulOutboundSurfaceSourceUsed { get; set; }
    public long? SavedLandingAccountingAnchorGameTick { get; set; }
    public string OriginalFailedFlightActionId { get; set; } = string.Empty;
    public bool PriorActionTerminalCompletionAttested { get; set; }
    public bool NewChargingProhibited { get; set; }
    public ReturnOnlyContinuationPreview? ReturnOnlyContinuation { get; set; }
    public bool OpensSavedWorldOnly { get; set; }
    public bool PreviousAutomationRemainsStopped { get; set; }
    public long? DiscardedUnstoredProgressGameTicks { get; set; }
    public long? ConservedObservedProgressDebitGameTicks { get; set; }
    public DateTimeOffset? InheritedWindowConfirmedAtUtc { get; set; }
    public string RemoteRecoveryContextFingerprint { get; set; } = string.Empty;
    public bool LegacyLocalMoveUnknownProvenanceUsed { get; set; }
    public string LegacyLocalMoveUnknownEvidenceHash { get; set; } = string.Empty;
    public bool LegacyLocalMoveUnknownKindCallerAttested { get; set; }
    public bool NativeOriginalOutcomeProved => false;

    public long? CandidateGameTick { get; set; }
    /// <summary>Covered historical flight witness only; never a checkpoint-load capability.</summary>
    public long? SuccessfulFlightWitnessRetiredAtGameTick { get; set; }

    public bool ExactEmbeddedIdentityVerified { get; set; }

    /// <summary>True when fixed AutoSave0 and the protected primary share the same audited Native world identity.</summary>
    public bool ExactNativeWorldIdentityVerified { get; set; }

    public bool UserConfirmationRequired { get; set; }

    public string SourceGameVersion { get; set; } = string.Empty;

    public string TargetGameVersion { get; set; } = string.Empty;

    // Authenticated Plugin disclosure only. No request field can grant a trial.
    public string? TrialGameVersion { get; set; }

    public string ConfirmationPrompt { get; set; } = string.Empty;

    public string ConfirmationDigest { get; set; } = string.Empty;

    public bool CommitAllowedNow { get; set; }

    public List<WriteBlocker> CommitBlockers { get; set; } = new List<WriteBlocker>();

    public string CompletionCondition { get; set; } = string.Empty;
}

public sealed class ReturnOnlyContinuationPreview
{
    public string OriginalTaskId { get; set; } = string.Empty;
    public long SourceGameTick { get; set; }
    public long OriginalMaximumGameTicks { get; set; }
    public long RemainingGameTicks { get; set; }
    public DateTimeOffset OriginalDeadlineUtc { get; set; }
    public DateTimeOffset EffectiveDeadlineUtc { get; set; }
    public bool NewWallAuthorityRequired { get; set; }
    public bool NewTicksGranted => false;
}

public sealed class OwnedWorldResumeResult
{
    public string ActionId { get; set; } = string.Empty;

    public bool Accepted { get; set; }

    public bool IdempotentReplay { get; set; }

    public string State { get; set; } = string.Empty;
}
