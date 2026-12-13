using Spherewright.Bridge.Core.Progression;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Hosting;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private static int ResearchRemovalIndex(int techId)
    {
        NativeCompatibility.RequireMethod(typeof(GameHistoryData), nameof(GameHistoryData.RemoveTechInQueue),
            false, typeof(void), typeof(int));
        var history = GameMain.history;
        if (history is null || history.TechUnlocked(techId) || LDB.techs.Select(techId) is null)
            return -1;
        return ResearchQueuePolicy.RemovalIndex(history.techQueue, history.currentTech, techId, (id, index) =>
        {
            // VerifyTechQueue checks the original indexes before compacting. No
            // survivor may rely on the removed entry, even as an implicit prerequisite.
            var tech = LDB.techs.Select(id);
            return tech?.PreTechs is not null && tech.PreTechsImplicit is not null
                && !tech.PreTechs.Contains(techId) && !tech.PreTechsImplicit.Contains(techId)
                && history.CheckTechAtQueueIndex(id, index);
        });
    }

    private void ExecuteResearchRemovalOnMainThread(ActionRecord action)
    {
        var request = new LocalPlanetRequest { PlanetId = action.PlanetId };
        var before = _reader.GetProgressionStateOnMainThread(action.SessionId, request).Value;
        var player = _reader.GetPlayerStateOnMainThread(action.SessionId, request).Value;
        var index = ResearchRemovalIndex(action.Plan.TechId);
        if (before is null || player is null || before.SelectionStateHash != action.Plan.ProgressionSelectionStateHash
            || index < 1 || index != action.Plan.ResearchRemovalIndex)
            throw new StartCheckException("research_removal_target", "The approved pending technology or its dependencies changed.");

        GameMain.history.RemoveTechInQueue(index);
        var after = _reader.GetProgressionStateOnMainThread(action.SessionId, request).Value;
        var playerAfter = _reader.GetPlayerStateOnMainThread(action.SessionId, request).Value;
        if (after is null || playerAfter is null)
            throw new StartCheckException("research_removal_readback", "Removal readback unavailable. Retain the original action.");
        action.ResearchQueueReadback = ResearchQueuePolicy.ProveRemoval(
            before, after, player, playerAfter, action.Plan.TechId);
        Complete(action, "Removed one pending technology. Verified the remaining order, head, pause state, progress and materials.");
    }

    private static int[]? TryPrepareResearchPriority(int techId)
    {
        var history = GameMain.history;
        var tech = LDB.techs.Select(techId);
        if (history is null || tech is null || history.TechUnlocked(techId)) return null;
        // Exact prerequisite semantics from native AlterCurrentTech, including implicit
        // prerequisites and the maximum-level requirement. Enqueued alone is insufficient.
        var ready = (tech.PreTechs ?? Array.Empty<int>()).All(id => history.TechUnlocked(id, tech.PreTechsMax))
            && (tech.PreTechsImplicit ?? Array.Empty<int>()).All(id => history.TechUnlocked(id, tech.PreTechsMax));
        try { return ResearchQueuePolicy.Prioritize(history.techQueue, history.currentTech, techId, ready); }
        catch (ArgumentException) { return null; }
    }

    private void ExecuteResearchPriorityOnMainThread(ActionRecord action)
    {
        var history = GameMain.history;
        var before = _reader.GetProgressionStateOnMainThread(action.SessionId,
            new LocalPlanetRequest { PlanetId = action.PlanetId }).Value
            ?? throw new InvalidOperationException("Research priority pre-execution readback unavailable.");
        var order = TryPrepareResearchPriority(action.Plan.TechId);
        if (order is null || !order.SequenceEqual(action.Plan.ResearchQueueOrder!))
            throw new InvalidOperationException("Prepared native research priority is no longer valid.");
        var rawBefore = history.techQueue.ToArray();
        var expectedAfter = order.Select(i => rawBefore[i]).ToArray();
        var progressBefore = ResearchQueuePolicy.ProgressHash(before.Technologies);
        // The business path used by UIResearchQueue when a valid drag ends. No input,
        // direct array writes, dequeue, cancellation, completion or item injection.
        history.SortTechQueue(order);
        var after = _reader.GetProgressionStateOnMainThread(action.SessionId,
            new LocalPlanetRequest { PlanetId = action.PlanetId }).Value
            ?? throw new InvalidOperationException("Research priority readback unavailable; do not replay.");
        var inventoryAfter = CaptureInventory(GameMain.mainPlayer);
        if (!history.techQueue.SequenceEqual(expectedAfter) || history.currentTech != action.Plan.TechId
            || progressBefore != ResearchQueuePolicy.ProgressHash(after.Technologies)
            || action.BeforeInventory.Keys.Concat(inventoryAfter.Keys).Distinct()
                .Any(id => GetCount(action.BeforeInventory, id) != GetCount(inventoryAfter, id)))
            throw new InvalidOperationException("Native research priority queue, progress or item preservation could not be proved.");
        action.ResearchQueueReadback = new ResearchQueueReadback
        {
            CapturedAtGameTick = GameMain.gameTick, BeforeQueue = before.TechQueue.ToList(), AfterQueue = after.TechQueue.ToList(),
            PreviousCurrentTechId = before.CurrentTechId, CurrentTechId = after.CurrentTechId,
            ResearchProgressPreserved = true, InventoryPreserved = true,
        };
        Complete(action, "Native research priority applied: exact reordered queue verified; all research progress and inventory preserved. Research still requires normal materials and time.");
    }
}
