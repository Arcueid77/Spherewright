using System.Text;
using BepInEx.Logging;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Journals;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class VoyagerOriginalReturnContinuationStoreTests
{
    [Fact]
    public void CompletedHomeSaveProofRequiresThreeDistinctActionsAndOrderedNativeHealthReturnTicks()
    {
        var proof = new CompletedHomeSaveContinuationProof
        {
            OpenActionId = Guid.NewGuid().ToString("D"),
            OpenedSessionId = Guid.NewGuid().ToString("D"),
            JourneyId = Guid.NewGuid().ToString("D"),
            ReturnActionId = Guid.NewGuid().ToString("D"),
            OriginalFailedActionId = Guid.NewGuid().ToString("D"),
            NativeContinuationActionId = Guid.NewGuid().ToString("D"),
            CheckpointId = "synthetic-return-checkpoint",
            CheckpointFingerprint = "sha256:synthetic-checkpoint",
            CheckpointGameTick = 143534828,
            NativeHealthVerifiedGameTick = 143534832,
            LastAttemptStartedGameTick = 143567670,
            SuccessfulFlightGameTick = 143576254,
            LastLandedGameTick = 143576254,
            HomePlanetId = 104,
            SourceGameTick = 143576300,
            SourceFileFingerprint = "sha256:synthetic-file-lease",
            SourceContentFingerprint = "sha256:synthetic-file-content",
            JournalId = "synthetic-journal",
            JournalMinimumDurableThroughSequence = 197,
            PlanDigest = "sha256:synthetic-plan",
        };

        Assert.True(proof.IsValid);
        var rejected = proof.Copy(); rejected.NativeHealthVerifiedGameTick = rejected.LastAttemptStartedGameTick + 1;
        Assert.False(rejected.IsValid);
        rejected = proof.Copy(); rejected.LastAttemptStartedGameTick = rejected.SuccessfulFlightGameTick + 1;
        Assert.False(rejected.IsValid);
        rejected = proof.Copy(); rejected.NativeContinuationActionId = rejected.ReturnActionId;
        Assert.False(rejected.IsValid);
        rejected = proof.Copy(); rejected.OriginalFailedActionId = rejected.ReturnActionId;
        Assert.False(rejected.IsValid);
        rejected = proof.Copy(); rejected.ReturnActionId = rejected.NativeContinuationActionId;
        Assert.False(rejected.IsValid);
        rejected = proof.Copy(); rejected.SourceGameTick = rejected.LastLandedGameTick - 1;
        Assert.False(rejected.IsValid);
    }

    [Fact]
    public void CompletedHomeProofCanBindOpenOnlyHomeTicketWithoutChangingOrdinaryTicketPolicy()
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Credentials.TryGetSavedWorldOpenProvenance(fixture.Credentials.CurrentResumeToken!,
            out var original, out _, out _));
        Assert.NotNull(original);
        var proof = new CompletedHomeSaveContinuationProof
        {
            OpenActionId = Guid.NewGuid().ToString("D"),
            OpenedSessionId = Guid.NewGuid().ToString("D"),
            JourneyId = fixture.JourneyId,
            ReturnActionId = Guid.NewGuid().ToString("D"),
            OriginalFailedActionId = fixture.FailedReturnActionId,
            NativeContinuationActionId = Guid.NewGuid().ToString("D"),
            CheckpointId = fixture.Ticket.CheckpointId,
            CheckpointFingerprint = fixture.Ticket.CheckpointFileFingerprint,
            CheckpointGameTick = fixture.Ticket.SavedGameTick,
            NativeHealthVerifiedGameTick = 120,
            LastAttemptStartedGameTick = 130,
            SuccessfulFlightGameTick = 140,
            LastLandedGameTick = 140,
            HomePlanetId = 101,
            SourceGameTick = 150,
            SourceFileFingerprint = "sha256:synthetic-last-exit-lease",
            SourceContentFingerprint = "sha256:synthetic-last-exit-content",
            JournalId = original!.GameplayJournalCheckpoint!.JournalId,
            JournalMinimumDurableThroughSequence = original.GameplayJournalCheckpoint.MinimumDurableThroughSequence,
            PlanDigest = "sha256:synthetic-confirmed-open-plan",
        };

        fixture.Credentials.ArmFromOpenedSavedWorld(fixture.Store.VoyagerJourney!.OwnedSaveName, proof.OpenedSessionId, proof.HomePlanetId,
            proof.SourceGameTick, proof.OpenActionId, original.GameplayJournalCheckpoint, original,
            proof.SourceGameTick, proof);
        var openedToken = fixture.Credentials.CurrentResumeToken!;
        Assert.False(fixture.Credentials.TryGetActiveTicket(openedToken, out _, out _));
        Assert.True(fixture.Credentials.TryGetSavedWorldOpenProvenance(openedToken, out var opened, out _, out _));
        Assert.Equal(proof.HomePlanetId, opened!.ExpectedPlanetId);
        Assert.Equal(proof.OpenActionId, opened.QuarantineActionId);
        Assert.Equal(proof.ReturnActionId, opened.CompletedHomeSaveContinuation!.ReturnActionId);
        Assert.Equal(proof.OriginalFailedActionId, opened.CompletedHomeSaveContinuation.OriginalFailedActionId);
        Assert.Equal(proof.NativeContinuationActionId, opened.CompletedHomeSaveContinuation.NativeContinuationActionId);
    }

    [Fact]
    public void CompletedHomeSaveCaptureUsesFailedTicketReloadAndSuccessfulReturnAsSeparateLineage()
    {
        using var fixture = new Fixture();
        DSPGame.LoadCalls = 0;
        DSPGame.LoadedName = null;
        var oldTicket = Assert.IsType<OwnedWorldResumeTicket>(fixture.Credentials.TryGetSavedWorldOpenProvenance(
            fixture.Credentials.CurrentResumeToken!, out var capturedOldTicket, out _, out _)
            ? capturedOldTicket : null);
        var deadline = DateTimeOffset.UtcNow.AddMinutes(30);
        Assert.True(fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, fixture.FailedReturnActionId, fixture.Ticket.CheckpointId,
            fixture.Ticket.SavedGameTick, fixture.Ticket.CheckpointFileFingerprint, deadline,
            out var continuationSource, out var failure), PluginJson.Serialize(failure));
        Assert.NotNull(continuationSource);
        using (continuationSource)
        {
            var continuationSourceTick = continuationSource!.SourceGameTick;
            var continuationSourceFingerprint = continuationSource.SourceFingerprint;
            var continuationSourceContentFingerprint = continuationSource.SourceContentFingerprint;
            var outerDigest = CanonicalStateHash.Combine("synthetic-home-return-plan", continuationSource!.Fingerprint);
            var nativeContinuationActionId = Guid.NewGuid().ToString("D");
            Assert.True(fixture.Store.TryRegisterOriginalReturnContinuation(continuationSource,
                nativeContinuationActionId, true, outerDigest, continuationSource.Fingerprint,
                DateTimeOffset.UtcNow, out var registerRejection), registerRejection);
            continuationSource.Dispose();
            Assert.True(fixture.Store.TryMarkReloadStarted(fixture.Ticket.CheckpointId,
                nativeContinuationActionId, out var reloadStartRejection), reloadStartRejection);
            Assert.True(fixture.Store.TryMarkReloadReconciled(fixture.Ticket.CheckpointId,
                nativeContinuationActionId, out var reloadReconcileRejection), reloadReconcileRejection);
            var returnedSessionId = Guid.NewGuid().ToString("D");
            Assert.True(fixture.Store.TryAdoptOriginalReturnContinuation(nativeContinuationActionId,
                returnedSessionId, 104, "fixed_last_exit", continuationSourceTick,
                continuationSourceFingerprint, continuationSourceContentFingerprint, out var adoptRejection), adoptRejection);
            Assert.True(fixture.Store.TryFinishOriginalReturnContinuation(nativeContinuationActionId, true,
                null, 110, out var healthRejection), healthRejection);

            var journey = fixture.Store.VoyagerJourney!;
            journey.Phase = "return";
            Assert.True(fixture.Store.TryPersistVoyagerJourney(journey, out var returnPhaseRejection), returnPhaseRejection);
            var successfulReturnActionId = Guid.NewGuid().ToString("D");
            Assert.NotEqual(fixture.FailedReturnActionId, successfulReturnActionId);
            Assert.NotEqual(nativeContinuationActionId, successfulReturnActionId);
            Assert.True(fixture.Store.TryMarkAttemptStarted(fixture.Ticket.CheckpointId,
                successfulReturnActionId, 120, out var attemptRejection), attemptRejection);
            Assert.True(fixture.Store.TryArmVoyagerNativeLaunch(fixture.Ticket.CheckpointId,
                successfulReturnActionId, out var launchRejection), launchRejection);
            Assert.True(fixture.Store.TryMarkFlightSucceeded(fixture.Ticket.CheckpointId,
                successfulReturnActionId, 140, out var successRejection), successRejection);

            journey = fixture.Store.VoyagerJourney!;
            journey.Phase = "home_awaiting_save";
            journey.ActiveActionId = successfulReturnActionId;
            journey.LastAccountedFlightActionId = successfulReturnActionId;
            journey.LastAccountedGameTick = 140;
            journey.SpentGameTicks += 100;
            journey.LastLandedGameTick = 140;
            Assert.True(fixture.Store.TryPersistVoyagerJourney(journey, out var landingRejection), landingRejection);
            Fixture.WriteSave(GameSave.LastExit, 150);

            using var sessions = new GameSessionTracker { RemoteResumeCheckpoints = fixture.Store };
            var coordinator = new OwnedWorldResumeCoordinator(true, 60, 10, 16, sessions, fixture.Credentials);
            var originalToken = fixture.Credentials.CurrentResumeToken!;
            sessions.FailBeforeRemoteLeaseHandoffForTest = true;
            var firstPrepare = coordinator.PrepareOnMainThread(new PrepareOwnedWorldResumeRequest
            {
                ResumeToken = originalToken,
                RecoveryMode = OwnedWorldResumeModes.OpenSavedLastExit,
                MinimumRecoveryGameTick = 150,
                ExpectedRecoveryGameTick = 150,
            });
            Assert.True(firstPrepare.Success, firstPrepare.Error?.Message);
            var firstCommit = coordinator.CommitOnMainThread(new CommitOwnedWorldResumeRequest
            {
                PlanToken = firstPrepare.Value!.PlanToken,
                IdempotencyKey = Guid.NewGuid().ToString("D"),
                UserConfirmedInConversation = true,
                ConfirmationDigest = firstPrepare.Value.ConfirmationDigest,
            });
            Assert.True(firstCommit.Success, firstCommit.Error?.Message);
            Assert.Equal("action_failed", firstCommit.Value!.State);
            Assert.Equal(0, DSPGame.LoadCalls);

            var continuePrepare = coordinator.PrepareOnMainThread(new PrepareOwnedWorldResumeRequest
            {
                ResumeToken = originalToken,
                RecoveryMode = OwnedWorldResumeModes.OpenSavedLastExit,
                ContinueCompletedHomeSave = true,
                MinimumRecoveryGameTick = 150,
                ExpectedRecoveryGameTick = 150,
            });
            Assert.True(continuePrepare.Success, continuePrepare.Error?.Message);
            Assert.True(OwnedLastExitOpenPolicy.ConfirmsEcho(continuePrepare.Value!));
            Assert.True(continuePrepare.Value!.CompletedHomeSaveContinuationUsed);
            Assert.Equal(150, continuePrepare.Value.CandidateGameTick);
            Assert.NotNull(continuePrepare.Value.CompletedHomeSaveReturnActionId);
            Assert.NotNull(continuePrepare.Value.CompletedHomeSaveOriginalFailedActionId);
            Assert.NotNull(continuePrepare.Value.CompletedHomeSaveNativeContinuationActionId);

            sessions.FailBeforeRemoteLeaseHandoffForTest = false;
            var continueCommit = coordinator.CommitOnMainThread(new CommitOwnedWorldResumeRequest
            {
                PlanToken = continuePrepare.Value.PlanToken,
                IdempotencyKey = Guid.NewGuid().ToString("D"),
                UserConfirmedInConversation = true,
                ConfirmationDigest = continuePrepare.Value.ConfirmationDigest,
            });
            Assert.True(continueCommit.Success, continueCommit.Error?.Message);
            Assert.Equal(1, DSPGame.LoadCalls);
            Assert.Equal(GameSave.LastExit, DSPGame.LoadedName);
            Assert.True(sessions.SavedOpenObserverBound);
            Assert.True(coordinator.TryGetActionResultOnMainThread(firstCommit.Value.ActionId, out var originalFailure));
            Assert.Equal("action_failed", originalFailure!.State);

            using var source = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit), oldTicket.OwnedSaveName, fixture.Store.Admission);
            using var primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(oldTicket.OwnedSaveName), oldTicket.OwnedSaveName, fixture.Store.Admission);
            var mismatchedOldTicket = PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(oldTicket))!;
            mismatchedOldTicket.QuarantineActionId = successfulReturnActionId;
            Assert.False(fixture.Store.TryCaptureCompletedHomeSaveContinuation(mismatchedOldTicket, source, primary,
                150, out _, out _));

            Assert.True(fixture.Store.TryCaptureCompletedHomeSaveContinuation(oldTicket, source, primary,
                150, out var proof, out var proofRejection), proofRejection);
            Assert.NotNull(proof);
            Assert.Equal(fixture.FailedReturnActionId, proof!.OriginalFailedActionId);
            Assert.Equal(nativeContinuationActionId, proof.NativeContinuationActionId);
            Assert.Equal(successfulReturnActionId, proof.ReturnActionId);
            Assert.Equal(110, proof.NativeHealthVerifiedGameTick);
            Assert.Equal(120, proof.LastAttemptStartedGameTick);
            Assert.Equal(140, proof.SuccessfulFlightGameTick);
            Assert.True(oldTicket.MinimumGameTick < 150);
            proof.PlanDigest = "sha256:synthetic-completed-home-plan";
            var openedProof = proof.WithOpenAction(Guid.NewGuid().ToString("D"));
            Assert.True(openedProof.MatchesOpenedSource(openedProof.OpenActionId,150,oldTicket.MinimumGameTick,
                source.Fingerprint,source.ContentFingerprint));
            Assert.False(openedProof.MatchesOpenedSource(openedProof.OpenActionId,150,151,
                source.Fingerprint,source.ContentFingerprint));
            Assert.False(openedProof.MatchesOpenedSource(Guid.NewGuid().ToString("D"),150,oldTicket.MinimumGameTick,
                source.Fingerprint,source.ContentFingerprint));

            var consumedDataChild = PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(oldTicket))!;
            consumedDataChild.ResumeToken = Guid.NewGuid().ToString("N");
            consumedDataChild.SavedWorldOpenOnly = true;
            consumedDataChild.MinimumGameTick = 150;
            consumedDataChild.ObservedProgressGameTickFloor = 150;
            Assert.False(fixture.Store.TryCaptureCompletedHomeSaveContinuation(consumedDataChild, source, primary,
                150, out _, out _));
            Assert.True(fixture.Store.TryCaptureCompletedHomeSaveContinuation(consumedDataChild, source, primary,
                150, consumedSavedDataIdentity: true, out var derivedProof, out var derivedRejection), derivedRejection);
            Assert.Equal(proof.JourneyId, derivedProof!.JourneyId);
            Assert.Equal(proof.ReturnActionId, derivedProof.ReturnActionId);
            Assert.Equal(150, derivedProof.SourceGameTick);

            var mismatchedDataChild = PluginJson.Deserialize<OwnedWorldResumeTicket>(PluginJson.Serialize(consumedDataChild))!;
            mismatchedDataChild.ObservedProgressGameTickFloor = 151;
            Assert.False(fixture.Store.TryCaptureCompletedHomeSaveContinuation(mismatchedDataChild, source, primary,
                150, consumedSavedDataIdentity: true, out _, out _));
        }
    }

    [Fact]
    public void ClosedHomeSaveContinuationPreparesFromExactNewLastExitAndHandsOffClosedJourneyProof()
    {
        using var fixture = new Fixture();
        DSPGame.LoadCalls = 0;
        DSPGame.LoadedName = null;
        var oldTicket = Assert.IsType<OwnedWorldResumeTicket>(fixture.Credentials.TryGetSavedWorldOpenProvenance(
            fixture.Credentials.CurrentResumeToken!, out var capturedOldTicket, out _, out _)
            ? capturedOldTicket : null);
        Assert.True(fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, fixture.FailedReturnActionId, fixture.Ticket.CheckpointId,
            fixture.Ticket.SavedGameTick, fixture.Ticket.CheckpointFileFingerprint,
            DateTimeOffset.UtcNow.AddMinutes(20), out var continuationSource, out var failure), PluginJson.Serialize(failure));
        Assert.NotNull(continuationSource);
        string continuationActionId;
        string continuationSourceFingerprint;
        string continuationSourceContentFingerprint;
        using (continuationSource)
        {
            continuationActionId = Guid.NewGuid().ToString("D");
            continuationSourceFingerprint = continuationSource!.SourceFingerprint;
            continuationSourceContentFingerprint = continuationSource.SourceContentFingerprint;
            var outerDigest = CanonicalStateHash.Combine("synthetic-closed-home-load-plan-v1", continuationSource.Fingerprint);
            Assert.True(fixture.Store.TryRegisterOriginalReturnContinuation(continuationSource,
                continuationActionId, true, outerDigest, continuationSource.Fingerprint,
                DateTimeOffset.UtcNow, out var registerRejection), registerRejection);
            Assert.True(fixture.Store.TryMarkReloadStarted(fixture.Ticket.CheckpointId,
                continuationActionId, out var reloadStartRejection), reloadStartRejection);
            Assert.True(fixture.Store.TryMarkReloadReconciled(fixture.Ticket.CheckpointId,
                continuationActionId, out var reloadReconcileRejection), reloadReconcileRejection);
            Assert.True(fixture.Store.TryAdoptOriginalReturnContinuation(continuationActionId,
                Guid.NewGuid().ToString("D"), 104, "fixed_last_exit", continuationSource.SourceGameTick,
                continuationSourceFingerprint, continuationSourceContentFingerprint, out var adoptionRejection), adoptionRejection);
            Assert.True(fixture.Store.TryFinishOriginalReturnContinuation(continuationActionId, true,
                null, 110, out var healthRejection), healthRejection);
        }

        var journey = fixture.Store.VoyagerJourney!;
        journey.Phase = "return";
        Assert.True(fixture.Store.TryPersistVoyagerJourney(journey, out var returnPhaseRejection), returnPhaseRejection);
        var successfulReturnActionId = Guid.NewGuid().ToString("D");
        Assert.NotEqual(fixture.FailedReturnActionId, successfulReturnActionId);
        Assert.NotEqual(continuationActionId, successfulReturnActionId);
        Assert.True(fixture.Store.TryMarkAttemptStarted(fixture.Ticket.CheckpointId,
            successfulReturnActionId, 120, out var attemptRejection), attemptRejection);
        Assert.True(fixture.Store.TryArmVoyagerNativeLaunch(fixture.Ticket.CheckpointId,
            successfulReturnActionId, out var launchRejection), launchRejection);
        Assert.True(fixture.Store.TryMarkFlightSucceeded(fixture.Ticket.CheckpointId,
            successfulReturnActionId, 140, out var successRejection), successRejection);
        journey = fixture.Store.VoyagerJourney!;
        journey.Phase = "home_awaiting_save";
        journey.ActiveActionId = successfulReturnActionId;
        journey.LastAccountedFlightActionId = successfulReturnActionId;
        journey.LastAccountedGameTick = 140;
        journey.SpentGameTicks += 100;
        journey.LastLandedGameTick = 140;
        Assert.True(fixture.Store.TryPersistVoyagerJourney(journey, out var landingRejection), landingRejection);

        // The historical closure Save is older than both the healthy restart
        // ticket and the later fixed LastExit source, as in the real sequence.
        Fixture.WriteSave(fixture.Ticket.OwnedSaveName, 160);
        using (var closureSave = OwnedSaveRecoveryLease.Open(GameSave.SavePath(fixture.Ticket.OwnedSaveName),
                   fixture.Ticket.OwnedSaveName, fixture.Store.Admission))
        {
            Assert.True(fixture.Store.TryRetireAfterPrimarySave(fixture.Ticket.OwnedSaveName,
                closureSave.Prefix.GameTick, out var retired, out var retirementRejection), retirementRejection);
            Assert.True(retired);
            var completedSaveActionId = Guid.NewGuid().ToString("D");
            var completedSaveSessionId = Guid.NewGuid().ToString("D");
            Assert.True(fixture.Store.TryCompleteVoyagerAfterOwnedSave(fixture.JourneyId, completedSaveActionId,
                completedSaveSessionId, 101, closureSave.Prefix.GameTick, closureSave.Fingerprint,
                out var completeRejection), completeRejection);
            Assert.Equal("completed", fixture.Store.VoyagerJourney!.Phase);
            Assert.Equal(160, fixture.Store.VoyagerJourney.CompletedSaveGameTick);
            Assert.Equal(completedSaveActionId, fixture.Store.VoyagerJourney.CompletedSaveActionId);
        }

        Fixture.WriteSave(fixture.Ticket.OwnedSaveName, 180);
        Fixture.WriteSave(GameSave.LastExit, 190);
        var journal = oldTicket.GameplayJournalCheckpoint!;
        fixture.Credentials.ArmFromHealthySavedOwnedSession(fixture.Ticket.OwnedSaveName,
            Guid.NewGuid().ToString("D"), 101, 170, journal);
        var healthyToken = fixture.Credentials.CurrentResumeToken!;
        Assert.True(fixture.Credentials.TryGetFixedAutosaveProvenance(healthyToken,
            out var originalHealthyTicket, out var healthyFingerprint, out var healthyRejection), healthyRejection);
        Assert.NotNull(originalHealthyTicket);
        var priorOpenActionId = Guid.NewGuid().ToString("D");
        var priorOpenDigest = CanonicalStateHash.Combine("synthetic-prior-open-plan-v1", healthyFingerprint);
        Assert.True(fixture.Credentials.TryConsumeReauthorization(healthyToken, healthyFingerprint,
            priorOpenActionId, priorOpenDigest, requireActiveCredential: true,
            allowFixedAutosaveJournalTail: true), "The synthetic exact prior open must be write-ahead consumed.");
        fixture.Credentials.ArmFromOpenedSavedWorld(fixture.Ticket.OwnedSaveName, Guid.NewGuid().ToString("D"),
            101, 190, priorOpenActionId, journal, originalHealthyTicket, 190);
        var openedToken = fixture.Credentials.CurrentResumeToken!;
        Assert.True(fixture.Credentials.TryGetSavedWorldOpenProvenance(openedToken,
            out var openedTicket, out _, out var openedRejection), openedRejection);
        Assert.NotNull(openedTicket);
        Assert.True(fixture.Credentials.TryGetClosedHomeSaveReauthorizationLineage(openedTicket!,
            out var lineageTicket, out var ancestryFingerprint, out var lineageRejection), lineageRejection);
        Assert.Equal(originalHealthyTicket!.ResumeToken, lineageTicket!.ResumeToken);

        Fixture.WriteSave(fixture.Ticket.OwnedSaveName, 195);
        using (var lastExitBeforePrimary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),
                   fixture.Ticket.OwnedSaveName, fixture.Store.Admission))
        using (var currentPrimary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(fixture.Ticket.OwnedSaveName),
                   fixture.Ticket.OwnedSaveName, fixture.Store.Admission))
            Assert.False(fixture.Store.TryCaptureClosedHomeSaveContinuation(openedTicket, lineageTicket,
                ancestryFingerprint, lastExitBeforePrimary, currentPrimary, 190, out _, out _));
        Fixture.WriteSave(fixture.Ticket.OwnedSaveName, 180);

        using var lastExit = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit),
            fixture.Ticket.OwnedSaveName, fixture.Store.Admission);
        using var primary = OwnedSaveRecoveryLease.Open(GameSave.SavePath(fixture.Ticket.OwnedSaveName),
            fixture.Ticket.OwnedSaveName, fixture.Store.Admission);
        Assert.True(fixture.Store.TryCaptureClosedHomeSaveContinuation(openedTicket, lineageTicket,
            ancestryFingerprint, lastExit, primary, 190, out var closedProof, out var proofRejection), proofRejection);
        Assert.NotNull(closedProof);
        Assert.Equal(160, closedProof!.CompletedSaveGameTick);
        Assert.Equal(170, closedProof.OriginalTicketMinimumGameTick);
        Assert.Equal(180, closedProof.CurrentPrimaryGameTick);
        Assert.Equal(190, closedProof.SourceGameTick);
        Assert.Equal(fixture.Store.VoyagerJourney!.ActiveActionId, closedProof.ReturnActionId);
        Assert.Equal(continuationActionId, closedProof.NativeContinuationActionId);

        using var sessions = new GameSessionTracker { RemoteResumeCheckpoints = fixture.Store };
        var coordinator = new OwnedWorldResumeCoordinator(true, 60, 10, 16, sessions, fixture.Credentials);
        var prepare = coordinator.PrepareOnMainThread(new PrepareOwnedWorldResumeRequest
        {
            ResumeToken = openedToken,
            RecoveryMode = OwnedWorldResumeModes.OpenSavedLastExit,
            ContinueClosedHomeSave = true,
            MinimumRecoveryGameTick = 190,
            ExpectedRecoveryGameTick = 190,
        });
        Assert.True(prepare.Success, prepare.Error?.Message);
        Assert.True(OwnedLastExitOpenPolicy.ConfirmsEcho(prepare.Value!));
        Assert.True(prepare.Value!.ClosedHomeSaveContinuationUsed);
        Assert.True(prepare.Value.CompletedHomeSaveContinuationUsed);
        Assert.Equal(160, prepare.Value.ClosedHomeSaveCompletedSaveGameTick);
        Assert.Equal(170, prepare.Value.ClosedHomeSaveOriginalTicketMinimumGameTick);
        Assert.Equal(180, prepare.Value.ClosedHomeSaveCurrentPrimaryGameTick);
        Assert.Equal(190, prepare.Value.CandidateGameTick);
        Assert.Equal(0, prepare.Value.AdditionalVoyagerGameTicks);
        Assert.Equal(0, prepare.Value.MaximumChargeGameTicks);

        var journeyBeforeCommit = PluginJson.Serialize(fixture.Store.VoyagerJourney);
        var commit = coordinator.CommitOnMainThread(new CommitOwnedWorldResumeRequest
        {
            PlanToken = prepare.Value.PlanToken,
            IdempotencyKey = Guid.NewGuid().ToString("D"),
            UserConfirmedInConversation = true,
            ConfirmationDigest = prepare.Value.ConfirmationDigest,
        });
        Assert.True(commit.Success, commit.Error?.Message);
        Assert.Equal(GameSave.LastExit, DSPGame.LoadedName);
        Assert.Equal(1, DSPGame.LoadCalls);
        Assert.NotNull(sessions.SavedOpenClosedHomeProof);
        Assert.Equal(closedProof.JourneyId, sessions.SavedOpenClosedHomeProof!.JourneyId);
        Assert.Equal(journeyBeforeCommit, PluginJson.Serialize(fixture.Store.VoyagerJourney));
    }

    [Fact]
    public void ExactFixedLastExitCanRegisterWithOuterPlanDigestAndRetainsOriginalBudget()
    {
        using var fixture = new Fixture();
        var deadline = DateTimeOffset.UtcNow.AddMinutes(35);
        Assert.True(fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, fixture.FailedReturnActionId, fixture.Ticket.CheckpointId,
            fixture.Ticket.SavedGameTick, fixture.Ticket.CheckpointFileFingerprint, deadline,
            out var source, out var failure), PluginJson.Serialize(failure));
        Assert.NotNull(source);
        using (source)
        {
            var outerPlanDigest = CanonicalStateHash.Combine("synthetic-outer-plan", source!.Fingerprint,
                fixture.Ticket.CheckpointFileFingerprint, deadline, source.Journey.SpentGameTicks,
                source.Journey.MaximumGameTicks, source.Journey.ReturnReserveGameTicks);
            Assert.NotEqual(source.Fingerprint, outerPlanDigest);

            Assert.True(fixture.Store.TryRegisterOriginalReturnContinuation(source,
                Guid.NewGuid().ToString("D"), explicitlyConfirmed: true, outerPlanDigest,
                source.Fingerprint, DateTimeOffset.UtcNow, out var rejection), rejection);

            var continuation = Assert.IsType<VoyagerOriginalReturnContinuationRecord>(
                fixture.Store.VoyagerJourney!.OriginalReturnContinuation);
            Assert.Equal(outerPlanDigest, continuation.PlanDigest);
            Assert.Equal(source.SourceFingerprint, continuation.SourceFingerprint);
            Assert.Equal(source.SourceContentFingerprint, continuation.SourceContentFingerprint);
            Assert.Equal(source.Journey.SpentGameTicks, continuation.OriginalSpentGameTicks);
            Assert.Equal(source.Journey.MaximumGameTicks, continuation.OriginalMaximumGameTicks);
            Assert.Equal(source.Journey.ReturnReserveGameTicks, continuation.OriginalReturnReserveGameTicks);
            Assert.Equal(source.Journey.DeadlineUtc, continuation.OriginalDeadlineUtc);
            Assert.Equal(deadline, continuation.DeadlineUtc);
            Assert.Equal("pending_native_load", continuation.State);
        }
    }

    [Theory]
    [InlineData("wrong-action")]
    [InlineData("wrong-checkpoint-fingerprint")]
    [InlineData("wrong-last-exit-tick")]
    public void OriginalReturnSourceRejectsChangedLineageOrTheNewerFailedBranchLastExit(string fault)
    {
        using var fixture = new Fixture();
        var expectedAction = fixture.FailedReturnActionId;
        var expectedCheckpointFingerprint = fixture.Ticket.CheckpointFileFingerprint;
        long expectedCheckpointTick = fixture.Ticket.SavedGameTick;
        if (fault == "wrong-action") expectedAction = Guid.NewGuid().ToString("D");
        if (fault == "wrong-checkpoint-fingerprint") expectedCheckpointFingerprint = "sha256:other-checkpoint";
        if (fault == "wrong-last-exit-tick") Fixture.WriteSave(GameSave.LastExit, 900);

        var opened = fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, expectedAction, fixture.Ticket.CheckpointId, expectedCheckpointTick,
            expectedCheckpointFingerprint, DateTimeOffset.UtcNow.AddMinutes(30), out var source, out _);

        Assert.False(opened);
        Assert.Null(source);
        Assert.Null(fixture.Store.VoyagerJourney!.OriginalReturnContinuation);
        Assert.Equal(fixture.FailedReturnActionId, fixture.ReadVoyagerJourney().ActiveActionId);
    }

    [Fact]
    public void ConfirmationCannotBindAnotherSourceEvidenceFingerprint()
    {
        using var fixture = new Fixture();
        Assert.True(fixture.Store.TryOpenOriginalReturnContinuationSource(fixture.Credentials,
            fixture.JourneyId, fixture.FailedReturnActionId, fixture.Ticket.CheckpointId,
            fixture.Ticket.SavedGameTick, fixture.Ticket.CheckpointFileFingerprint,
            DateTimeOffset.UtcNow.AddMinutes(30), out var source, out var failure), PluginJson.Serialize(failure));
        Assert.NotNull(source);
        using (source)
        {
            var outerPlanDigest = CanonicalStateHash.Combine("synthetic-outer-plan", source!.Fingerprint);
            Assert.False(fixture.Store.TryRegisterOriginalReturnContinuation(source,
                Guid.NewGuid().ToString("D"), explicitlyConfirmed: true, outerPlanDigest,
                "sha256:other-source-evidence", DateTimeOffset.UtcNow, out _));
            Assert.Null(fixture.Store.VoyagerJourney!.OriginalReturnContinuation);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private const string Identity = "synthetic-original-return-world";
        private const string Version = "0.10.35.29659";
        private const long PrimaryTick = 90;
        private const long CheckpointTick = 100;
        private const long LastExitTick = 102;
        private readonly string _root = Path.Combine(Path.GetTempPath(), "spherewright-original-return-" + Guid.NewGuid().ToString("N"));
        private readonly string _previousRoot = GameSave.Root;

        internal Fixture()
        {
            Directory.CreateDirectory(Runtime);
            Directory.CreateDirectory(Handoff);
            GameSave.Root = _root;
            WriteSave(Identity, PrimaryTick);
            WriteSave(GameSave.LastExit, LastExitTick);

            Store = NewFlightStore();
            Ticket = Store.CreateDraft(Identity, Guid.NewGuid().ToString("D"), 1, 402, 101,
                "synthetic-player", "synthetic-stars", 2, 1, JourneyId);
            WriteSave(Ticket.CheckpointSaveName, CheckpointTick);
            Store.PersistCompletedCheckpoint(Ticket, CheckpointTick);
            Assert.True(Store.TryMarkAttemptStarted(Ticket.CheckpointId, FailedReturnActionId, 101, out var started), started);
            Assert.True(Store.TryArmVoyagerNativeLaunch(Ticket.CheckpointId, FailedReturnActionId, out var armed), armed);
            Assert.True(Store.TryMarkRecoveryRequired(Ticket.CheckpointId, FailedReturnActionId, 180, out var failed), failed);
            Assert.True(Store.TryMarkReloadStarted(Ticket.CheckpointId, Guid.NewGuid().ToString("D"), out var pending), pending);
            Assert.True(Store.TryMarkReloadReconciled(Ticket.CheckpointId, Store.CurrentTicket!.ReloadActionId, out var reconciled), reconciled);

            var now = DateTimeOffset.UtcNow;
            var journalId = GameplayJournalIdentity.HashOwnedSaveIdentity(Identity);
            var cut = new OwnedWorldGameplayJournalCheckpoint
            {
                Version = OwnedWorldGameplayJournalCheckpoint.CurrentVersion,
                JournalId = journalId,
                TrackingMode = GameplayJournalTrackingModes.AttachedExistingSave,
                HistoricalCoverageComplete = true,
                TrackingStartedAtGameTick = PrimaryTick,
                MinimumDurableThroughSequence = 2,
            };
            Credentials = new OwnedWorldResumeTicketStore(Runtime, Handoff, "synthetic-bridge", Version,
                new ManualLogSource(), GameVersionAdmission.Evaluate(Version, Version));
            Credentials.ArmFromQuarantinedOwnedSession(Identity, Guid.NewGuid().ToString("D"), 402,
                LastExitTick, FailedReturnActionId, cut);
            var resumeToken = Credentials.CurrentResumeToken!;
            WriteJournal(journalId);

            var journey = new VoyagerJourneyRecord
            {
                Version = 1,
                JourneyId = JourneyId,
                OwnedSaveName = Identity,
                GameVersion = Version,
                Phase = "remote_landed",
                HomePlanetId = 101,
                HomeStarId = 1,
                DestinationStarId = 2,
                RemotePlanetId = 402,
                ReturnLeg = true,
                ActiveActionId = FailedReturnActionId,
                ActiveCheckpointId = Ticket.CheckpointId,
                StartedAtGameTick = 20,
                SpentGameTicks = 250,
                LastAccountedGameTick = 180,
                LastAccountedFlightActionId = FailedReturnActionId,
                SpentGameTicksIsConservative = false,
                MaximumGameTicks = 18000,
                PlannedSurfaceWorkGameTicks = 0,
                ReturnReserveGameTicks = 3600,
                ReturnEnergyFloorJoules = 1000,
                WithdrawalReserveJoules = 500,
                ReturnCoreEnergyMinimumJoules = 100,
                ExtraWarperReserve = 0,
                IssuedAtUtc = now.AddHours(-2),
                DeadlineUtc = now.AddHours(-2).AddSeconds(600),
                MaximumRoundTripWallSeconds = 600,
                LastLandedGameTick = CheckpointTick,
            };
            File.WriteAllText(JourneyPath, PluginJson.Serialize(journey), Encoding.UTF8);
            Store = NewFlightStore();
            Assert.NotNull(Store.VoyagerJourney);
            Assert.True(Credentials.TryGetSavedWorldOpenProvenance(resumeToken, out var ticket, out _, out _));
            Assert.NotNull(ticket);
            Assert.Null(ticket!.SavedWorldOpenOnly);
            Assert.Equal(FailedReturnActionId, ticket.QuarantineActionId);
        }

        internal string JourneyId { get; } = Guid.NewGuid().ToString("D");
        internal string FailedReturnActionId { get; } = Guid.NewGuid().ToString("D");
        internal FlightCheckpointStore Store { get; private set; } = null!;
        internal FlightCheckpointTicket Ticket { get; }
        internal OwnedWorldResumeTicketStore Credentials { get; }
        private string Runtime => Path.Combine(_root, "runtime");
        private string Handoff => Path.Combine(_root, "handoff");
        private string JourneyPath => Path.Combine(Handoff, "voyager-journey.json");

        private FlightCheckpointStore NewFlightStore() => new("synthetic-bridge", Version,
            new ManualLogSource(), Handoff, GameVersionAdmission.Evaluate(Version, Version));

        internal VoyagerJourneyRecord ReadVoyagerJourney() =>
            PluginJson.Deserialize<VoyagerJourneyRecord>(File.ReadAllText(JourneyPath))!;

        private void WriteJournal(string journalId)
        {
            var directory = Path.Combine(Runtime, "journals");
            Directory.CreateDirectory(directory);
            var journal = new GameplayJournalDocument
            {
                Version = 1,
                JournalId = journalId,
                OwnedSaveIdentityHash = journalId,
                GameVersion = Version,
                TrackingMode = GameplayJournalTrackingModes.AttachedExistingSave,
                HistoricalCoverageComplete = true,
                CreatedAtActualTime = "synthetic-original-return",
                TrackingStartedAtGameTick = PrimaryTick,
                Entries = new List<GameplayJournalEntry> { new() { Sequence = 1 }, new() { Sequence = 2 } },
            };
            File.WriteAllText(Path.Combine(directory, "gameplay-" + journalId + ".json"),
                PluginJson.Serialize(journal), Encoding.UTF8);
        }

        internal static void WriteSave(string name, long tick)
        {
            using var fixture = OwnedSavePrefixReaderTests.Fixture(identity: Identity,
                patch: 23, versionPatch: 35, versionBuild: 29659, gameDescVersion: 11, header: 8);
            var prefix = fixture.ToArray();
            var bytes = new byte[prefix.Length - sizeof(int) + 44];
            Buffer.BlockCopy(prefix, 0, bytes, 0, prefix.Length - sizeof(int));
            var nativeIdentityOffset = prefix.Length - sizeof(int);
            Buffer.BlockCopy(BitConverter.GetBytes(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).Ticks),
                0, bytes, nativeIdentityOffset, sizeof(long));
            Buffer.BlockCopy(BitConverter.GetBytes(4), 0, bytes, nativeIdentityOffset + 32, sizeof(int));
            Buffer.BlockCopy(BitConverter.GetBytes((long)bytes.Length), 0, bytes, 6, sizeof(long));
            var path = GameSave.SavePath(name);
            File.WriteAllBytes(path, bytes);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Write);
            stream.Position = 37;
            using var writer = new BinaryWriter(stream);
            writer.Write(tick);
        }

        public void Dispose()
        {
            GameSave.Root = _previousRoot;
            var full = Path.GetFullPath(_root);
            var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(Path.GetDirectoryName(full), parent, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith("spherewright-original-return-", StringComparison.Ordinal))
                throw new InvalidOperationException("Refusing to delete a test directory outside its exact temporary parent.");
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        }
    }
}
