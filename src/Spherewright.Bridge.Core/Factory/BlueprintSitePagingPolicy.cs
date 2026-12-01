using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class BlueprintSitePagingPolicy
{
    internal static void Apply(BlueprintSiteSnapshot site, int offset, int count, int total)
    {
        var end = offset + count;
        bool InPage(int index) => index >= offset && index < end;
        site.Objects = site.Objects.GetRange(offset, count);
        site.Connections = site.Connections.Where(edge => InPage(edge.FromIndex)).ToList();
        if (total <= BlueprintReadLimits.MaximumInlineObjects) return;

        site.Blockers = SliceBlockers(site.Blockers, offset, end);
        if (site.Power is not { } power) return;
        power.UncoveredObjectIndices = power.UncoveredObjectIndices.Where(InPage).ToList();
        power.AmbiguousObjectIndices = power.AmbiguousObjectIndices.Where(InPage).ToList();
        // Keep complete budgets and membership for each component on the page
        // containing its lowest planned index. Aggregate readiness stays whole.
        power.Components = power.Components.Where(component => InPage(Math.Min(
            component.PlannedNodeIndices.DefaultIfEmpty(int.MaxValue).Min(),
            component.PlannedConsumerIndices.DefaultIfEmpty(int.MaxValue).Min()))).ToList();
    }

    internal static List<string> SliceBlockers(IReadOnlyList<string> blockers, int offset, int end)
    {
        var selected = blockers.Where(blocker => !TryGetIndex(blocker, out var index)
            || index >= offset && index < end).ToList();
        if (selected.Count < blockers.Count) selected.Add("additional_object_blockers_on_other_pages");
        return selected;
    }

    public static string SummarizeBlockers(IReadOnlyList<string> blockers, int objectCount) =>
        objectCount <= BlueprintReadLimits.MaximumInlineObjects || blockers.Count <= 8
            ? string.Join(";", blockers)
            : string.Join(";", blockers.Take(8)) + ";read_paged_blockers_for_all_objects";

    private static bool TryGetIndex(string blocker, out int index)
    {
        index = -1;
        var parts = blocker.Split(':');
        var indexField = parts[0] switch
        {
            "blueprint_object_out_of_build_range" or "blueprint_site_occupied" or "native_translation_condition"
                or "object_outcome_unknown" or "completed_object_changed_or_missing" or "pending_object_changed"
                or "pending_result_missing_or_ambiguous" => 1,
            "blueprint_internal_collision" => 2,
            _ => -1,
        };
        return indexField >= 0 && indexField < parts.Length && int.TryParse(parts[indexField], out index);
    }
}
