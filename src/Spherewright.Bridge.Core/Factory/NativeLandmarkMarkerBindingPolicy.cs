namespace Spherewright.Bridge.Core.Factory;

/// <summary>Validates a planet-local marker component against its galaxy registration.</summary>
public sealed class NativeLandmarkMarkerBindingResult
{
    public bool Available { get; set; }
    public string? ReasonCode { get; set; }
}

/// <summary>
/// Keeps EntityData.markerId, the planet-local MarkerComponent.id, and the
/// galaxy-wide MarkerComponent.gid as separate Native identities.
/// </summary>
public static class NativeLandmarkMarkerBindingPolicy
{
    public static NativeLandmarkMarkerBindingResult Validate(
        int selectedEntityObjectId,
        int entityMarkerComponentId,
        int localMarkerComponentId,
        int localMarkerEntityObjectId,
        int expectedAstroId,
        int localMarkerAstroId,
        int localMarkerGlobalId,
        int globalMarkerPoolIndex,
        int globalMarkerGlobalId,
        int globalMarkerComponentId,
        int globalMarkerEntityObjectId,
        int globalMarkerAstroId,
        bool isSameNativeMarkerInstance)
    {
        if (selectedEntityObjectId <= 0 || entityMarkerComponentId <= 0)
            return Unavailable("marker_component_id_missing");
        if (localMarkerComponentId != entityMarkerComponentId)
            return Unavailable("marker_local_pool_identity_mismatch");
        if (localMarkerEntityObjectId != selectedEntityObjectId)
            return Unavailable("marker_local_entity_binding_mismatch");
        if (expectedAstroId <= 0 || localMarkerAstroId != expectedAstroId)
            return Unavailable("marker_local_astro_binding_mismatch");
        if (localMarkerGlobalId <= 0 || globalMarkerPoolIndex != localMarkerGlobalId)
            return Unavailable("marker_global_id_mismatch");
        if (globalMarkerGlobalId != localMarkerGlobalId)
            return Unavailable("marker_global_pool_identity_mismatch");
        if (globalMarkerComponentId != localMarkerComponentId)
            return Unavailable("marker_global_component_identity_mismatch");
        if (globalMarkerEntityObjectId != selectedEntityObjectId)
            return Unavailable("marker_global_entity_binding_mismatch");
        if (globalMarkerAstroId != expectedAstroId)
            return Unavailable("marker_global_astro_binding_mismatch");
        if (!isSameNativeMarkerInstance)
            return Unavailable("marker_global_record_mismatch");

        return new NativeLandmarkMarkerBindingResult { Available = true };
    }

    private static NativeLandmarkMarkerBindingResult Unavailable(string reasonCode) => new()
    {
        Available = false,
        ReasonCode = reasonCode,
    };
}
