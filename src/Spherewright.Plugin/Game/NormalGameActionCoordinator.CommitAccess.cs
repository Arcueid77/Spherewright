using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Bridge.Core.Safety;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private static BridgeError? ValidateCommitCommon(
        SessionState session,
        NormalActionPlanPayload plan,
        CommitNormalActionRequest request)
    {
        if (!session.OwnedBySpherewright
            || !string.Equals(session.SessionId, plan.SessionId, StringComparison.Ordinal)
            || !string.Equals(request.SessionId, plan.SessionId, StringComparison.Ordinal))
        {
            return BridgeError.Create(
                BridgeErrorCodes.StaleSession,
                "The prepared action does not belong to the current owned session.",
                false,
                "Inspect the current session and prepare a fresh action.");
        }

        if (!string.IsNullOrWhiteSpace(plan.OpenedHomeSaveOpenActionId)
            && (!request.UserConfirmedInConversation
                || !string.Equals(request.ConfirmationDigest, plan.OpenedHomeSaveConfirmationDigest, StringComparison.Ordinal)))
            return BridgeError.Create(BridgeErrorCodes.InvalidRequest,
                "The one-shot opened-Home Save requires explicit confirmation of this exact fresh digest.",
                false, "Confirm the returned digest and reuse this plan only once.");

        var pausedSpaceInventory=plan.ActionKind==NormalActionKinds.SupplyMechaWarpers && plan.MechaWarperUiTopUp
            && plan.PlanetId==0 && plan.PausedSpaceInventoryPermit?.Matches(session)==true;
        var pausedSpaceReturn=plan.ActionKind==NormalActionKinds.InterplanetaryFlight
            && plan.StoppedSpaceHomeReturn?.Permit.Matches(session)==true;
        if (request.PlanetId != plan.PlanetId || (!pausedSpaceInventory && !pausedSpaceReturn && plan.ActionKind != NormalActionKinds.CancelVoyagerFlight
            && session.LocalPlanetId != plan.PlanetId))
        {
            return BridgeError.Create(
                BridgeErrorCodes.StaleState,
                "Commit planet, planned planet, and current local planet do not match.",
                false,
                "Return to the planned planet and prepare a fresh action.");
        }

        var commitBlockers = NormalActionKinds.IsSaveLifecycle(plan.ActionKind) && plan.SavePreservation is not null
            ? plan.SavePreservation.RemainingBlockers(session.WriteBlockers) : session.WriteBlockers;
        if(pausedSpaceInventory)commitBlockers=plan.PausedSpaceInventoryPermit!.RemainingBlockers(session);
        if(pausedSpaceReturn)commitBlockers=plan.StoppedSpaceHomeReturn!.Permit.RemainingBlockers(session);
        commitBlockers = CompletedHomeSaveCommitBlockers(session, plan, commitBlockers);
        commitBlockers = VoyagerReturnOnlyRecoveryPolicy.ActionBlockers(commitBlockers, plan.ActionKind,
            plan.VoyagerReturnLeg && plan.VoyagerBudget is not null);
        if (commitBlockers.Count > 0)
        {
            var blocker = commitBlockers[0];
            return BridgeError.Create(
                blocker.Code,
                blocker.Message,
                false,
                "Resolve every current session write blocker, then prepare a fresh action.");
        }

        return null;
    }

    private static IReadOnlyList<WriteBlocker> CompletedHomeSaveCommitBlockers(SessionState session,
        NormalActionPlanPayload plan, IReadOnlyList<WriteBlocker> blockers)
    {
        var openActionId = !string.IsNullOrWhiteSpace(plan.CompletedHomeSaveProofFingerprint)
            ? plan.CompletedHomeSaveOpenActionId : plan.OpenedHomeSaveOpenActionId;
        if (!NormalActionKinds.IsSaveLifecycle(plan.ActionKind)
            || string.IsNullOrWhiteSpace(openActionId)
            || session.WriteQuarantineActionId != openActionId)
            return blockers;

        var exactCode = BridgeErrorCodes.WriteSubsystemQuarantined;
        var exactPrefix = OwnedSavedWorldOpenPolicy.AutomationStoppedCode + ":";
        var filtered = new List<WriteBlocker>(blockers.Count);
        var removed = false;
        foreach (var blocker in blockers)
        {
            if (!removed && blocker.Code == exactCode && blocker.Message.StartsWith(exactPrefix, StringComparison.Ordinal))
            {
                removed = true;
                continue;
            }
            filtered.Add(blocker);
        }
        return filtered;
    }

}
