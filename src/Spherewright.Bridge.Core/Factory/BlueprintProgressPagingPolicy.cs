using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

// Operates only on an isolated read snapshot, never on the durable build.
// Connections are partitioned by their source index so every edge appears once.
public static class BlueprintProgressPagingPolicy
{
    public const int MaximumPageObjects = 100;

    public static BlueprintProgressPageRequest? ForResponse(int objectCount, BlueprintProgressPageRequest? request = null) =>
        request ?? (objectCount > BlueprintReadLimits.MaximumInlineObjects ? new BlueprintProgressPageRequest() : null);

    public static string? Error(BlueprintBuildProgress? snapshot, BlueprintProgressPageRequest? request)
    {
        if (snapshot?.Site?.Objects is null || snapshot.Objects is null || snapshot.Site.Connections is null
            || snapshot.Objects.Count < 1 || snapshot.Objects.Count != snapshot.Site.Objects.Count
            || snapshot.Objects.Where((o, i) => o is null || o.Index != i).Any()
            || snapshot.Site.Objects.Where((o, i) => o is null || o.Index != i).Any()
            || snapshot.Site.Connections.Any(e => e is null || e.FromIndex < 0 || e.FromIndex >= snapshot.Objects.Count
                || e.ToIndex < 0 || e.ToIndex >= snapshot.Objects.Count)
            || !ValidHash(snapshot.StateHash) || !ValidRequest(request) || request!.Offset >= snapshot.Objects.Count)
            return "blueprint_progress_page_invalid";
        return request.ExpectedStateHash is not null && request.ExpectedStateHash != snapshot.StateHash
            ? "blueprint_progress_page_stale" : null;
    }

    internal static bool ValidRequest(BlueprintProgressPageRequest? request) => request is not null
        && request.Offset >= 0 && request.Limit is >= 1 and <= MaximumPageObjects
        && (request.ExpectedStateHash is null ? request.Offset == 0 : ValidHash(request.ExpectedStateHash));

    private static bool ValidHash(string? value) => value is { Length: 71 }
        && value.StartsWith("sha256:", StringComparison.Ordinal)
        && value.Skip(7).All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public static void Apply(BlueprintBuildProgress snapshot, BlueprintProgressPageRequest request)
    {
        var error = Error(snapshot, request);
        if (error is not null) throw new ArgumentException(error);
        var total = snapshot.Objects.Count;
        var count = Math.Min(request.Limit, total - request.Offset);
        var end = request.Offset + count;
        snapshot.Objects = snapshot.Objects.Skip(request.Offset).Take(count).ToList();
        BlueprintSitePagingPolicy.Apply(snapshot.Site!, request.Offset, count, total);
        if (total > BlueprintReadLimits.MaximumInlineObjects)
            snapshot.Blockers = BlueprintSitePagingPolicy.SliceBlockers(snapshot.Blockers, request.Offset, end);
        // The complete optional Foundry plan has its own read surface and may exceed a page.
        snapshot.FoundryPlan = null;
        snapshot.Page = new BlueprintProgressPage { Offset = request.Offset, Count = count, TotalObjects = total,
            NextOffset = end < total ? end : (int?)null };
    }
}
