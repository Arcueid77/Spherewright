using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class DistributorCourierSupplyPolicyTests
{
    [Theory]
    [InlineData(3, 3, 0, 2, 1, 10, true)]
    [InlineData(7, 12, 0, 2, 1, 10, true)]
    [InlineData(1, 12, 0, 2, 1, 10, false)]
    [InlineData(7, 12, 1, 2, 1, 10, false)]
    [InlineData(1, 2, 0, 9, 2, 10, false)]
    [InlineData(0, 0, 0, 0, 0, 10, false)]
    public void TheRequestedCountMustMatchTheWholeNativeFill(int count, int package, int inc,
        int idle, int working, int capacity, bool allowed)
        => Assert.Equal(allowed, DistributorCourierSupplyPolicy.CountMatchesNativeFill(count, package, inc, idle, working, capacity));

    [Fact]
    public void ATokenRequiresTheExactStackAndBoundNativeBudget()
    {
        var prepared = new PreparedNormalAction
        {
            Prepared = true, CommitAllowedNow = true, ActionKind = NormalActionKinds.Transfer,
            DestinationObjectId = 42, PlanToken = "plan-token",
            DistributorCourierSupply = new()
            {
                EvidenceVersion = 1, EntityId = 42, Count = 2, IdleCouriersBefore = 2, WorkingCouriersBefore = 1,
                CourierCapacity = 10, StackStateHash = "stack-hash", NativeOperation = DistributorCourierSupplyPolicy.NativeOperation,
            },
            ItemBudget = new() { new() { ItemId = 5003, Count = 2, Direction = TransferDirections.PlayerToDistributorCouriers } },
        };
        Assert.True(DistributorCourierSupplyPolicy.HasMatchingEcho(42, 5003, 2, "stack-hash", prepared));
        Assert.False(DistributorCourierSupplyPolicy.HasMatchingEcho(42, 5003, 2, "other-stack", prepared));
        prepared.ItemBudget[0].Count++;
        Assert.False(DistributorCourierSupplyPolicy.HasMatchingEcho(42, 5003, 2, "stack-hash", prepared));
        prepared.ItemBudget[0].Count--;
        prepared.DistributorCourierSupply = null;
        Assert.False(DistributorCourierSupplyPolicy.HasMatchingEcho(42, 5003, 2, "stack-hash", prepared));
    }
}
