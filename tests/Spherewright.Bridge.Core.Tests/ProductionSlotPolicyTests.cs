using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class ProductionSlotPolicyTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CreditsOneProductOrDebitsOneLabInputIncludingFractionalResearch(bool input, bool research)
    {
        var p = Plan(input, research);
        var before = Machine(p, false);
        var after = Machine(p, true);
        var oldStock = Package(p, false);
        var stock = Package(p, true);
        Assert.True(ProductionSlotPolicy.Conserved(p, before, after, oldStock, stock));
        if (research)
        {
            Assert.Equal(17, after.Buffers[0].Count % 3600);
            Assert.Equal(4, after.Buffers[0].Inc % 3600);
        }
        Assert.False(ProductionSlotPolicy.Conserved(p, before, after, oldStock, oldStock));
        Assert.False(ProductionSlotPolicy.Conserved(p, before, before, oldStock, stock));
    }

    [Theory]
    [InlineData("progress")] [InlineData("other")] [InlineData("inc")] [InlineData("units")]
    [InlineData("count")] [InlineData("package")] [InlineData("points")] [InlineData("other-item")]
    [InlineData("recipe")] [InlineData("tick")] [InlineData("topology")] [InlineData("duplicate")]
    public void RejectsAnyUnprovedStateChange(string fault)
    {
        var p = Plan(true, true);
        var before = Machine(p, false);
        var after = Machine(p, true);
        var stock = Package(p, true);
        switch (fault)
        {
            case "progress": after.Progress++; break;
            case "other": after.Buffers[1].Count--; break;
            case "inc": after.Buffers[0].Inc--; break;
            case "units": after.Buffers[0].UnitsPerItem = 1; break;
            case "count": after.Buffers[0].Count--; break;
            case "package": stock[p.ItemId] = (2, 3); break;
            case "points": stock[p.ItemId] = (1, 0); break;
            case "other-item": stock[4] = (2, 4); break;
            case "recipe": after.RecipeId++; break;
            case "tick": after.CapturedAtGameTick++; break;
            case "topology": after.EndpointStateHash += "changed"; break;
            case "duplicate": after.Buffers.Add(after.Buffers[0]); before.Buffers.Add(before.Buffers[0]); break;
        }
        Assert.False(ProductionSlotPolicy.Conserved(p, before, after, Package(p, false), stock));
    }

    [Fact]
    public void LimitsIncludeThePartialMatrixAndRequireFinishedProducts()
    {
        var p = Plan(true, true);
        p.SlotCountBefore = 98 * 3600;
        Assert.True(ProductionSlotPolicy.Valid(p));
        p.SlotCountBefore++;
        Assert.False(ProductionSlotPolicy.Valid(p));
        p = Plan(true, false);
        p.SlotCountBefore = 99;
        Assert.False(ProductionSlotPolicy.Valid(p));
        p = Plan(false, false);
        p.SlotCountBefore = 1;
        Assert.False(ProductionSlotPolicy.Valid(p));
        p.SlotCountBefore = 2;
        p.SlotIncBefore = 1;
        Assert.False(ProductionSlotPolicy.Valid(p));
        p.SlotIncBefore = 0;
        p.Count = 101;
        Assert.False(ProductionSlotPolicy.Valid(p));
    }

    private static ProductionSlotPlan Plan(bool input, bool research) => new()
    {
        EvidenceVersion = 1, EntityId = 7, RecipeId = research ? 0 : 8, TechId = research ? 1001 : 0,
        ItemId = research ? 6001 : 1101, Count = 2, Inc = input ? 4 : 0,
        SlotCountBefore = 17, SlotIncBefore = input ? 4 : 0, UnitsPerItem = research ? 3600 : 1,
        Direction = input ? TransferDirections.PlayerToLabInput : TransferDirections.ProductToPlayer,
    };

    private static FactoryEntitySnapshot Machine(ProductionSlotPlan p, bool after)
    {
        var scale = !after ? 0 : p.Direction == TransferDirections.ProductToPlayer ? -1 : p.UnitsPerItem;
        return new()
        {
            SessionId = "owned", PlanetId = 101, CapturedAtGameTick = 100, ObjectId = 7, RecipeId = p.RecipeId,
            Progress = 42, ProgressRequired = 60, IsWorking = true, EndpointStateHash = "endpoint",
            Buffers = new()
            {
                new() { ItemId = p.ItemId, Role = ProductionSlotPolicy.Role(p.Direction, p.TechId),
                    UnitsPerItem = p.UnitsPerItem, Count = 17 + scale * p.Count, Inc = p.SlotIncBefore + scale * p.Inc },
                new() { ItemId = 1202, Count = 22, Inc = 4, Role = "input" },
            },
        };
    }

    private static Dictionary<int, (int Count, int Inc)> Package(ProductionSlotPlan p, bool after)
    {
        var delta = !after ? 0 : p.Direction == TransferDirections.ProductToPlayer ? 1 : -1;
        return new() { [p.ItemId] = (3 + delta * 2, 7 + delta * p.Inc), [4] = (1, 4) };
    }
}
