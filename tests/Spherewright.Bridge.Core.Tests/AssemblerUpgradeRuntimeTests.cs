using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class AssemblerUpgradeRuntimeTests
{
    private static readonly int[] Power = { 0, 300, 700 };
    private static readonly double[] Productivity = { 0.0, .125, .2 };
    private static readonly double[] Acceleration = { 0.0, .25, .5 };

    [Fact]
    public void FiveConsecutiveActiveUnproliferatedUpgradesConserveEachDevice()
    {
        var inventory = new Dictionary<int, int> { [2303] = 0, [2304] = 5 };
        for (var i = 1; i <= 5; i++)
        {
            var before = new AssemblerUpgradeRuntime(7500, 7500, 0, true, 110000 + i * 7500, 0);
            var after = new AssemblerUpgradeRuntime(10000, 10000, 0, true, 0, 0);
            ProvesNativeRuntime(before, after, 0, productive: true, forceAcceleration: false);
            var prior = new Dictionary<int, int>(inventory);
            inventory[2303]++;
            inventory[2304]--;
            Assert.True(BuildingUpgradePolicy.ProvesInventory(prior, inventory, 2303, 2304));
        }
        Assert.Equal(5, inventory[2303]);
        Assert.Equal(0, inventory[2304]);
    }

    [Theory]
    [InlineData(0, false, 0, 0, true, false, 10000, 0, false)]
    [InlineData(0, false, 0, 1200, true, false, 10000, 1200, false)]
    [InlineData(600000, false, 0, 0, true, false, 10000, 0, true)]
    [InlineData(117500, true, 700, 15000, true, false, 10000, 20000, true)]
    [InlineData(117500, true, 700, 0, true, true, 15000, 0, true)]
    [InlineData(117500, true, 700, 0, false, false, 15000, 0, true)]
    public void MatchesIdleFullOutputAndBothProliferatorModes(int time, bool replicating, int powerRatio,
        int oldExtraSpeed, bool productive, bool forceAcceleration, int newOverride, int newExtraSpeed, bool newReplicating)
    {
        var before = new AssemblerUpgradeRuntime(7500, 7500, oldExtraSpeed, replicating, time, time > 0 ? 400 : 0);
        var after = new AssemblerUpgradeRuntime(10000, newOverride, newExtraSpeed, newReplicating, 0, 0);
        ProvesNativeRuntime(before, after, powerRatio, productive, forceAcceleration);
    }

    [Theory]
    [InlineData(117500, true, 700, 15000, 0)]
    [InlineData(600000, false, 0, 0, 10)]
    public void NextTicksFinishTheExistingPaidCycleWithoutDebitingAnotherInput(int beforeTime,
        bool beforeReplicating, int powerRatio, int extraSpeed, int fullOutput)
    {
        // Model the .29151 InternalUpdate branches that matter here. A paid cycle
        // skips input acquisition until its product is credited. No new input is available.
        var before = new AssemblerUpgradeRuntime(7500, 7500, extraSpeed, beforeReplicating, beforeTime, 2500);
        Assert.True(Project(before, powerRatio, true, false, out var after));
        Assert.True(after.Replicating);
        Assert.Equal(0, after.ExtraTime);
        var served = new[] { 0 };
        var incServed = new[] { 0 }; // The prior productive cycle already spent its proliferated input.
        var spentAfterUpgrade = 0;
        var products = fullOutput;
        if (fullOutput != 0) products--; // simulate the downstream sorter freeing one output slot
        var time = after.Time;
        var running = after.Replicating;
        for (var tick = 0; tick < 61; tick++)
        {
            if (time >= 600000)
            {
                running = false;
                Assert.True(products <= 9);
                products++;
                time -= 600000;
            }
            if (!running && served[0] == 0) break;
            if (!running) { served[0]--; spentAfterUpgrade++; running = true; }
            time += after.SpeedOverride;
        }
        Assert.Equal(fullOutput == 0 ? 1 : fullOutput, products);
        Assert.Equal(0, spentAfterUpgrade);
        Assert.Equal(0, incServed[0]);
    }

    [Fact]
    public void PaidZeroProgressCycleAndWrongRuntimeFieldsFailClosed()
    {
        Assert.False(Project(new AssemblerUpgradeRuntime(7500, 7500, 0, true, 0, 0), 0, true, false, out _));
        Assert.True(Project(new AssemblerUpgradeRuntime(7500, 11250, 0, true, 117500, 0), 700, true, true, out var expected));
        var check = new UpgradeCheck(UpgradeFailureStages.Runtime);
        expected.Check(check, new AssemblerUpgradeRuntime(10000, 10000, 0, false, 1, 1));
        Assert.Equal(new[] { "speedOverride", "replicating", "time", "extraTime" },
            check.Failure!.Differences.Select(d => d.Field));
    }

    private static bool Project(AssemblerUpgradeRuntime before, int ratio, bool productive, bool forceAcceleration,
        out AssemblerUpgradeRuntime expected) => AssemblerUpgradeRuntime.TryProject(before, 10000, ratio,
            productive, forceAcceleration, Power, Productivity, Acceleration, out expected);

    private static void ProvesNativeRuntime(AssemblerUpgradeRuntime before, AssemblerUpgradeRuntime after, int ratio,
        bool productive, bool forceAcceleration)
    {
        Assert.True(Project(before, ratio, productive, forceAcceleration, out var expected));
        var check = new UpgradeCheck(UpgradeFailureStages.Runtime);
        expected.Check(check, after);
        Assert.Null(check.Failure);
    }
}
