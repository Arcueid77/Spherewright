using Spherewright.Bridge.Core.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintExternalConnectionPolicyTests
{
    [Fact]
    public void OnlyFinishedModuleAcceptsAReciprocalBuiltExternalConnection()
    {
        Assert.True(BlueprintExternalConnectionPolicy.MayAccept("completed", 2302, 8068, true, false, true));
        Assert.True(BlueprintExternalConnectionPolicy.MayAccept("completed", 2101, 8068, true, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("running", 2302, 8068, true, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("paused", 2302, 8068, true, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("completed", 2011, 8068, true, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("completed", 2201, 8068, true, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("completed", 2302, -1, false, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("completed", 2302, 8068, false, false, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("completed", 2302, 8068, true, true, true));
        Assert.False(BlueprintExternalConnectionPolicy.MayAccept("completed", 2302, 8068, true, false, false));
    }
}
