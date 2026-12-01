using System.Text;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Protocol;
using Spherewright.Plugin.Transport;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BlueprintInspectionPagingPolicyTests
{
    private static BlueprintInspection BuildFixture()
    {
        var budgets = new List<FoundryInventoryBudget> { new() { ItemId = 2101, RequiredCount = 150, PackageCount = 150 } };
        return new BlueprintInspection
        {
            SessionId = "owned", PlanetId = 104, Revision = 5, BlueprintHash = "native-code-hash",
            Objects = Enumerable.Range(0, 150).Select(i => new BlueprintObjectSnapshot
                { Index = i, ItemId = 2101, BuildingUnlocked = true, RecipeUnlocked = true,
                    Parameters = Enumerable.Repeat(32767, 110).ToArray() }).ToList(),
            ConstructionItems = budgets,
            Site = new BlueprintSiteSnapshot
            {
                AssessmentHash = "native-site-hash", ConstructionItems = budgets,
                Objects = Enumerable.Range(0, 150).Select(i => new BlueprintSiteObject
                    { Index = i, ItemId = 2101, Parameters = Enumerable.Repeat(32767, 110).ToArray() }).ToList(),
                Connections = Enumerable.Range(0, 149).Select(i => new BlueprintPlanConnection { FromIndex = i, ToIndex = i + 1 }).ToList(),
            },
        };
    }

    [Fact]
    public void RowsAndCrossPageEdgesReassembleWithoutChangingWholeSiteApproval()
    {
        var first = BuildFixture();
        Assert.Null(BlueprintInspectionPagingPolicy.Apply(first, new BlueprintProgressPageRequest()));
        Assert.Equal(150, first.Page!.TotalObjects);
        Assert.Equal(100, first.Page.NextOffset);
        Assert.Contains(first.Site!.Connections, edge => edge.FromIndex == 99 && edge.ToIndex == 100);
        Assert.Equal(150, Assert.Single(first.ConstructionItems).RequiredCount);
        Assert.True(Encoding.UTF8.GetByteCount(PluginJson.Serialize(first)) < ProtocolConstants.DefaultMaxFrameBytes - 65536);

        var second = BuildFixture();
        Assert.Null(BlueprintInspectionPagingPolicy.Apply(second, new BlueprintProgressPageRequest
            { Offset = 100, ExpectedStateHash = first.Page.StateHash }));
        Assert.Equal(first.Page.StateHash, second.Page!.StateHash);
        Assert.Null(second.Page.NextOffset);
        Assert.Equal(Enumerable.Range(0, 150), first.Objects.Concat(second.Objects).Select(o => o.Index));
        Assert.Equal(Enumerable.Range(0, 149), first.Site.Connections.Concat(second.Site!.Connections).Select(c => c.FromIndex));
        Assert.Equal("native-site-hash", second.Site.AssessmentHash);
    }

    [Theory]
    [InlineData("site")] [InlineData("unlock")] [InlineData("inventory")] [InlineData("session")]
    public void ChangedInspectionRejectsAnOldContinuation(string change)
    {
        var first = BuildFixture();
        Assert.Null(BlueprintInspectionPagingPolicy.Apply(first, new BlueprintProgressPageRequest()));
        var changed = BuildFixture();
        switch (change)
        {
            case "site": changed.Site!.AssessmentHash = "different-site"; break;
            case "unlock": changed.Objects[0].BuildingUnlocked = false; break;
            case "inventory": changed.ConstructionItems[0].PackageCount--; break;
            case "session": changed.SessionId = "different-session"; break;
        }
        Assert.Equal(BlueprintInspectionPagingPolicy.StalePage, BlueprintInspectionPagingPolicy.Apply(changed,
            new BlueprintProgressPageRequest { Offset = 100, ExpectedStateHash = first.Page!.StateHash }));
        Assert.Equal(150, changed.Objects.Count);
    }
}
