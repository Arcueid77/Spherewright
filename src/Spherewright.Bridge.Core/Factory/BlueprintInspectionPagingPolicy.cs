using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class BlueprintInspectionPagingPolicy
{
    public const string InvalidPage = "blueprint_inspection_page_invalid";
    public const string StalePage = "blueprint_inspection_page_stale";
    public static bool ValidRequest(BlueprintProgressPageRequest request) =>
        BlueprintProgressPagingPolicy.ValidRequest(request) && request.Offset < BlueprintReadLimits.MaximumInspectedObjects;

    // Page only the isolated transport reply. Native validation and the
    // assessment hash always cover the entire original graph.
    public static string? Apply(BlueprintInspection inspection, BlueprintProgressPageRequest request)
    {
        var total = inspection.Objects.Count;
        if (!ValidRequest(request) || request.Offset >= total)
            return InvalidPage;

        var stateHash = StateHash(inspection);
        if (request.ExpectedStateHash is not null && request.ExpectedStateHash != stateHash)
            return StalePage;

        var count = Math.Min(request.Limit, total - request.Offset);
        var end = request.Offset + count;
        inspection.Objects = inspection.Objects.GetRange(request.Offset, count);
        if (inspection.Site is { } site)
        {
            site.Objects = site.Objects.GetRange(request.Offset, count);
            site.Connections = site.Connections.Where(edge => edge.FromIndex >= request.Offset && edge.FromIndex < end).ToList();
        }
        inspection.Page = new BlueprintInspectionPage
        {
            Offset = request.Offset, Count = count, TotalObjects = total,
            NextOffset = end < total ? end : (int?)null, StateHash = stateHash,
        };
        return null;
    }

    private static string StateHash(BlueprintInspection inspection)
    {
        var fields = new List<object>
        {
            inspection.SessionId, inspection.PlanetId, inspection.Revision, inspection.BlueprintHash,
            inspection.Site?.AssessmentHash ?? string.Empty,
        };
        foreach (var item in inspection.ConstructionItems)
            fields.Add(CanonicalStateHash.Combine("budget", item.ItemId, item.RequiredCount, item.PackageCount, item.MissingCount));
        foreach (var item in inspection.Objects)
            fields.Add(CanonicalStateHash.Combine("unlock", item.Index, item.BuildingUnlocked, item.RecipeUnlocked));
        return CanonicalStateHash.Combine("blueprint-inspection-page-v1", fields.ToArray());
    }
}
