namespace Spherewright.Bridge.Core.Factory;

// A finished module may be connected to external infrastructure after its
// original edges are proved. Incomplete plans still require exact isolation.
public static class BlueprintExternalConnectionPolicy
{
    public static bool MayAccept(string phase, int blueprintItemId, int otherObjectId,
        bool otherIsBuilt, bool otherBelongsToBlueprint, bool reciprocal)
        => phase == "completed" && (blueprintItemId is >= 2001 and <= 2003 or 2101 or >= 2302 and <= 2305)
           && otherObjectId > 0 && otherIsBuilt && !otherBelongsToBlueprint && reciprocal;
}
