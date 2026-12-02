using Spherewright.Bridge.Core.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class VegetationYieldPolicyTests
{
    [Theory]
    [InlineData(true, 1f, 10, 0, 10)]
    [InlineData(true, 0.6f, 10, 0, 4)]
    [InlineData(true, 0.1f, 10, 0, 0)]
    [InlineData(true, 1.2f, 12, 1, 17)]
    [InlineData(false, 1.2f, 12, 0, 1)]
    [InlineData(false, 1.2f, 12, 1, 0)]
    public void ReportsTheCurrentVegetationYieldForAWinningNativeRoll(
        bool original, float heightScale, int prototypeCount, int yieldIndex, int expected)
        => Assert.Equal(expected, VegetationYieldPolicy.ItemCount(original, heightScale, prototypeCount, yieldIndex));
}
