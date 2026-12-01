using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class BlueprintExportSelectionPolicy
{
    // This is only the bounded explicit-selection shape. Native endpoint,
    // recipe, span, configuration, signature and roundtrip checks still apply.
    public static bool IsValid(IReadOnlyList<BlueprintSelectedEntity>? entities) =>
        entities is { Count: > 0 and <= BlueprintReadLimits.MaximumExportedObjects }
        && entities.All(entity => entity is not null && entity.ObjectId > 0
            && !string.IsNullOrWhiteSpace(entity.ExpectedEndpointStateHash))
        && entities.Select(entity => entity.ObjectId).Distinct().Count() == entities.Count;
}
