using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintExportSelectionPolicyTests
{
    private static List<BlueprintSelectedEntity> Selection(int count) => Enumerable.Range(1, count)
        .Select(id => new BlueprintSelectedEntity { ObjectId = id, ExpectedRecipeId = 3, ExpectedEndpointStateHash = $"endpoint-{id}" })
        .ToList();

    [Theory]
    [InlineData(1, true)]
    [InlineData(64, true)]
    [InlineData(150, true)]
    [InlineData(256, true)]
    [InlineData(0, false)]
    [InlineData(257, false)]
    public void ExplicitSelectionIsBoundedAtTheReaderLimit(int count, bool expected) =>
        Assert.Equal(expected, BlueprintExportSelectionPolicy.IsValid(Selection(count)));

    [Fact]
    public void StillRejectsDuplicateInvalidOrUnboundEntities()
    {
        var items = Selection(150);
        items[149].ObjectId = items[0].ObjectId;
        Assert.False(BlueprintExportSelectionPolicy.IsValid(items));
        items = Selection(150); items[40].ObjectId = 0;
        Assert.False(BlueprintExportSelectionPolicy.IsValid(items));
        items = Selection(150); items[70].ExpectedEndpointStateHash = " ";
        Assert.False(BlueprintExportSelectionPolicy.IsValid(items));
        items = Selection(150); items[80] = null!;
        Assert.False(BlueprintExportSelectionPolicy.IsValid(items));
        Assert.False(BlueprintExportSelectionPolicy.IsValid(null));
    }
}
