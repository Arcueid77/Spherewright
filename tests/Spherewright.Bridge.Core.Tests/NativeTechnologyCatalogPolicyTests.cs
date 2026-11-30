using Spherewright.Bridge.Core.Progression;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Progression;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class NativeTechnologyCatalogPolicyTests
{
    [Fact]
    public void CompletePrototypeInventoryKeepsMissingSaveStatesVisible()
    {
        var rows = new NativeTechnologyCatalogEntry?[]
        {
            new() { TechId = 2, Name = "later", HasSaveState = false, IsLabTech = true },
            new() { TechId = 1, Name = "first", HasSaveState = true },
        };
        var catalog = NativeTechnologyCatalogPolicy.Capture(2, rows, nativeIdentitiesVerified: true);
        Assert.True(catalog.CoverageComplete);
        Assert.Equal(new[] { 1, 2 }, catalog.Entries.Select(row => row.TechId));
        Assert.False(catalog.Entries[1].HasSaveState);
        Assert.Empty(catalog.CoverageIssues);
        rows[1]!.Name = "changed later";
        Assert.Equal("first", catalog.Entries[0].Name);
    }

    [Fact]
    public void MissingDuplicateMismatchedOrUnboundPrototypesNeverClaimCoverage()
    {
        var row = new NativeTechnologyCatalogEntry { TechId = 7, Name = "one" };
        Assert.False(NativeTechnologyCatalogPolicy.Capture(2, new NativeTechnologyCatalogEntry?[] { row, null }, true).CoverageComplete);
        Assert.False(NativeTechnologyCatalogPolicy.Capture(2, new[] { row, row }, true).CoverageComplete);
        Assert.False(NativeTechnologyCatalogPolicy.Capture(2, new[] { row }, true).CoverageComplete);
        Assert.False(NativeTechnologyCatalogPolicy.Capture(1, new[] { row }, false).CoverageComplete);
        var tooLarge = NativeTechnologyCatalogPolicy.Capture(NativeTechnologyCatalogPolicy.MaximumPrototypes + 1, null, false);
        Assert.False(tooLarge.CoverageComplete);
        Assert.Empty(tooLarge.Entries);
    }

    [Fact]
    public void ReadOnlyCatalogDoesNotChangeExistingProgressionActionHashes()
    {
        var progression = new ProgressionStateSnapshot { SessionId = "owned", PlanetId = 104 };
        var full = CanonicalStateHash.Progression(progression);
        var selection = CanonicalStateHash.ProgressionSelection(progression);
        progression.NativeTechnologyCatalog = NativeTechnologyCatalogPolicy.Capture(1,
            new[] { new NativeTechnologyCatalogEntry { TechId = 42, HasSaveState = false } }, true);
        Assert.Equal(full, CanonicalStateHash.Progression(progression));
        Assert.Equal(selection, CanonicalStateHash.ProgressionSelection(progression));
    }
}
