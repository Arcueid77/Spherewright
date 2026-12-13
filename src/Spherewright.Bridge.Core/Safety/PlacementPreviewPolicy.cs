using Spherewright.Contracts.Actions;

namespace Spherewright.Bridge.Core.Safety;

public static class PlacementPreviewPolicy
{
    public static bool Valid(PrepareBuildRequest r) =>
        r.CandidatePositions is { Count: >= 1 and <= 16 } points && r.BuildingItemId > 0
        && r.PreferredDistance == 0 && r.PreferredPosition is null && r.PathEnd is null
        && r.StackOnObjectId is null && r.ExpectedStackStateHash is null
        && r.ResourceNodeId is null && r.ExpectedResourceStateHash is null
        && r.SourceObjectId is null && r.ExpectedSourceStateHash is null
        && r.DestinationObjectId is null && r.ExpectedDestinationStateHash is null
        && r.BeltRoutePreview is null && r.BeltEndpointPreview is null && r.InitialSorterFilterItemId == 0
        && r.BeltStartAltitudeLevel is null && r.BeltEndAltitudeLevel is null
        && r.BeltPathMode == BeltPathModes.NativeGrid && r.PathLength == 6f
        && (r.PreferredYaw is null || Math.Abs(r.PreferredYaw.Value) <= 3600f)
        && points.All(p => p is not null && p.X * p.X + p.Y * p.Y + p.Z * p.Z is >= 1f and <= 1000000f);

    public static bool Matches(PrepareBuildRequest r, PreparedNormalAction? p) =>
        Valid(r) && p is { Prepared: false, CommitAllowedNow: false, PlacementPreview: { } rows }
        && string.IsNullOrEmpty(p.PlanToken) && string.IsNullOrEmpty(p.ExpectedStateHash)
        && rows.Count == r.CandidatePositions!.Count && rows.Select((row, i) =>
            row is not null && row.Index == i && row.BuildingItemId == r.BuildingItemId
            && row.Requested is { } point && point.X == r.CandidatePositions[i].X
            && point.Y == r.CandidatePositions[i].Y && point.Z == r.CandidatePositions[i].Z
            && (!row.Accepted || row.NativeCondition == "Ok")).All(ok => ok);
}
