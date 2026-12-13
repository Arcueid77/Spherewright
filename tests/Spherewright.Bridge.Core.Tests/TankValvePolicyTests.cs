using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class TankValvePolicyTests
{
    [Theory]
    [InlineData(BuildingConfigurationModes.OpenTankInput, true, true)]
    [InlineData(BuildingConfigurationModes.CloseTankInput, true, false)]
    [InlineData(BuildingConfigurationModes.OpenTankOutput, false, true)]
    [InlineData(BuildingConfigurationModes.CloseTankOutput, false, false)]
    public void OnlyTheSelectedNativeSwitchCanChange(string mode, bool input, bool open)
    {
        var before = Stack();
        var after = Stack("after");
        var x = before.Layers[1].DeviceState!;
        var y = after.Layers[1].DeviceState!;
        if (input) { x.InputEnabled = !open; y.InputEnabled = open; }
        else { x.OutputEnabled = !open; y.OutputEnabled = open; }
        Assert.True(TankValvePolicy.CanChange(before, 2, mode, "before"));
        Assert.False(TankValvePolicy.CanChange(before, 2, mode, "old"));
        Assert.False(TankValvePolicy.CanChange(after, 2, mode, "after"));
        var proof = TankValvePolicy.Prove(before, after, 2, mode);
        Assert.NotNull(proof);
        Assert.Equal(open, input ? proof.InputEnabled : proof.OutputEnabled);
        Assert.Equal(3, proof.VerifiedLayers);
        Assert.Equal(85, proof.FluidCount);
        Assert.Equal(4, proof.FluidInc);
    }

    [Theory]
    [InlineData("link")] [InlineData("inc")] [InlineData("neighbor")] [InlineData("second")]
    [InlineData("empty")] [InlineData("capacity")] [InlineData("identity")] [InlineData("topology")]
    [InlineData("tick")] [InlineData("incomplete")] [InlineData("unchanged")] [InlineData("id")]
    public void RejectsMissingOrContradictoryStackEvidence(string fault)
    {
        var before = Stack();
        var after = Stack("after");
        var device = after.Layers[1].DeviceState!;
        device.InputEnabled = true;
        switch (fault)
        {
            case "link": device.PreviousComponentId = 0; break;
            case "inc": after.Layers[0].DeviceState!.FluidInc++; break;
            case "neighbor": after.Layers[2].TankFluidCount--; break;
            case "second": device.OutputEnabled = true; break;
            case "empty": after.Layers[1].TankFluidCount = null; break;
            case "capacity": device.FluidCapacity = 20; break;
            case "identity": device.TankId++; break;
            case "topology": after.Layers[2].EndpointStateHash = "changed"; break;
            case "tick": after.CapturedAtGameTick++; break;
            case "incomplete": after.Complete = false; break;
            case "unchanged": device.InputEnabled = false; break;
            case "id": after.SelectedObjectId = 1; break;
        }
        Assert.Null(TankValvePolicy.Prove(before, after, 2, BuildingConfigurationModes.OpenTankInput));
    }

    private static NativeStackSnapshot Stack(string hash = "before") => new()
    {
        Complete = true, State = "observed", StateHash = hash, CapturedAtGameTick = 4,
        RootObjectId = 1, TopObjectId = 3, SelectedObjectId = 2,
        Layers = Enumerable.Range(1, 3).Select(i => new NativeStackLayerSnapshot
        {
            Family = "tank", ObjectId = i, ItemId = 2106, EndpointStateHash = "endpoint" + i,
            TankFluidCount = 85, DeviceState = new()
            {
                TankId = i + 10, PreviousComponentId = i == 1 ? 0 : i + 9, NextComponentId = i == 3 ? 0 : i + 11,
                InputEnabled = false, OutputEnabled = false, FluidId = 1000, FluidCapacity = 10000, FluidInc = 4,
            },
        }).ToList(),
    };
}
