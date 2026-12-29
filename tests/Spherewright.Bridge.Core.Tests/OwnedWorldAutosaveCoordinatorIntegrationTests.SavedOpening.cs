using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Journals;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.RuntimeDescriptor;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed partial class OwnedWorldAutosaveCoordinatorIntegrationTests
{
    // Native substitutes below implement the observed loader event/Pause contract.
    // Store, prefix/full-file leases, coordinator, journal verification, durable
    // consumption and load/adoption guard are production code. This is not Unity.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DaysOldPrimaryOpensPausedWithoutContinuingAnyOldAutomation(bool quarantined)
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        if (quarantined) SetOpenTicket(f, t => t.QuarantineActionId = Guid.NewGuid().ToString());
        var oldToken = f.Store.CurrentResumeToken!;
        var primary = File.ReadAllBytes(f.PrimaryPath);
        var journal = File.ReadAllBytes(f.JournalPath);
        Assert.False(f.Store.TryGetActiveTicket(oldToken, out _, out _));
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(oldToken, out var original, out _, out _));
        var coordinator = f.NewCoordinator();
        var prepared = coordinator.PrepareOnMainThread(OpenRequest(f));
        Assert.True(prepared.Success, prepared.Error?.Message);
        var plan = prepared.Value!;
        Assert.True(OwnedSavedWorldOpenPolicy.HasMatchingEcho(plan));
        Assert.Null(plan.EffectiveRecoveryDeadlineUtc);
        Assert.Equal(0, plan.MaximumChargeGameTicks);
        Assert.Equal(0, plan.DiscardedUnstoredProgressGameTicks);
        Assert.Equal(primary, File.ReadAllBytes(f.PrimaryPath));
        DSPGame.BeforeLoad = () =>
        {
            Assert.False(f.Store.TryGetSavedWorldOpenProvenance(oldToken, out _, out _, out _));
            Assert.Throws<IOException>(() => File.OpenWrite(f.PrimaryPath).Dispose());
            Assert.Throws<IOException>(() => File.OpenWrite(f.JournalPath).Dispose());
        };
        var commit = f.Confirmed(plan);
        var accepted = coordinator.CommitOnMainThread(commit);
        Assert.True(accepted.Success, accepted.Error?.Message);
        Assert.Equal(Identity, DSPGame.LoadedName);
        Assert.True(f.Sessions.SavedOpenObserverPrepared);
        Assert.True(f.Sessions.SavedOpenObserverBound);
        Assert.False(f.Sessions.RemoteLoaderObserverPrepared);
        Assert.Null(f.Sessions.RemoteEvidence);
        Assert.Null(f.Sessions.RecoveryAuthorization);
        Assert.True(coordinator.CommitOnMainThread(commit).Value!.IdempotentReplay);
        CompleteOpenSubstitute(f, accepted.Value!.ActionId, original!.GameplayJournalCheckpoint!);
        f.Sessions.ResumeAdoptionError = "later event before first poll";
        Assert.True(coordinator.TryGetActionResultOnMainThread(accepted.Value.ActionId, out var result));
        Assert.True(result!.Terminal && result.Succeeded);
        Assert.Equal(NormalActionStates.Completed, result.State);
        Assert.Contains("automation remains stopped", result.Message);
        var newToken = f.Store.CurrentResumeToken!;
        Assert.NotEqual(oldToken, newToken);
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(newToken, out var opened, out _, out _));
        Assert.True(opened!.SavedWorldOpenOnly);
        Assert.Null(opened.AcceptedOpenedProgressLossProof);
        Assert.False(f.Store.TryValidateAcceptedOpenedProgressLossProof(opened, out _));
        Assert.False(f.Store.TryGetActiveTicket(newToken, out _, out _));
        Assert.False(f.Store.TryGetFixedAutosaveProvenance(newToken, out _, out _, out _));
        Assert.False(f.Store.TryGetExpiredPrimaryProvenance(newToken, out _, out _, out _));
        Assert.Equal(primary, File.ReadAllBytes(f.PrimaryPath));
        Assert.Equal(journal, File.ReadAllBytes(f.JournalPath));
        f.Sessions.ResumeAdoptionError = "a later unrelated event";
        Assert.True(coordinator.TryGetActionResultOnMainThread(accepted.Value.ActionId, out var repeated));
        Assert.True(repeated!.Succeeded);
        Assert.Equal(1, DSPGame.LoadCalls);
    }

    [Fact]
    public void ACompletedOpeningRemainsOpenableWeeksLaterButNeverBecomesAnAutomationPermit()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(f.Token, out var original, out _, out _));
        var c = f.NewCoordinator();
        var p = c.PrepareOnMainThread(OpenRequest(f)).Value!;
        var committed = c.CommitOnMainThread(f.Confirmed(p));
        Assert.True(committed.Success, committed.Error?.Message);
        CompleteOpenSubstitute(f, committed.Value!.ActionId, original!.GameplayJournalCheckpoint!);
        SetOpenTicket(f, t =>
        {
            t.SourceProcessId = int.MaxValue;
            t.IssuedAtUtc = DateTimeOffset.UtcNow.AddDays(-30);
            t.ExpiresAtUtc = t.IssuedAtUtc.AddDays(1);
        });
        var token = f.Store.CurrentResumeToken!;
        Assert.False(f.Store.TryGetActiveTicket(token, out _, out _));
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(token, out _, out _, out _));
        var second = f.NewCoordinator().PrepareOnMainThread(OpenRequest(f));
        Assert.True(second.Success, second.Error?.Message);
        Assert.True(second.Value!.PreviousAutomationRemainsStopped);
        Assert.False(f.NewCoordinator().PrepareOnMainThread(new() { ResumeToken = token }).Success);
    }

    [Fact]
    public void UnstoredProgressLossRequiresTheExactSeparateOwnerGrantAndRetainsOriginalFloor()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        const long gap = 37;
        SetOpenTicket(f, t => { t.MinimumGameTick = SavedTick + gap; t.QuarantineActionId = Guid.NewGuid().ToString(); });
        var c = f.NewCoordinator();
        Assert.False(c.PrepareOnMainThread(OpenRequest(f)).Success);
        var request = OpenRequest(f);
        request.AcceptUnstoredProgressLoss = true;
        request.MinimumRecoveryGameTick = SavedTick + gap;
        request.ExpectedRecoveryGameTick = SavedTick;
        var before = File.ReadAllBytes(f.TicketReplicaPath(false));
        var plan = c.PrepareOnMainThread(request);
        Assert.True(plan.Success, plan.Error?.Message);
        Assert.Equal(gap, plan.Value!.DiscardedUnstoredProgressGameTicks);
        Assert.Equal(before, File.ReadAllBytes(f.TicketReplicaPath(false)));
        var granted = c.CommitOnMainThread(f.Confirmed(plan.Value));
        Assert.True(granted.Success, granted.Error?.Message);
        var attempts = Directory.GetFiles(Path.GetDirectoryName(f.TicketReplicaPath(false))!, "owned-world-reauthorization-attempt-*.json");
        var retained = Spherewright.Plugin.Transport.PluginJson.Deserialize<OwnedWorldReauthorizationAttempt>(File.ReadAllText(Assert.Single(attempts)))!;
        Assert.Equal(SavedTick + gap, retained.Ticket.MinimumGameTick);
        Assert.Equal(1, DSPGame.LoadCalls);
    }

    [Fact]
    public void SavedOpeningDisclosesProtectedAndHigherOwnerObservedProgressWithoutLoweringEither()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        const long protectedFloor = SavedTick + 80;
        const long ownerObservedFloor = SavedTick + 125;
        using var primarySource = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, f.Store.Admission);
        SetOpenTicket(f, t =>
        {
            t.SavedWorldOpenOnly = true;
            t.MinimumGameTick = SavedTick;
            t.ObservedProgressGameTickFloor = protectedFloor;
            t.QuarantineActionId = Guid.NewGuid().ToString();
            t.SavedWorldOpenExactLastExit = false;
            t.SavedWorldOpenSourceFileFingerprint = primarySource.Fingerprint;
            t.SavedWorldOpenSourceContentFingerprint = primarySource.ContentFingerprint;
            t.SavedWorldOpenActionTerminalCompleted = true;
            t.SavedWorldOpenActionTerminalGameTick = SavedTick;
        });

        var coordinator = f.NewCoordinator();
        var noLoss = coordinator.PrepareOnMainThread(OpenRequest(f));
        Assert.True(noLoss.Success, noLoss.Error?.Message);
        Assert.Equal(0, noLoss.Value!.DiscardedUnstoredProgressGameTicks);
        Assert.True(noLoss.Value.OpensSavedWorldOnly);
        Assert.True(noLoss.Value.PreviousAutomationRemainsStopped);
        Assert.True(noLoss.Value.NewChargingProhibited);

        var lowerThanProtected = OpenRequest(f);
        lowerThanProtected.AcceptUnstoredProgressLoss = true;
        lowerThanProtected.MinimumRecoveryGameTick = protectedFloor - 1;
        lowerThanProtected.ExpectedRecoveryGameTick = SavedTick;
        Assert.False(coordinator.PrepareOnMainThread(lowerThanProtected).Success);

        var request = OpenRequest(f);
        request.AcceptUnstoredProgressLoss = true;
        request.MinimumRecoveryGameTick = ownerObservedFloor;
        request.ExpectedRecoveryGameTick = SavedTick;
        var prepared = coordinator.PrepareOnMainThread(request);
        Assert.True(prepared.Success, prepared.Error?.Message);
        Assert.Equal(ownerObservedFloor - SavedTick, prepared.Value!.DiscardedUnstoredProgressGameTicks);
        Assert.Contains(ownerObservedFloor.ToString(), prepared.Value.ConfirmationPrompt);
        Assert.Contains((ownerObservedFloor - SavedTick).ToString(), prepared.Value.ConfirmationPrompt);

        var changedTicket = Spherewright.Plugin.Transport.PluginJson.Deserialize<OwnedWorldResumeTicket>(File.ReadAllText(f.TicketReplicaPath(false)))!;
        changedTicket.ObservedProgressGameTickFloor = protectedFloor + 1;
        File.WriteAllText(f.TicketReplicaPath(false), Spherewright.Plugin.Transport.PluginJson.Serialize(changedTicket));
        File.WriteAllText(f.TicketReplicaPath(true), Spherewright.Plugin.Transport.PluginJson.Serialize(changedTicket));
        f.ReopenStore();
        Assert.False(coordinator.CommitOnMainThread(f.Confirmed(prepared.Value)).Success);
        Assert.Equal(0, DSPGame.LoadCalls);
    }

    [Fact]
    public void NoLossSavedOpeningDoesNotReclassifyHistoricalFloorAsNewLoss()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        const long protectedFloor = SavedTick + 80;
        SetOpenTicket(f, t =>
        {
            t.SavedWorldOpenOnly = true;
            t.MinimumGameTick = SavedTick;
            t.ObservedProgressGameTickFloor = protectedFloor;
        });

        var prepared = f.NewCoordinator().PrepareOnMainThread(OpenRequest(f));
        Assert.True(prepared.Success, prepared.Error?.Message);
        Assert.Equal(SavedTick, prepared.Value!.CandidateGameTick);
        Assert.Equal(0, prepared.Value.DiscardedUnstoredProgressGameTicks);
        Assert.True(prepared.Value.OpensSavedWorldOnly);
        Assert.True(prepared.Value.PreviousAutomationRemainsStopped);
        Assert.True(prepared.Value.NewChargingProhibited);
    }

    [Fact]
    public void HigherOwnerObservedFloorLoadsOnceAndPersistsExactDiscardDisclosure()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        const long protectedFloor = SavedTick + 80;
        const long ownerObservedFloor = SavedTick + 125;
        WriteNativeIdentityAtTick(f.PrimaryPath, SavedTick);
        WriteNativeIdentityAtTick(GameSave.SavePath(GameSave.LastExit), ownerObservedFloor);
        using var openedPrimary = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, f.Store.Admission);
        SetOpenTicket(f, t =>
        {
            t.SavedWorldOpenOnly = true;
            t.MinimumGameTick = SavedTick;
            t.ObservedProgressGameTickFloor = protectedFloor;
            t.QuarantineActionId = Guid.NewGuid().ToString();
            t.SavedWorldOpenExactLastExit = false;
            t.SavedWorldOpenSourceFileFingerprint = openedPrimary.Fingerprint;
            t.SavedWorldOpenSourceContentFingerprint = openedPrimary.ContentFingerprint;
            t.SavedWorldOpenActionTerminalCompleted = true;
            t.SavedWorldOpenActionTerminalGameTick = SavedTick;
        });
        using (var primary = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, f.Store.Admission))
        using (var lastExit = OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit), Identity, f.Store.Admission))
            Assert.True(primary.HasSameNativeWorldIdentity(lastExit));
        var originalToken = f.Store.CurrentResumeToken!;
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(originalToken, out var original, out _, out _));
        var journal = File.ReadAllBytes(f.JournalPath);

        var coordinator = f.NewCoordinator();
        var request = OpenRequest(f);
        request.AcceptUnstoredProgressLoss = true;
        request.MinimumRecoveryGameTick = ownerObservedFloor;
        request.ExpectedRecoveryGameTick = SavedTick;
        var prepared = coordinator.PrepareOnMainThread(request);
        Assert.True(prepared.Success, prepared.Error?.Message);
        Assert.Equal(ownerObservedFloor - SavedTick, prepared.Value!.DiscardedUnstoredProgressGameTicks);
        Assert.Contains(ownerObservedFloor.ToString(), prepared.Value.ConfirmationPrompt);

        DSPGame.BeforeLoad = () =>
        {
            Assert.False(f.Store.TryGetSavedWorldOpenProvenance(originalToken, out _, out _, out _));
            Assert.Throws<IOException>(() => File.OpenWrite(f.PrimaryPath).Dispose());
            Assert.Throws<IOException>(() => File.OpenWrite(f.JournalPath).Dispose());
        };
        var accepted = coordinator.CommitOnMainThread(f.Confirmed(prepared.Value));
        Assert.True(accepted.Success, accepted.Error?.Message);
        Assert.Equal(Identity, DSPGame.LoadedName);
        Assert.Equal(1, DSPGame.LoadCalls);
        Assert.True(f.Sessions.SavedOpenObserverPrepared);
        Assert.True(f.Sessions.SavedOpenObserverBound);

        CompleteOpenSubstitute(f, accepted.Value!.ActionId, original!.GameplayJournalCheckpoint!, original, ownerObservedFloor);
        Assert.True(coordinator.TryGetActionResultOnMainThread(accepted.Value.ActionId, out var result));
        Assert.True(result!.Terminal && result.Succeeded);
        var openedToken = f.Store.CurrentResumeToken!;
        Assert.NotEqual(originalToken, openedToken);
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(openedToken, out var opened, out _, out _));
        Assert.Equal(SavedTick, opened!.MinimumGameTick);
        Assert.Equal(ownerObservedFloor, opened.ObservedProgressGameTickFloor);
        Assert.NotNull(opened.AcceptedOpenedProgressLossProof);
        Assert.Equal(false, opened.SavedWorldOpenExactLastExit);
        Assert.Equal(ownerObservedFloor - SavedTick, opened.AcceptedOpenedProgressLossProof!.DiscardedUnstoredProgressGameTicks);
        var proofCandidate = Spherewright.Plugin.Transport.PluginJson.Deserialize<OwnedWorldResumeTicket>(
            Spherewright.Plugin.Transport.PluginJson.Serialize(opened))!;
        proofCandidate.SavedWorldOpenActionTerminalCompleted = true;
        proofCandidate.SavedWorldOpenActionTerminalGameTick = SavedTick;
        Assert.True(f.Store.TryValidateAcceptedOpenedProgressLossProof(proofCandidate, out var candidateRejection), candidateRejection);
        Assert.True(opened.SavedWorldOpenActionTerminalCompleted, result.Message);
        Assert.Equal(accepted.Value.ActionId, opened.QuarantineActionId);
        Assert.True(f.Store.TryValidateAcceptedOpenedProgressLossProof(opened, out var proofRejection), proofRejection);
        var healthyCheckpoint = Spherewright.Plugin.Transport.PluginJson.Deserialize<OwnedWorldGameplayJournalCheckpoint>(
            Spherewright.Plugin.Transport.PluginJson.Serialize(opened.GameplayJournalCheckpoint))!;
        f.Store.ArmFromHealthySavedOwnedSession(Identity, Guid.NewGuid().ToString("D"), 104, SavedTick,
            healthyCheckpoint);
        Assert.True(f.Store.TryGetActiveTicket(f.Store.CurrentResumeToken!, out var healthy, out var healthyRejection), healthyRejection);
        Assert.Equal(opened.AcceptedOpenedProgressLossProof.ConfirmationDigest,
            healthy!.AcceptedOpenedProgressLossProof?.ConfirmationDigest);
        Assert.Equal(opened.AcceptedOpenedProgressLossProof.AcceptedProgressFloorGameTick,
            healthy.AcceptedOpenedProgressLossProof?.AcceptedProgressFloorGameTick);
        Assert.Equal(opened.AcceptedOpenedProgressLossProof.DiscardedUnstoredProgressGameTicks,
            healthy.AcceptedOpenedProgressLossProof?.DiscardedUnstoredProgressGameTicks);
        Assert.Equal(journal, File.ReadAllBytes(f.JournalPath));
        Assert.Equal(1, DSPGame.LoadCalls);
    }

    [Fact]
    public void MarkerlessSuccessfulPrimaryOpenNeedsFreshExactLossReopenBeforeContinuationMarkerExists()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        WriteNativeIdentityAtTick(f.PrimaryPath, SavedTick);
        WriteNativeIdentityAtTick(GameSave.SavePath(GameSave.LastExit), SavedTick);
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(f.Token, out var original, out _, out _));

        var firstCoordinator = f.NewCoordinator();
        var firstPlan = firstCoordinator.PrepareOnMainThread(OpenRequest(f));
        Assert.True(firstPlan.Success, firstPlan.Error?.Message);
        var firstOpen = firstCoordinator.CommitOnMainThread(f.Confirmed(firstPlan.Value!));
        Assert.True(firstOpen.Success, firstOpen.Error?.Message);
        CompleteOpenSubstitute(f, firstOpen.Value!.ActionId, original!.GameplayJournalCheckpoint!);
        Assert.True(firstCoordinator.TryGetActionResultOnMainThread(firstOpen.Value.ActionId, out var firstTerminal));
        Assert.True(firstTerminal!.Terminal && firstTerminal.Succeeded);
        var markerlessToken = f.Store.CurrentResumeToken!;
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(markerlessToken, out var markerless, out _, out _));
        Assert.Null(markerless!.AcceptedOpenedProgressLossProof);
        Assert.True(markerless.SavedWorldOpenActionTerminalCompleted);

        var discloseLoss = OpenRequest(f);
        discloseLoss.AcceptUnstoredProgressLoss = true;
        discloseLoss.MinimumRecoveryGameTick = SavedTick + 40;
        discloseLoss.ExpectedRecoveryGameTick = SavedTick;
        var reopenCoordinator = f.NewCoordinator();
        var reopenPlan = reopenCoordinator.PrepareOnMainThread(discloseLoss);
        Assert.True(reopenPlan.Success, reopenPlan.Error?.Message);
        Assert.Equal(40, reopenPlan.Value!.DiscardedUnstoredProgressGameTicks);
        var secondOpen = reopenCoordinator.CommitOnMainThread(f.Confirmed(reopenPlan.Value));
        Assert.True(secondOpen.Success, secondOpen.Error?.Message);
        CompleteOpenSubstitute(f, secondOpen.Value!.ActionId, markerless.GameplayJournalCheckpoint!, markerless,
            SavedTick + 40);
        Assert.True(reopenCoordinator.TryGetActionResultOnMainThread(secondOpen.Value.ActionId, out var secondTerminal));
        Assert.True(secondTerminal!.Terminal && secondTerminal.Succeeded);

        var freshToken = f.Store.CurrentResumeToken!;
        Assert.True(f.Store.TryGetSavedWorldOpenProvenance(freshToken, out var opened, out _, out _));
        Assert.NotNull(opened!.AcceptedOpenedProgressLossProof);
        Assert.True(opened.SavedWorldOpenActionTerminalCompleted, secondTerminal.Message);
        Assert.True(f.Store.TryValidateAcceptedOpenedProgressLossProof(opened, out var proofRejection), proofRejection);
        Assert.Equal(SavedTick + 40, opened.ObservedProgressGameTickFloor);
        Assert.Equal(40, opened.AcceptedOpenedProgressLossProof!.DiscardedUnstoredProgressGameTicks);
        Assert.Equal(2, DSPGame.LoadCalls);
    }

    [Theory]
    [InlineData("missing_terminal")]
    [InlineData("failed_terminal")]
    [InlineData("wrong_terminal_tick")]
    [InlineData("changed_source")]
    public void ExplicitLossReopenOfSavedPrimaryRequiresItsPriorSuccessfulTerminalAndExactSource(string fault)
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        using var primarySource = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, f.Store.Admission);
        SetOpenTicket(f, t =>
        {
            t.SavedWorldOpenOnly = true;
            t.SavedWorldOpenExactLastExit = false;
            t.MinimumGameTick = SavedTick;
            t.ObservedProgressGameTickFloor = SavedTick + 40;
            t.QuarantineActionId = Guid.NewGuid().ToString();
            t.SavedWorldOpenSourceFileFingerprint = fault == "changed_source"
                ? "sha256:" + new string('b', 64) : primarySource.Fingerprint;
            t.SavedWorldOpenSourceContentFingerprint = primarySource.ContentFingerprint;
            t.SavedWorldOpenActionTerminalCompleted = fault is not ("missing_terminal" or "failed_terminal");
            t.SavedWorldOpenActionTerminalGameTick = fault == "wrong_terminal_tick" ? SavedTick - 1 : SavedTick;
        });
        var request = OpenRequest(f);
        request.AcceptUnstoredProgressLoss = true;
        request.MinimumRecoveryGameTick = SavedTick + 40;
        request.ExpectedRecoveryGameTick = SavedTick;

        var prepared = f.NewCoordinator().PrepareOnMainThread(request);

        Assert.False(prepared.Success);
        Assert.Equal(0, DSPGame.LoadCalls);
        Assert.True(f.HasTicketReplicas());
    }

    [Fact]
    public void ActiveFixedAutosaveDisclosesJournalProgressFloorAndPreservesContinuousTail()
    {
        using var f = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0);
        const long protectedFloor = SavedTick + 80;
        AppendJournalTail(f, 3, protectedFloor);
        var originalJournal = File.ReadAllBytes(f.JournalPath);
        var token = f.Store.CurrentResumeToken!;
        Assert.True(f.Store.TryGetActiveTicket(token, out _, out _));
        Assert.False(f.Store.TryGetSavedWorldOpenProvenance(token, out _, out _, out _));
        Assert.True(f.Store.TryGetFixedAutosaveProvenance(token, out _, out _, out _));

        var belowFloor = new PrepareOwnedWorldResumeRequest
        {
            ResumeToken = token,
            RecoveryMode = OwnedWorldResumeModes.ReauthorizeFixedAutosave0,
            MinimumRecoveryGameTick = protectedFloor - 1,
            ExpectedRecoveryGameTick = CandidateTick,
        };
        Assert.False(f.NewCoordinator().PrepareOnMainThread(belowFloor).Success);
        Assert.Equal(0, DSPGame.LoadCalls);

        var request = new PrepareOwnedWorldResumeRequest
        {
            ResumeToken = token,
            RecoveryMode = OwnedWorldResumeModes.ReauthorizeFixedAutosave0,
            MinimumRecoveryGameTick = protectedFloor,
            ExpectedRecoveryGameTick = CandidateTick,
        };
        var coordinator = f.NewCoordinator();
        var prepared = coordinator.PrepareOnMainThread(request);
        Assert.True(prepared.Success, prepared.Error?.Message);
        Assert.Equal(6, prepared.Value!.RecoveryEvidenceVersion);
        Assert.True(prepared.Value.ExactNativeWorldIdentityVerified);
        Assert.Equal(protectedFloor, prepared.Value.RequiredProgressFloorGameTick);
        Assert.Equal(CandidateTick, prepared.Value.CandidateGameTick);
        Assert.Contains("continuous append-only tail", prepared.Value.ConfirmationPrompt);
        Assert.Equal(originalJournal, File.ReadAllBytes(f.JournalPath));

        DSPGame.BeforeLoad = () =>
        {
            Assert.False(f.Store.TryGetFixedAutosaveProvenance(token, out _, out _, out _));
            Assert.Throws<IOException>(() => File.OpenWrite(f.PrimaryPath).Dispose());
            Assert.Throws<IOException>(() => File.OpenWrite(f.JournalPath).Dispose());
        };
        var committed = coordinator.CommitOnMainThread(f.Confirmed(prepared.Value));
        Assert.True(committed.Success, committed.Error?.Message);
        Assert.Equal(1, DSPGame.LoadCalls);
        Assert.Equal(GameSave.AutoSave0, DSPGame.LoadedName);
        Assert.True(f.Sessions.FixedAutosave);
        Assert.Equal(CandidateTick, f.Sessions.SourceLease!.Prefix.GameTick);
        Assert.NotNull(f.Sessions.JournalLease);
        Assert.Equal(originalJournal, File.ReadAllBytes(f.JournalPath));
    }

    [Fact]
    public void ActiveFixedAutosaveBindsTheCompleteAppendedJournalAtCommit()
    {
        using var f = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0);
        const long protectedFloor = SavedTick + 80;
        AppendJournalTail(f, 3, protectedFloor);
        var token = f.Store.CurrentResumeToken!;
        var request = new PrepareOwnedWorldResumeRequest
        {
            ResumeToken = token,
            RecoveryMode = OwnedWorldResumeModes.ReauthorizeFixedAutosave0,
            MinimumRecoveryGameTick = protectedFloor,
            ExpectedRecoveryGameTick = CandidateTick,
        };
        var coordinator = f.NewCoordinator();
        var prepared = coordinator.PrepareOnMainThread(request);
        Assert.True(prepared.Success, prepared.Error?.Message);
        AppendJournalTail(f, 4, protectedFloor + 1);

        var result = coordinator.CommitOnMainThread(f.Confirmed(prepared.Value!));
        Assert.False(result.Success);
        Assert.Equal(0, DSPGame.LoadCalls);
        Assert.True(f.Store.TryGetFixedAutosaveProvenance(token, out _, out _, out _));
        Assert.True(f.HasTicketReplicas());
    }

    [Fact]
    public void FixedAutosaveRejectsSameSaveNameWithDifferentNativeWorldIdentity()
    {
        using var f = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0);
        long nativeIdentityOffset;
        using (var candidate = OwnedSaveRecoveryLease.Open(f.CandidatePath, Identity, f.Store.Admission))
            nativeIdentityOffset = candidate.Prefix.PrefixEnd;
        var bytes = File.ReadAllBytes(f.CandidatePath);
        bytes[checked((int)nativeIdentityOffset + 8)] ^= 1;
        File.WriteAllBytes(f.CandidatePath, bytes);

        var prepared = f.Coordinator.PrepareOnMainThread(f.Request());

        Assert.False(prepared.Success);
        Assert.Contains("same native world identity", prepared.Error!.Message);
        Assert.True(f.HasActiveProvenance());
        Assert.True(f.HasTicketReplicas());
        Assert.Equal(0, DSPGame.LoadCalls);
    }

    [Fact]
    public void FixedAutosaveRechecksNativeWorldIdentityBeforeSingleConsumption()
    {
        using var f = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0);
        var prepared = f.Prepare();
        long nativeIdentityOffset;
        using (var candidate = OwnedSaveRecoveryLease.Open(f.CandidatePath, Identity, f.Store.Admission))
            nativeIdentityOffset = candidate.Prefix.PrefixEnd;
        var bytes = File.ReadAllBytes(f.CandidatePath);
        bytes[checked((int)nativeIdentityOffset + 8)] ^= 1;
        File.WriteAllBytes(f.CandidatePath, bytes);

        var committed = f.Coordinator.CommitOnMainThread(f.Confirmed(prepared));

        Assert.False(committed.Success);
        Assert.Equal(0, DSPGame.LoadCalls);
        Assert.True(f.HasActiveProvenance());
        Assert.True(f.HasTicketReplicas());
    }

    [Fact]
    public void JournalTailSupportIsLimitedToActiveFixedAutosaveAndRequiresContinuousSequence()
    {
        using (var expired = new Fixture(OwnedWorldResumeModes.ReauthorizeExpiredAutosave0))
        {
            Assert.True(expired.Store.TryGetExpiredPrimaryProvenance(expired.Token, out _, out _, out _));
            AppendJournalTail(expired, 3);
            Assert.False(expired.Store.TryGetExpiredPrimaryProvenance(expired.Token, out _, out _, out _));
        }

        using (var savedOpen = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0))
        {
            SetOpenTicket(savedOpen, t =>
            {
                t.SavedWorldOpenOnly = true;
                t.ObservedProgressGameTickFloor = SavedTick + 80;
                t.QuarantineActionId = Guid.NewGuid().ToString("D");
            });
            AppendJournalTail(savedOpen, 3, SavedTick + 80);
            Assert.False(savedOpen.Store.TryGetFixedAutosaveProvenance(savedOpen.Store.CurrentResumeToken!, out _, out _, out _));
        }
        using (var gap = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0))
        {
            AppendJournalTail(gap, 4); // The checkpoint is 2; sequence 3 is missing.
            Assert.False(gap.Store.TryGetFixedAutosaveProvenance(gap.Store.CurrentResumeToken!, out _, out _, out _));
        }
        using (var negativeTick = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0))
        {
            AppendJournalTail(negativeTick, 3, -1);
            Assert.False(negativeTick.Store.TryGetFixedAutosaveProvenance(
                negativeTick.Store.CurrentResumeToken!, out _, out _, out _, out _));
        }
        using (var oversized = new Fixture(OwnedWorldResumeModes.ReauthorizeFixedAutosave0))
        {
            var journal = Spherewright.Plugin.Transport.PluginJson.Deserialize<GameplayJournalDocument>(
                File.ReadAllText(oversized.JournalPath))!;
            journal.Entries[0].Name = new string('x', OwnedWorldResumeTicketStore.MaximumReauthorizationJournalBytes + 1);
            File.WriteAllText(oversized.JournalPath, Spherewright.Plugin.Transport.PluginJson.Serialize(journal));
            Assert.False(oversized.Store.TryGetFixedAutosaveProvenance(
                oversized.Store.CurrentResumeToken!, out _, out _, out _, out _));
        }
    }

    [Fact]
    public void OpenedHomeSaveBindingSeparatesPrimaryWriteTargetFromLastExitComparison()
    {
        static string Hash(string value) => CanonicalStateHash.Combine("opened-home-binding-fixture-v1", value);
        var actionId = Guid.NewGuid().ToString("D");
        var sessionId = Guid.NewGuid().ToString("D");
        var evidenceHash = Hash("evidence");
        var exactPrimaryHash = Hash("exact-existing-primary");
        var acceptedPrimaryHash = Hash("accepted-opened-primary");
        var lastExitHash = Hash("unchanged-last-exit");
        var acceptedProofHash = Hash("accepted-loss-proof");

        // The LastExit-open route binds the old owned primary write target.
        var exactLastExit = OpenedHomeSaveContinuationBinding.Create(
            actionId, sessionId, 104, sourceGameTick: 156_200_000,
            expectedExistingPrimaryGameTick: 156_160_775, expectedExistingPrimaryFileFingerprint: exactPrimaryHash,
            unchangedLastExitGameTick: null, unchangedLastExitFileFingerprint: string.Empty,
            acceptedPrimaryLossProofFingerprint: string.Empty, evidenceFingerprint: evidenceHash);
        Assert.True(exactLastExit.IsStructurallyValid);
        Assert.True(exactLastExit.MatchesExpectedExistingPrimary(156_160_775, exactPrimaryHash));
        Assert.False(exactLastExit.MatchesExpectedExistingPrimary(156_160_776, exactPrimaryHash));
        Assert.False(exactLastExit.MatchesExpectedExistingPrimary(156_160_775, Hash("changed-primary")));
        Assert.False(exactLastExit.MatchesUnchangedLastExit(156_160_775, exactPrimaryHash));

        // The accepted-primary route binds that primary for the write gate and
        // separately binds the older LastExit for the post-Save unchanged check.
        var acceptedPrimary = OpenedHomeSaveContinuationBinding.Create(
            actionId, sessionId, 104, sourceGameTick: 156_160_775,
            expectedExistingPrimaryGameTick: 156_160_775, expectedExistingPrimaryFileFingerprint: acceptedPrimaryHash,
            unchangedLastExitGameTick: 154_699_034, unchangedLastExitFileFingerprint: lastExitHash,
            acceptedPrimaryLossProofFingerprint: acceptedProofHash, evidenceFingerprint: evidenceHash);
        Assert.True(acceptedPrimary.IsStructurallyValid);
        Assert.True(acceptedPrimary.MatchesExpectedExistingPrimary(156_160_775, acceptedPrimaryHash));
        Assert.True(acceptedPrimary.MatchesUnchangedLastExit(154_699_034, lastExitHash));
        Assert.False(acceptedPrimary.MatchesExpectedExistingPrimary(154_699_034, lastExitHash));
        Assert.False(acceptedPrimary.MatchesUnchangedLastExit(156_160_775, acceptedPrimaryHash));
        Assert.False(acceptedPrimary.MatchesUnchangedLastExit(154_699_035, lastExitHash));
        Assert.False(acceptedPrimary.MatchesUnchangedLastExit(154_699_034, Hash("changed-last-exit")));

        var changedPrimaryBinding = OpenedHomeSaveContinuationBinding.Create(
            actionId, sessionId, 104, 156_160_775, 156_160_775, Hash("changed-primary"),
            154_699_034, lastExitHash, acceptedProofHash, evidenceHash);
        var changedLastExitBinding = OpenedHomeSaveContinuationBinding.Create(
            actionId, sessionId, 104, 156_160_775, 156_160_775, acceptedPrimaryHash,
            154_699_034, Hash("changed-last-exit"), acceptedProofHash, evidenceHash);
        Assert.NotEqual(acceptedPrimary.Fingerprint, changedPrimaryBinding.Fingerprint);
        Assert.NotEqual(acceptedPrimary.Fingerprint, changedLastExitBinding.Fingerprint);
        Assert.Throws<InvalidOperationException>(() => OpenedHomeSaveContinuationBinding.Create(
            actionId, sessionId, 104, 156_160_775, 156_160_775, acceptedPrimaryHash,
            null, string.Empty, acceptedProofHash, evidenceHash));
    }

    [Theory]
    [InlineData("primary")]
    [InlineData("journal")]
    [InlineData("ticket")]
    [InlineData("revision")]
    [InlineData("confirmation")]
    public void SavedOpeningRechecksAllEvidenceBeforeConsumingOrLoading(string change)
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        var c = f.NewCoordinator();
        var p = c.PrepareOnMainThread(OpenRequest(f)).Value!;
        var request = f.Confirmed(p);
        switch (change)
        {
            case "primary": var data = File.ReadAllBytes(f.PrimaryPath); data[^1]++; File.WriteAllBytes(f.PrimaryPath, data); break;
            case "journal": f.WriteJournal("changed-content"); break;
            case "ticket": SetOpenTicket(f, t => t.MinimumGameTick++); break;
            case "revision": f.Sessions.Revision++; break;
            case "confirmation": request.UserConfirmedInConversation = false; break;
        }
        Assert.False(c.CommitOnMainThread(request).Success);
        Assert.Equal(0, DSPGame.LoadCalls);
        Assert.True(f.HasTicketReplicas());
    }

    [Theory]
    [InlineData("foreign-identity")]
    [InlineData("native-version")]
    [InlineData("missing-primary")]
    [InlineData("replica-mismatch")]
    [InlineData("journal-missing")]
    public void SavedOpeningNeverFallsBackOrWeakensIdentityAndJournalChecks(string change)
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        switch (change)
        {
            case "foreign-identity": Fixture.WriteSave(f.PrimaryPath, "synthetic-foreign-owned-identity", SavedTick); break;
            case "native-version": Fixture.WriteSave(f.PrimaryPath, Identity, SavedTick, 29104); break;
            case "missing-primary": File.Delete(f.PrimaryPath); break;
            case "replica-mismatch": f.ChangeTicketReplica(true, t => t.ExpiresAtUtc = t.ExpiresAtUtc.AddDays(1)); break;
            case "journal-missing": File.Delete(f.JournalPath); break;
        }
        Assert.False(f.NewCoordinator().PrepareOnMainThread(OpenRequest(f)).Success);
        Assert.Equal(0, DSPGame.LoadCalls);
    }

    [Fact]
    public void AmbiguousSavedLoadIsConsumedAndNeverReplayedWithAnotherKey()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        var c = f.NewCoordinator(); var p = c.PrepareOnMainThread(OpenRequest(f)).Value!;
        var request = f.Confirmed(p); var dispatches = 0;
        DSPGame.BeforeLoad = () => { dispatches++; throw new IOException("synthetic partial Native dispatch"); };
        var accepted = c.CommitOnMainThread(request);
        Assert.True(accepted.Success);
        Assert.Equal(NormalActionStates.OutcomeUnknown, accepted.Value!.State);
        Assert.True(c.CommitOnMainThread(request).Value!.IdempotentReplay);
        Assert.False(c.PrepareOnMainThread(OpenRequest(f)).Success);
        Assert.Equal(1, dispatches);
        Assert.False(f.HasTicketReplicas());
    }

    [Fact]
    public void NewerCompletePrimaryCanOpenWithoutInventingAnEqualTicketMinimum()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        SetOpenTicket(f, t => t.QuarantineActionId = Guid.NewGuid().ToString());
        Fixture.WriteSave(f.PrimaryPath, Identity, SavedTick + 40);
        var ticket = File.ReadAllBytes(f.TicketReplicaPath(false));
        var plan = f.NewCoordinator().PrepareOnMainThread(OpenRequest(f));
        Assert.True(plan.Success, plan.Error?.Message);
        Assert.Equal(SavedTick + 40, plan.Value!.CandidateGameTick);
        Assert.Equal(0, plan.Value.DiscardedUnstoredProgressGameTicks);
        Assert.Equal(ticket, File.ReadAllBytes(f.TicketReplicaPath(false)));
    }

    [Fact]
    public void NewerOwnedLastExitIsBoundAsKnownProgressAndCannotBeSilentlyRolledBack()
    {
        using var f = new Fixture(OwnedWorldResumeModes.OpenSavedPrimary);
        var path = GameSave.SavePath(GameSave.LastExit);
        Fixture.WriteSave(path, Identity, SavedTick + 40);
        var c = f.NewCoordinator();
        Assert.False(c.PrepareOnMainThread(OpenRequest(f)).Success);
        var request = OpenRequest(f);
        request.AcceptUnstoredProgressLoss = true; request.MinimumRecoveryGameTick = SavedTick + 40;
        request.ExpectedRecoveryGameTick = SavedTick;
        var plan = c.PrepareOnMainThread(request);
        Assert.True(plan.Success, plan.Error?.Message);
        Assert.Equal(40, plan.Value!.DiscardedUnstoredProgressGameTicks);
        var bytes = File.ReadAllBytes(path); bytes[^1]++; File.WriteAllBytes(path, bytes);
        Assert.False(c.CommitOnMainThread(f.Confirmed(plan.Value)).Success);
        Assert.Equal(0, DSPGame.LoadCalls);
    }

    private static PrepareOwnedWorldResumeRequest OpenRequest(Fixture f) => new()
    { ResumeToken = f.Store.CurrentResumeToken ?? f.Token, RecoveryMode = OwnedWorldResumeModes.OpenSavedPrimary };

    private static void WriteNativeIdentityAtTick(string path, long gameTick)
    {
        using var stream = OwnedSavePrefixReaderTests.Fixture(identity: Identity, versionPatch: 35,
            versionBuild: 29088, patch: 23, gameDescVersion: 10);
        var prefix = OwnedSavePrefixReader.Read(stream, Identity);
        stream.SetLength(prefix.PrefixEnd);
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            stream.Position = prefix.PrefixEnd;
            writer.Write(638000000000000000L);
            writer.Write(0); writer.Write(10); writer.Write(35); writer.Write(29088);
            writer.Write(20200403); writer.Write(73); writer.Write(64); writer.Write(0); writer.Write(1);
            stream.Position = 36;
            writer.Write(gameTick);
            stream.Position = 6;
            writer.Write(stream.Length);
        }
        File.WriteAllBytes(path, stream.ToArray());
    }

    private static void SetOpenTicket(Fixture f, Action<OwnedWorldResumeTicket> change)
    {
        var ticket = Spherewright.Plugin.Transport.PluginJson.Deserialize<OwnedWorldResumeTicket>(File.ReadAllText(f.TicketReplicaPath(false)))!;
        change(ticket);
        var json = Spherewright.Plugin.Transport.PluginJson.Serialize(ticket);
        File.WriteAllText(f.TicketReplicaPath(false), json); File.WriteAllText(f.TicketReplicaPath(true), json);
        f.ReopenStore();
    }

    private static void AppendJournalTail(Fixture f, long sequence, long gameTick = 0)
    {
        var journal = Spherewright.Plugin.Transport.PluginJson.Deserialize<GameplayJournalDocument>(File.ReadAllText(f.JournalPath))!;
        journal.Entries.Add(new GameplayJournalEntry { Sequence = sequence, GameTick = gameTick });
        File.WriteAllText(f.JournalPath, Spherewright.Plugin.Transport.PluginJson.Serialize(journal));
    }

    private static void CompleteOpenSubstitute(Fixture f, string actionId, OwnedWorldGameplayJournalCheckpoint checkpoint,
        OwnedWorldResumeTicket? previousTicket = null, long? preparedKnownProgressGameTick = null)
    {
        var guard = f.Sessions.SavedOpenGuard!;
        var world = new object();
        var loader = new SavedOpenLoaderSubstitute();
        using var sub = new NativeLoadCompletionSubscription<SavedOpenLoaderSubstitute>(loader,
            h => loader.Complete += h, h => loader.Complete -= h,
            l => l.Frame == 10 && !l.Enabled,
            (_, completed, error) =>
            {
                loader.NormalPause();
                Assert.True(guard.ObserveLoad(world, completed && error is null, loader.Paused, SavedTick, true, true));
            });
        loader.Finish();
        Assert.Equal(1, loader.PauseCalls);
        Assert.False(guard.Completed);
        f.Sessions.Dispose(); // Source/Journal leases released after continuity confirmation.
        var acceptedLossProof = f.Sessions.SavedOpenAcceptedProgressLossProof;
        var openedSessionId = Guid.NewGuid().ToString("D");
        using var openedPrimary = OwnedSaveRecoveryLease.Open(f.PrimaryPath, Identity, f.Store.Admission);
        using var lastExit = File.Exists(GameSave.SavePath(GameSave.LastExit))
            ? OwnedSaveRecoveryLease.Open(GameSave.SavePath(GameSave.LastExit), Identity, f.Store.Admission) : null;
        var armFailure = string.Empty;
        Assert.True(guard.ConfirmJournal(world, SavedTick, true, () =>
        {
            try
            {
                f.Store.ArmFromOpenedSavedWorld(Identity, openedSessionId, 104, SavedTick, actionId, checkpoint,
                    previousTicket, preparedKnownProgressGameTick,
                    sourceFileFingerprint: acceptedLossProof?.OpenedSourceFileFingerprint ?? openedPrimary.Fingerprint,
                    sourceContentFingerprint: acceptedLossProof?.OpenedSourceContentFingerprint ?? openedPrimary.ContentFingerprint,
                    comparisonGameTick: acceptedLossProof?.LastExitGameTick ?? lastExit?.Prefix.GameTick,
                    comparisonFileFingerprint: acceptedLossProof?.LastExitFileFingerprint ?? lastExit?.Fingerprint ?? string.Empty,
                    acceptedProgressLossProof: acceptedLossProof);
            }
            catch (Exception exception) { armFailure = exception.Message; throw; }
        }), armFailure + "; " + guard.FirstFailure?.Code);
        f.Sessions.Snapshot.OwnedBySpherewright = true;
        f.Sessions.Snapshot.SessionId = openedSessionId;
        f.Sessions.Snapshot.LocalPlanetId = 104;
        f.Sessions.Snapshot.GameTick = SavedTick;
    }

    private sealed class SavedOpenLoaderSubstitute
    {
        internal Action? Complete;
        internal int Frame;
        internal bool Enabled = true;
        internal bool Paused;
        internal int PauseCalls;
        internal void NormalPause() { PauseCalls++; Paused = true; }
        internal void Finish() { Frame = 10; Enabled = false; Complete?.Invoke(); }
    }
}
