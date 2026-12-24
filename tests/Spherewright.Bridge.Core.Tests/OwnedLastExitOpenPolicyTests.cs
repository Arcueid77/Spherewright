using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Sessions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class OwnedLastExitOpenPolicyTests
{
    [Fact]
    public void ExactNewestSourceOpensDataOnlyWithoutRenewingTasks()
    {
        var request=Request();Assert.Null(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        using var stream=OwnedSavePrefixReaderTests.Fixture(identity:"synthetic-exact-owned-world");
        var source=OwnedSavePrefixReader.Read(stream,"synthetic-exact-owned-world");
        request.MinimumRecoveryGameTick=request.ExpectedRecoveryGameTick=source.GameTick;
        Assert.Null(OwnedLastExitOpenPolicy.ValidateCandidate(request,source.GameTick-10,source.GameVersion,source));
        Assert.NotNull(OwnedLastExitOpenPolicy.ValidateCandidate(request,source.GameTick+1,source.GameVersion,source));
        request.ExpectedRecoveryGameTick--;Assert.NotNull(OwnedLastExitOpenPolicy.ValidateCandidate(request,source.GameTick,source.GameVersion,source));
    }

    [Theory]
    [InlineData("loss")][InlineData("different-tick")][InlineData("charging")][InlineData("deadline")]
    [InlineData("outcome")][InlineData("continuation")][InlineData("confirmation")]
    public void OpeningCannotConcealRollbackOrExecutionAuthority(string fault)
    {
        var request=Request();
        switch(fault)
        {
            case "loss":request.AcceptUnstoredProgressLoss=true;break;
            case "different-tick":request.ExpectedRecoveryGameTick=1000;break;
            case "charging":request.MaximumChargeGameTicks=1;break;
            case "deadline":request.RecoveryDeadlineUtc=DateTimeOffset.UtcNow.AddHours(1);break;
            case "outcome":request.PriorActionKnownTerminalFailed=true;break;
            case "continuation":request.RecoveryScope="continue-original";break;
            case "confirmation":request.UserConfirmedInConversation=true;break;
        }
        Assert.NotNull(OwnedWorldRecoveryPolicy.ValidateRequest(request));
    }

    [Fact]
    public void ClosedHomeSaveRequiresOneExactFreshOpenAndOrderedIndependentSaveBoundaries()
    {
        var request = Request();
        request.ContinueClosedHomeSave = true;
        Assert.Null(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        request.ContinueCompletedHomeSave = true;
        Assert.NotNull(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        request.ContinueCompletedHomeSave = false;
        request.UserConfirmedInConversation = true;
        Assert.NotNull(OwnedWorldRecoveryPolicy.ValidateRequest(request));
        request.UserConfirmedInConversation = false;
        request.RecoveryMode = OwnedWorldResumeModes.Default;
        Assert.NotNull(OwnedWorldRecoveryPolicy.ValidateRequest(request));

        var hash = "sha256:" + new string('a', 64);
        var plan = new PreparedOwnedWorldResumePlan
        {
            Prepared = true,
            RecoveryMode = OwnedWorldResumeModes.OpenSavedLastExit,
            RecoveryEvidenceVersion = OwnedLastExitOpenPolicy.EvidenceVersion,
            OpensExactLastExitOnly = true,
            OpensSavedWorldOnly = true,
            PreviousAutomationRemainsStopped = true,
            NewChargingProhibited = true,
            ExactEmbeddedIdentityVerified = true,
            UserConfirmationRequired = true,
            CandidateGameTick = 190,
            MinimumGameTick = 190,
            DiscardedUnstoredProgressGameTicks = 0,
            ConfirmationDigest = hash,
            CommitAllowedNow = false,
            CompletedHomeSaveContinuationUsed = true,
            CompletedHomeSaveJourneyId = Guid.NewGuid().ToString("D"),
            CompletedHomeSaveReturnActionId = Guid.NewGuid().ToString("D"),
            CompletedHomeSaveOriginalFailedActionId = Guid.NewGuid().ToString("D"),
            CompletedHomeSaveNativeContinuationActionId = Guid.NewGuid().ToString("D"),
            CompletedHomeSaveCheckpointId = "synthetic-return-checkpoint",
            CompletedHomeSaveCheckpointGameTick = 100,
            CompletedHomeSaveNativeHealthVerifiedGameTick = 105,
            CompletedHomeSaveLastAttemptStartedGameTick = 110,
            CompletedHomeSaveSuccessfulFlightGameTick = 120,
            CompletedHomeSaveLastLandedGameTick = 120,
            CompletedHomeSaveSourceFileFingerprint = hash,
            CompletedHomeSaveSourceContentFingerprint = hash,
            ClosedHomeSaveContinuationUsed = true,
            ClosedHomeSaveJourneyId = string.Empty,
            ClosedHomeSaveCompletedSaveActionId = Guid.NewGuid().ToString("D"),
            ClosedHomeSaveCompletedSaveGameTick = 150,
            ClosedHomeSaveCompletedSaveFingerprint = hash,
            ClosedHomeSavePriorOpenActionId = Guid.NewGuid().ToString("D"),
            ClosedHomeSaveCheckpointId = "synthetic-return-checkpoint",
            ClosedHomeSaveCheckpointGameTick = 100,
            ClosedHomeSaveLastLandedGameTick = 120,
            ClosedHomeSaveOriginalTicketMinimumGameTick = 160,
            ClosedHomeSaveJournalId = "synthetic-journal",
            ClosedHomeSaveJournalMinimumDurableThroughSequence = 211,
            ClosedHomeSaveSourceFileFingerprint = hash,
            ClosedHomeSaveSourceContentFingerprint = hash,
            ClosedHomeSaveCurrentPrimaryGameTick = 180,
            ClosedHomeSaveCurrentPrimaryFileFingerprint = hash,
        };
        plan.ClosedHomeSaveJourneyId = plan.CompletedHomeSaveJourneyId;
        Assert.True(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));

        plan.ClosedHomeSaveCompletedSaveGameTick = 161;
        Assert.False(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));
        plan.ClosedHomeSaveCompletedSaveGameTick = 150;
        plan.ClosedHomeSaveCurrentPrimaryGameTick = 159;
        Assert.False(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));
        plan.ClosedHomeSaveCurrentPrimaryGameTick = 180;
        plan.ClosedHomeSaveCurrentPrimaryFileFingerprint = "sha256:truncated";
        Assert.False(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));
        plan.ClosedHomeSaveCurrentPrimaryFileFingerprint = hash;
        plan.CommitAllowedNow = true;
        Assert.False(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));
    }

    [Fact]
    public void OldPluginOrMissingExactLastExitEchoCannotExposeAToken()
    {
        var plan=new PreparedOwnedWorldResumePlan {Prepared=true,RecoveryMode=OwnedWorldResumeModes.OpenSavedLastExit,
            RecoveryEvidenceVersion=1,OpensSavedWorldOnly=true,PreviousAutomationRemainsStopped=true,
            NewChargingProhibited=true,ExactEmbeddedIdentityVerified=true,UserConfirmationRequired=true,
            CandidateGameTick=1100,MinimumGameTick=1100,DiscardedUnstoredProgressGameTicks=0,
            ConfirmationDigest="synthetic-disclosure"};
        Assert.False(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));plan.OpensExactLastExitOnly=true;
        Assert.True(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));plan.CommitAllowedNow=true;
        Assert.False(OwnedLastExitOpenPolicy.ConfirmsEcho(plan));
    }
    private static PrepareOwnedWorldResumeRequest Request()=>new() {RecoveryMode=OwnedWorldResumeModes.OpenSavedLastExit,
        MinimumRecoveryGameTick=1100,ExpectedRecoveryGameTick=1100};
}
