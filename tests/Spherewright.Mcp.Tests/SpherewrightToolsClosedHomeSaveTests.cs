using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Mcp.Tools;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed partial class SpherewrightToolsTests
{
    [Fact]
    public async Task ContinueClosedHomeSaveForwardsFlagAndExactProofEcho()
    {
        const long candidateTick = 6200;
        var bridge = new FakeBridgeClient(SuccessResult())
        {
            ResumePlan = ClosedHomeSaveContinuationPlan(candidateTick),
        };

        var result = await SpherewrightTools.PrepareOwnedWorldResumeAsync(
            bridge, "synthetic-current-credential",
            recoveryMode: OwnedWorldResumeModes.OpenSavedLastExit,
            minimumRecoveryGameTick: candidateTick,
            expectedRecoveryGameTick: candidateTick,
            continueClosedHomeSave: true);

        Assert.False(result.IsError, result.StructuredContent?.GetRawText());
        var request = bridge.LastResumePrepareRequest!;
        Assert.True(request.ContinueClosedHomeSave);
        Assert.False(request.ContinueCompletedHomeSave);
        Assert.Equal(candidateTick, request.MinimumRecoveryGameTick);
        Assert.Equal(candidateTick, request.ExpectedRecoveryGameTick);

        var plan = result.StructuredContent!.Value.GetProperty("result");
        Assert.False(plan.GetProperty("commitAllowedNow").GetBoolean());
        Assert.Equal(1, plan.GetProperty("commitBlockers").GetArrayLength());
        Assert.Equal(BridgeErrorCodes.UserConfirmationRequired,
            plan.GetProperty("commitBlockers")[0].GetProperty("code").GetString());
        Assert.True(plan.GetProperty("completedHomeSaveContinuationUsed").GetBoolean());
        Assert.True(plan.GetProperty("closedHomeSaveContinuationUsed").GetBoolean());
        Assert.Equal("synthetic-home-save-journey", plan.GetProperty("closedHomeSaveJourneyId").GetString());
        Assert.Equal("synthetic-completed-home-save-action",
            plan.GetProperty("closedHomeSaveCompletedSaveActionId").GetString());
        Assert.Equal(candidateTick - 100, plan.GetProperty("closedHomeSaveCompletedSaveGameTick").GetInt64());
        Assert.Equal("sha256:" + new string('d', 64),
            plan.GetProperty("closedHomeSaveCompletedSaveFingerprint").GetString());
        Assert.Equal("synthetic-prior-open", plan.GetProperty("closedHomeSavePriorOpenActionId").GetString());
        Assert.Equal("synthetic-return-checkpoint", plan.GetProperty("closedHomeSaveCheckpointId").GetString());
        Assert.Equal(4000, plan.GetProperty("closedHomeSaveCheckpointGameTick").GetInt64());
        Assert.Equal(4800, plan.GetProperty("closedHomeSaveLastLandedGameTick").GetInt64());
        Assert.Equal(candidateTick - 50, plan.GetProperty("closedHomeSaveOriginalTicketMinimumGameTick").GetInt64());
        Assert.Equal("synthetic-journal", plan.GetProperty("closedHomeSaveJournalId").GetString());
        Assert.Equal(19, plan.GetProperty("closedHomeSaveJournalMinimumDurableThroughSequence").GetInt64());
        Assert.Equal(new string('a', 64), plan.GetProperty("closedHomeSaveSourceFileFingerprint").GetString()![7..]);
        Assert.Equal(new string('b', 64), plan.GetProperty("closedHomeSaveSourceContentFingerprint").GetString()![7..]);
        Assert.Equal(6175, plan.GetProperty("closedHomeSaveCurrentPrimaryGameTick").GetInt64());
        Assert.Equal(new string('c', 64), plan.GetProperty("closedHomeSaveCurrentPrimaryFileFingerprint").GetString()![7..]);
        Assert.DoesNotContain("synthetic-current-credential", result.StructuredContent.Value.GetRawText());
    }

    [Theory]
    [InlineData("closed_marker")]
    [InlineData("completed_marker")]
    [InlineData("journey_mismatch")]
    [InlineData("missing_save_action")]
    [InlineData("save_action_reuses_return")]
    [InlineData("save_action_reuses_prior_open")]
    [InlineData("missing_save_fingerprint")]
    [InlineData("missing_prior_open")]
    [InlineData("checkpoint_mismatch")]
    [InlineData("missing_checkpoint_tick")]
    [InlineData("missing_landing_tick")]
    [InlineData("ticket_minimum_after_candidate")]
    [InlineData("primary_before_ticket_minimum")]
    [InlineData("primary_after_candidate")]
    [InlineData("missing_journal")]
    [InlineData("missing_journal_sequence")]
    [InlineData("missing_source_fingerprint")]
    [InlineData("missing_source_file_fingerprint")]
    [InlineData("missing_current_primary_tick")]
    [InlineData("missing_current_primary_fingerprint")]
    [InlineData("wrong_candidate")]
    [InlineData("wrong_minimum")]
    [InlineData("save_before_landing")]
    [InlineData("save_after_ticket_minimum")]
    [InlineData("charging_allowed")]
    [InlineData("budget_added")]
    [InlineData("commit_allowed")]
    [InlineData("missing_digest")]
    public async Task ContinueClosedHomeSaveRejectsIncompleteOrUnsafeEcho(string fault)
    {
        const long candidateTick = 6200;
        var plan = ClosedHomeSaveContinuationPlan(candidateTick);
        switch (fault)
        {
            case "closed_marker": plan.ClosedHomeSaveContinuationUsed = false; break;
            case "completed_marker": plan.CompletedHomeSaveContinuationUsed = false; break;
            case "journey_mismatch": plan.ClosedHomeSaveJourneyId = "synthetic-other-journey"; break;
            case "missing_save_action": plan.ClosedHomeSaveCompletedSaveActionId = string.Empty; break;
            case "save_action_reuses_return": plan.ClosedHomeSaveCompletedSaveActionId = plan.CompletedHomeSaveReturnActionId; break;
            case "save_action_reuses_prior_open": plan.ClosedHomeSaveCompletedSaveActionId = plan.ClosedHomeSavePriorOpenActionId; break;
            case "missing_save_fingerprint": plan.ClosedHomeSaveCompletedSaveFingerprint = string.Empty; break;
            case "missing_prior_open": plan.ClosedHomeSavePriorOpenActionId = string.Empty; break;
            case "checkpoint_mismatch": plan.ClosedHomeSaveCheckpointId = "synthetic-other-checkpoint"; break;
            case "missing_checkpoint_tick": plan.ClosedHomeSaveCheckpointGameTick = null; break;
            case "missing_landing_tick": plan.ClosedHomeSaveLastLandedGameTick = null; break;
            case "ticket_minimum_after_candidate": plan.ClosedHomeSaveOriginalTicketMinimumGameTick = candidateTick + 1; break;
            case "primary_before_ticket_minimum": plan.ClosedHomeSaveCurrentPrimaryGameTick = plan.ClosedHomeSaveOriginalTicketMinimumGameTick - 1; break;
            case "primary_after_candidate": plan.ClosedHomeSaveCurrentPrimaryGameTick = candidateTick + 1; break;
            case "missing_journal": plan.ClosedHomeSaveJournalId = string.Empty; break;
            case "missing_journal_sequence": plan.ClosedHomeSaveJournalMinimumDurableThroughSequence = null; break;
            case "missing_source_fingerprint": plan.ClosedHomeSaveSourceContentFingerprint = string.Empty; break;
            case "missing_source_file_fingerprint": plan.ClosedHomeSaveSourceFileFingerprint = string.Empty; break;
            case "missing_current_primary_tick": plan.ClosedHomeSaveCurrentPrimaryGameTick = null; break;
            case "missing_current_primary_fingerprint": plan.ClosedHomeSaveCurrentPrimaryFileFingerprint = string.Empty; break;
            case "wrong_candidate": plan.CandidateGameTick++; break;
            case "wrong_minimum": plan.MinimumGameTick++; break;
            case "save_before_landing": plan.ClosedHomeSaveCompletedSaveGameTick = plan.ClosedHomeSaveLastLandedGameTick - 1; break;
            case "save_after_ticket_minimum": plan.ClosedHomeSaveCompletedSaveGameTick = plan.ClosedHomeSaveOriginalTicketMinimumGameTick + 1; break;
            case "charging_allowed": plan.NewChargingProhibited = false; break;
            case "budget_added": plan.AdditionalVoyagerGameTicks = 1; break;
            case "commit_allowed": plan.CommitAllowedNow = true; break;
            case "missing_digest": plan.ConfirmationDigest = string.Empty; break;
        }
        var bridge = new FakeBridgeClient(SuccessResult()) { ResumePlan = plan };

        var result = await SpherewrightTools.PrepareOwnedWorldResumeAsync(
            bridge, "synthetic-current-credential",
            recoveryMode: OwnedWorldResumeModes.OpenSavedLastExit,
            minimumRecoveryGameTick: candidateTick,
            expectedRecoveryGameTick: candidateTick,
            continueClosedHomeSave: true);

        Assert.True(result.IsError);
        Assert.DoesNotContain(plan.PlanToken, result.StructuredContent!.Value.GetRawText());
        Assert.Equal(BridgeErrorCodes.BridgeNotReady,
            result.StructuredContent.Value.GetProperty("error").GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(OwnedWorldResumeModes.OpenSavedPrimary, 6200, 6200)]
    [InlineData(OwnedWorldResumeModes.OpenSavedLastExit, 6200, 6201)]
    public async Task ContinueClosedHomeSaveRequiresExactOpenLastExitBoundary(
        string recoveryMode, long minimumTick, long expectedTick)
    {
        var bridge = new FakeBridgeClient(SuccessResult())
        {
            ResumePlan = ClosedHomeSaveContinuationPlan(expectedTick),
        };

        var result = await SpherewrightTools.PrepareOwnedWorldResumeAsync(
            bridge, "synthetic-current-credential",
            recoveryMode: recoveryMode,
            minimumRecoveryGameTick: minimumTick,
            expectedRecoveryGameTick: expectedTick,
            continueClosedHomeSave: true);

        Assert.True(result.IsError);
        Assert.Null(bridge.LastResumePrepareRequest);
        Assert.DoesNotContain("synthetic-closed-home-save-plan",
            result.StructuredContent!.Value.GetRawText());
    }

    [Fact]
    public async Task ContinueClosedHomeSaveCannotBeCombinedWithCompletedHomeSaveContinuation()
    {
        var bridge = new FakeBridgeClient(SuccessResult())
        {
            ResumePlan = ClosedHomeSaveContinuationPlan(6200),
        };

        var result = await SpherewrightTools.PrepareOwnedWorldResumeAsync(
            bridge, "synthetic-current-credential",
            recoveryMode: OwnedWorldResumeModes.OpenSavedLastExit,
            minimumRecoveryGameTick: 6200,
            expectedRecoveryGameTick: 6200,
            continueCompletedHomeSave: true,
            continueClosedHomeSave: true);

        Assert.True(result.IsError);
        Assert.Null(bridge.LastResumePrepareRequest);
        Assert.DoesNotContain("synthetic-closed-home-save-plan",
            result.StructuredContent!.Value.GetRawText());
    }

    private static PreparedOwnedWorldResumePlan ClosedHomeSaveContinuationPlan(long candidateTick)
    {
        var plan = CompletedHomeSaveContinuationPlan(candidateTick);
        plan.PlanToken = "synthetic-closed-home-save-plan";
        plan.ClosedHomeSaveContinuationUsed = true;
        plan.ClosedHomeSaveJourneyId = plan.CompletedHomeSaveJourneyId;
        plan.ClosedHomeSaveCompletedSaveActionId = "synthetic-completed-home-save-action";
        plan.ClosedHomeSaveCompletedSaveGameTick = candidateTick - 100;
        plan.ClosedHomeSaveCompletedSaveFingerprint = "sha256:" + new string('d', 64);
        plan.ClosedHomeSavePriorOpenActionId = "synthetic-prior-open";
        plan.ClosedHomeSaveCheckpointId = plan.CompletedHomeSaveCheckpointId;
        plan.ClosedHomeSaveCheckpointGameTick = plan.CompletedHomeSaveCheckpointGameTick;
        plan.ClosedHomeSaveLastLandedGameTick = plan.CompletedHomeSaveLastLandedGameTick;
        plan.ClosedHomeSaveOriginalTicketMinimumGameTick = candidateTick - 50;
        plan.ClosedHomeSaveJournalId = "synthetic-journal";
        plan.ClosedHomeSaveJournalMinimumDurableThroughSequence = 19;
        plan.CompletedHomeSaveSourceFileFingerprint = "sha256:" + new string('a', 64);
        plan.CompletedHomeSaveSourceContentFingerprint = "sha256:" + new string('b', 64);
        plan.ClosedHomeSaveSourceFileFingerprint = plan.CompletedHomeSaveSourceFileFingerprint;
        plan.ClosedHomeSaveSourceContentFingerprint = plan.CompletedHomeSaveSourceContentFingerprint;
        plan.ClosedHomeSaveCurrentPrimaryGameTick = candidateTick - 25;
        plan.ClosedHomeSaveCurrentPrimaryFileFingerprint = "sha256:" + new string('c', 64);
        return plan;
    }
}
