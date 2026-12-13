using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeInteractionGuardTests
{
    [Theory]
    [InlineData("busy")] [InlineData("owner")] [InlineData("task")] [InlineData("planet")]
    [InlineData("astro")] [InlineData("target")] [InlineData("input")] [InlineData("space")]
    public void ReleaseOnlyTheExactNavigationWeJustStarted(string fault)
    {
        Assert.True(NavigationStartPolicy.CanRelease(true, true, true, 101, 101, true, true, false));
        Assert.False(NavigationStartPolicy.CanRelease(fault != "busy", fault != "owner", fault != "task",
            fault == "planet" ? 0 : 101, fault == "astro" ? 102 : 101,
            fault != "target", fault != "input", fault == "space"));
    }

    [Theory]
    [InlineData("connection")] [InlineData("vein")] [InlineData("target")] [InlineData("inc")]
    [InlineData("count")] [InlineData("product")] [InlineData("role")] [InlineData("item")]
    [InlineData("prebuild")] [InlineData("extra")] [InlineData("overflow")]
    public void OnlyAnIsolatedWaterPumpWithExactRecoverableContentsQualifies(string fault)
    {
        var pump = new FactoryEntitySnapshot
        {
            ObjectId = 10, ObjectKind = FactoryObjectKinds.Entity, ComponentKind = "miner", ItemId = 2306,
        };
        Assert.True(WaterPumpDismantlePolicy.CanRecover(pump, 0, 0));
        Assert.False(WaterPumpDismantlePolicy.CanRecover(pump, 0, 10));
        var output = new FactoryBufferSnapshot { Role = "mined-output", Count = 12, ItemId = 1000 };
        pump.Buffers.Add(output);
        Assert.True(WaterPumpDismantlePolicy.CanRecover(pump, 1000, 12));
        switch (fault)
        {
            case "connection": pump.Connections.Add(new()); break;
            case "vein": pump.ResourceNodeIds.Add(1); break;
            case "target": pump.InsertTargetObjectId = 99; break;
            case "inc": output.Inc = 1; break;
            case "count": output.Count--; break;
            case "product": output.ItemId++; break;
            case "role": output.Role = "other"; break;
            case "item": pump.ItemId++; break;
            case "prebuild": pump.ObjectId = -10; break;
            case "extra": pump.Buffers.Add(new()); break;
            case "overflow": output.Count = 1001; break;
        }
        Assert.False(WaterPumpDismantlePolicy.CanRecover(pump, 1000, fault == "overflow" ? 1001 : 12));
    }

    [Fact]
    public void AreaAndWarningFiltersRejectMissingAndUnobservedValues()
    {
        var area = new LocalSearchArea { CenterX = 1, CenterY = 2, Radius = 5 };
        Assert.False(area.IsValid());
        area.CenterZ = 3;
        Assert.True(area.Contains(4, 6, 3));
        Assert.False(area.Contains(4, 6, 3.1f));
        var key = area.FilterKey();
        area.Radius = 5.1f;
        Assert.NotEqual(key, area.FilterKey());
        area.CenterX = float.NaN;
        Assert.False(area.Contains(0, 0, 0));
        Assert.False(new FactoryEntitySnapshot().HasWarning());
        Assert.False(new FactoryEntitySnapshot { WarningSign = 0, UncoveredConsumer = false }.HasWarning());
        Assert.True(new FactoryEntitySnapshot { WarningSign = 5 }.HasWarning());
        Assert.True(new FactoryEntitySnapshot { UncoveredConsumer = true }.HasWarning());
    }
}
