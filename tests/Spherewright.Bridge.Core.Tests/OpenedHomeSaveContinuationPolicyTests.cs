using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Game;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class OpenedHomeSaveContinuationPolicyTests
{
    [Fact]
    public void ExactCompletedPausedLastExitWithMatchingDurableEvidenceCanPrepareOneHomeSave()
    {
        var evidence = ValidEvidence();

        Assert.Null(OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void ExactCompletedPausedPrimaryWithDurableAcceptedLossAndUnchangedLastExitCanPrepareOneHomeSave()
    {
        var evidence = ValidEvidence();
        evidence.ExactLastExit = false;
        evidence.ExactSavedPrimary = true;
        evidence.AcceptedPrimaryLossProofValid = true;
        evidence.LastExitComparisonUnchanged = true;
        evidence.ProgressFloorCovered = false;

        Assert.Null(OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("missing_accepted_loss_proof")]
    [InlineData("changed_last_exit")]
    [InlineData("not_primary")]
    public void AcceptedPrimaryContinuationRequiresItsExactProofAndUnchangedLastExit(string fault)
    {
        var evidence = ValidEvidence();
        evidence.ExactLastExit = false;
        evidence.ExactSavedPrimary = true;
        evidence.AcceptedPrimaryLossProofValid = true;
        evidence.LastExitComparisonUnchanged = true;
        evidence.ProgressFloorCovered = false;
        switch (fault)
        {
            case "missing_accepted_loss_proof": evidence.AcceptedPrimaryLossProofValid = false; break;
            case "changed_last_exit": evidence.LastExitComparisonUnchanged = false; break;
            case "not_primary": evidence.ExactSavedPrimary = false; break;
        }

        Assert.Equal("opened_home_continuation_requires_completed_exact_last_exit_or_accepted_primary",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void OnlyConfirmedPostSavePrimaryReadbackMayChangeOpenedPrimaryFileFingerprint()
    {
        var evidence = ValidEvidence();
        evidence.ExactLastExit = false;
        evidence.ExactSavedPrimary = true;
        evidence.AcceptedPrimaryLossProofValid = true;
        evidence.LastExitComparisonUnchanged = true;
        evidence.ProgressFloorCovered = false;
        evidence.CurrentSourceFileFingerprint = Fingerprint('b');
        evidence.CurrentSourceContentFingerprint = Fingerprint('b');

        Assert.Equal("opened_home_continuation_opened_primary_full_file_changed",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
        evidence.AllowSavedPrimaryAfterSave = true;
        Assert.Null(OpenedHomeSaveContinuationPolicy.Validate(evidence));
        evidence.LastExitComparisonUnchanged = false;
        Assert.Equal("opened_home_continuation_requires_completed_exact_last_exit_or_accepted_primary",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("active_or_unknown_voyage")]
    [InlineData("checkpoint_or_native_work_unknown")]
    public void AcceptedPrimaryStillRequiresNoVoyageBudgetOrPendingCheckpointWork(string fault)
    {
        var evidence = ValidEvidence();
        evidence.ExactLastExit = false;
        evidence.ExactSavedPrimary = true;
        evidence.AcceptedPrimaryLossProofValid = true;
        evidence.LastExitComparisonUnchanged = true;
        evidence.ProgressFloorCovered = false;
        if (fault == "active_or_unknown_voyage") evidence.NoActiveVoyagerBudget = false;
        else evidence.NoPendingNativeWork = false;

        var expected = fault == "active_or_unknown_voyage"
            ? "opened_home_continuation_active_or_unknown_voyager_budget"
            : "opened_home_continuation_native_work_pending";
        Assert.Equal(expected, OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("not_exact_last_exit")]
    [InlineData("native_open_incomplete")]
    [InlineData("failed_original_action")]
    [InlineData("unknown_original_action")]
    public void MissingExactSuccessfulOpenProofCannotAuthorizeContinuation(string fault)
    {
        var evidence = ValidEvidence();
        switch (fault)
        {
            case "not_exact_last_exit": evidence.ExactLastExit = false; break;
            case "native_open_incomplete": evidence.NativeOpenCompleted = false; break;
            case "failed_original_action": evidence.OriginalActionTerminalCompleted = false; break;
            case "unknown_original_action": evidence.OriginalActionTerminalCompleted = false; break;
        }

        Assert.Equal("opened_home_continuation_requires_completed_exact_last_exit_or_accepted_primary",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("current_tick")]
    [InlineData("source_tick")]
    [InlineData("not_paused")]
    public void ContinuationRequiresTheExactPausedSourceTick(string fault)
    {
        var evidence = ValidEvidence();
        switch (fault)
        {
            case "current_tick": evidence.CurrentGameTick++; break;
            case "source_tick": evidence.SourceGameTick--; break;
            case "not_paused": evidence.NativePaused = false; break;
        }

        Assert.Equal("opened_home_continuation_native_tick_or_pause_changed",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void UnknownObservedProgressFloorBlocksTheOpenedHomeContinuation()
    {
        var evidence = ValidEvidence();
        evidence.ProgressFloorCovered = false;

        Assert.Equal("opened_home_continuation_observed_progress_floor_unproved",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("requested_planet")]
    [InlineData("native_birth_planet")]
    [InlineData("local_planet")]
    [InlineData("player_planet")]
    public void ContinuationRequiresNativeAndLoadedHomePlanetIdentity(string fault)
    {
        var evidence = ValidEvidence();
        switch (fault)
        {
            case "requested_planet": evidence.RequestedPlanetId++; break;
            case "native_birth_planet": evidence.NativeHomePlanetId--; break;
            case "local_planet": evidence.LocalPlanetId++; break;
            case "player_planet": evidence.PlayerPlanetId++; break;
        }

        Assert.Equal("opened_home_continuation_home_identity_changed",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("ticket_session")]
    [InlineData("open_action")]
    [InlineData("quarantine_action")]
    public void ContinuationRequiresTheTicketAndSavedOpenQuarantineToNameTheSameActionAndSession(string fault)
    {
        var evidence = ValidEvidence();
        switch (fault)
        {
            case "ticket_session": evidence.TicketSessionId = Guid.NewGuid().ToString(); break;
            case "open_action": evidence.OpenActionId = Guid.NewGuid().ToString(); break;
            case "quarantine_action": evidence.QuarantineActionId = Guid.NewGuid().ToString(); break;
        }

        Assert.Equal("opened_home_continuation_action_or_session_changed",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("owned_identity")]
    [InlineData("not_peaceful")]
    [InlineData("version")]
    public void ContinuationRequiresTheOwnedPeacefulCurrentNativeIdentity(string fault)
    {
        var evidence = ValidEvidence();
        switch (fault)
        {
            case "owned_identity": evidence.OwnedIdentityMatches = false; break;
            case "not_peaceful": evidence.Peaceful = false; break;
            case "version": evidence.CurrentVersionMatches = false; break;
        }

        Assert.Equal("opened_home_continuation_owned_native_identity_unproved",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("file")]
    [InlineData("content")]
    public void ChangedLastExitFingerprintCannotAuthorizeContinuation(string fault)
    {
        var evidence = ValidEvidence();
        if (fault == "file") evidence.CurrentSourceFileFingerprint = Fingerprint('b');
        else evidence.CurrentSourceContentFingerprint = Fingerprint('b');

        Assert.Equal("opened_home_continuation_last_exit_full_file_changed",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("not_only_saved_open_quarantine")]
    public void ContinuationCannotReplaceJournalOrClearAnotherQuarantine(string fault)
    {
        var evidence = ValidEvidence();
        switch (fault)
        {
            case "journal": evidence.JournalMatches = false; break;
            case "not_only_saved_open_quarantine": evidence.OnlySavedOpenQuarantine = false; break;
        }

        Assert.Equal("opened_home_continuation_journal_or_quarantine_unproved",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void PendingNativeOrAdoptionWorkBlocksContinuation()
    {
        var evidence = ValidEvidence();
        evidence.NoPendingNativeWork = false;

        Assert.Equal("opened_home_continuation_native_work_pending",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void InvalidCheckpointStoreStateBlocksContinuationThroughNativeWorkEvidence()
    {
        var evidence = ValidEvidence();
        evidence.NoPendingNativeWork = false;

        Assert.Equal("opened_home_continuation_native_work_pending",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void ActiveOrUnknownVoyagerBudgetBlocksContinuation()
    {
        var evidence = ValidEvidence();
        evidence.NoActiveVoyagerBudget = false;

        Assert.Equal("opened_home_continuation_active_or_unknown_voyager_budget",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    [Fact]
    public void UnresolvedCheckpointBlocksContinuationThroughJourneyBudgetEvidence()
    {
        var evidence = ValidEvidence();
        evidence.NoActiveVoyagerBudget = false;

        Assert.Equal("opened_home_continuation_active_or_unknown_voyager_budget",
            OpenedHomeSaveContinuationPolicy.Validate(evidence));
    }

    private static OpenedHomeSaveContinuationEvidence ValidEvidence()
    {
        var openActionId = Guid.NewGuid().ToString();
        var sessionId = Guid.NewGuid().ToString();
        var fingerprint = Fingerprint('a');
        return new OpenedHomeSaveContinuationEvidence
        {
            OpenActionId = openActionId,
            QuarantineActionId = openActionId,
            SessionId = sessionId,
            TicketSessionId = sessionId,
            ExactLastExit = true,
            NativeOpenCompleted = true,
            OriginalActionTerminalCompleted = true,
            NativePaused = true,
            SourceGameTick = 154699034,
            CurrentGameTick = 154699034,
            ProgressFloorCovered = true,
            HomePlanetId = 104,
            NativeHomePlanetId = 104,
            RequestedPlanetId = 104,
            LocalPlanetId = 104,
            PlayerPlanetId = 104,
            OwnedIdentityMatches = true,
            Peaceful = true,
            CurrentVersionMatches = true,
            ExpectedSourceFileFingerprint = fingerprint,
            CurrentSourceFileFingerprint = fingerprint,
            ExpectedSourceContentFingerprint = fingerprint,
            CurrentSourceContentFingerprint = fingerprint,
            JournalMatches = true,
            OnlySavedOpenQuarantine = true,
            NoPendingNativeWork = true,
            NoActiveVoyagerBudget = true,
        };
    }

    private static string Fingerprint(char value) => "sha256:" + new string(value, 64);
}

public sealed class OpenedHomeSaveCommitAccessTests
{
    private static readonly string ConfirmationDigest = "sha256:" + new string('c', 64);

    [Fact]
    public void OpenedHomeSaveRequiresConversationConfirmationOfTheExactDigest()
    {
        var openActionId = Guid.NewGuid().ToString();
        var session = Session(openActionId, SavedOpenQuarantine());

        var unconfirmed = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(session, openActionId,
            ConfirmationDigest, confirmed: false, suppliedDigest: string.Empty);
        var wrongDigest = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(session, openActionId,
            ConfirmationDigest, confirmed: true, suppliedDigest: "sha256:" + new string('d', 64));

        Assert.Equal(BridgeErrorCodes.InvalidRequest, unconfirmed?.Code);
        Assert.Equal(BridgeErrorCodes.InvalidRequest, wrongDigest?.Code);
    }

    [Fact]
    public void ExactConfirmationFiltersOnlyTheMatchingSavedOpenQuarantine()
    {
        var openActionId = Guid.NewGuid().ToString();
        var session = Session(openActionId, SavedOpenQuarantine());

        var result = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(session, openActionId,
            ConfirmationDigest, confirmed: true, suppliedDigest: ConfirmationDigest);

        Assert.Null(result);
    }

    [Fact]
    public void WrongOpenActionAndOtherBlockersStillBlockConfirmedSave()
    {
        var openActionId = Guid.NewGuid().ToString();
        var session = Session(openActionId, SavedOpenQuarantine());
        var wrongAction = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(session,
            Guid.NewGuid().ToString(), ConfirmationDigest, confirmed: true, suppliedDigest: ConfirmationDigest);
        var withOtherBlocker = Session(openActionId, SavedOpenQuarantine(), new WriteBlocker
        { Code = "synthetic_other_blocker", Message = "Preserve this unrelated blocker." });
        var otherBlocker = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(withOtherBlocker, openActionId,
            ConfirmationDigest, confirmed: true, suppliedDigest: ConfirmationDigest);
        var sameCodeDifferentReason = Session(openActionId, new WriteBlocker
        { Code = BridgeErrorCodes.WriteSubsystemQuarantined, Message = "another quarantine reason." });
        var differentReason = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(sameCodeDifferentReason,
            openActionId, ConfirmationDigest, confirmed: true, suppliedDigest: ConfirmationDigest);

        Assert.Equal(BridgeErrorCodes.WriteSubsystemQuarantined, wrongAction?.Code);
        Assert.Equal("synthetic_other_blocker", otherBlocker?.Code);
        Assert.Equal(BridgeErrorCodes.WriteSubsystemQuarantined, differentReason?.Code);
    }

    [Fact]
    public void OrdinarySaveWithoutOpenedHomeScopeDoesNotRequireConversationConfirmation()
    {
        var session = Session(null);

        var result = NormalGameActionCoordinator.OpenedHomeSaveAccessForTest(session, string.Empty,
            string.Empty, confirmed: false, suppliedDigest: string.Empty);

        Assert.Null(result);
    }

    private static SessionState Session(string? quarantineActionId, params WriteBlocker[] blockers) => new()
    {
        OwnedBySpherewright = true,
        SessionId = Guid.NewGuid().ToString(),
        LocalPlanetId = 104,
        WriteQuarantineActionId = quarantineActionId,
        WriteBlockers = blockers.ToList(),
    };

    private static WriteBlocker SavedOpenQuarantine() => new()
    {
        Code = BridgeErrorCodes.WriteSubsystemQuarantined,
        Message = OwnedSavedWorldOpenPolicy.AutomationStoppedCode + ": keep this exact open-only quarantine until confirmation.",
    };
}
