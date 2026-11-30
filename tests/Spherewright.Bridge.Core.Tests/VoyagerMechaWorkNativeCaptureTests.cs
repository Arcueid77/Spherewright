using Spherewright.Plugin.Game;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

[Collection("Owned resume native substitutes")]
public sealed class VoyagerMechaWorkNativeCaptureTests : IDisposable
{
    private readonly TestHistory? _previous = GameMain.history;
    private readonly Player _player = new();
    public VoyagerMechaWorkNativeCaptureTests()
    {
        GameMain.history = new() { currentTech = 42 };
        GameMain.history.techQueue[0] = 42;
        GameMain.history.techStates[42] = 1;
        LDB.items.rows.Clear(); LDB.recipes.rows.Clear(); LDB.techs.rows.Clear();
        LDB.items.rows[6001] = new() { ID = 6001 };
        LDB.recipes.rows[9] = new() { ID = 9 };
        LDB.techs.rows[42] = new() { ID = 42, Items = [6001], ItemPoints = [12], UnlockRecipes = [9] };
        _player.mecha.lab = new() { player = _player, mecha = _player.mecha, gameHistory = GameMain.history };
    }
    public void Dispose()
    {
        GameMain.history = _previous;
        LDB.items.rows.Clear(); LDB.recipes.rows.Clear(); LDB.techs.rows.Clear();
    }

    [Fact]
    public void ProductionCaptureProvesFactoryOnlyResearchAndRechecksNewPackageInputs()
    {
        Assert.True(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).FactoryOnlyResearch);
        _player.package.grids[0] = new() { itemId = 6001, count = 1 };
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
    }

    [Fact]
    public void BindingLossAndFractionalNativePointsBlock()
    {
        _player.mecha.lab!.player = new();
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
        _player.mecha.lab.player = _player;
        _player.mecha.lab.itemPoints.items[6001] = 1;
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
    }

    [Fact]
    public void NativeUnlockFunctionAndAwardMetadataAreNotDiscarded()
    {
        LDB.techs.rows[42].UnlockFunctions = [6]; LDB.techs.rows[42].UnlockValues = [1d];
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
        LDB.techs.rows[42].UnlockFunctions = []; LDB.techs.rows[42].UnlockValues = [];
        LDB.techs.rows[42].AddItems = [6001]; LDB.techs.rows[42].AddItemCounts = [1];
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
    }

    [Fact]
    public void NativeMalformedQueueAndMissingCatalogStayUnknown()
    {
        GameMain.history!.techQueue[0] = 0; GameMain.history.techQueue[1] = 42;
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
        GameMain.history.techQueue[0] = 42; GameMain.history.techQueue[1] = 0;
        LDB.recipes.rows.Clear();
        Assert.False(NormalGameActionCoordinator.CaptureMechaWorkForTest(_player).Proved);
    }

    [Fact]
    public void ProspectiveLatitudeResearchChecksNativeFactsWithoutChangingQueue()
    {
        GameMain.history!.techQueue[0] = 0; GameMain.history.currentTech = 0;
        LDB.techs.rows[42].UnlockFunctions = [26]; LDB.techs.rows[42].UnlockValues = [15d];
        Assert.True(NormalGameActionCoordinator.CaptureProspectiveFactoryResearchForTest(_player, 42).Proved);
        Assert.Equal(0, GameMain.history.techQueue[0]);
        Assert.Equal(0, GameMain.history.currentTech);
        _player.package.grids[0] = new() { itemId = 6001, count = 1 };
        Assert.False(NormalGameActionCoordinator.CaptureProspectiveFactoryResearchForTest(_player, 42).Proved);
        _player.package.grids[0] = new();
        GameMain.history.techQueue[0] = 42; GameMain.history.currentTech = 42;
        Assert.False(NormalGameActionCoordinator.CaptureProspectiveFactoryResearchForTest(_player, 42).Proved);
    }

    [Fact]
    public void ResumingPausedResearchRechecksTheProspectiveMechaBuffer()
    {
        GameMain.history!.currentTech = 0;
        _player.mecha.lab!.itemPoints.items[6001] = 1;
        Assert.True(NormalGameActionCoordinator.CaptureProspectiveResearchPauseForTest(_player, true).Proved);
        Assert.False(NormalGameActionCoordinator.CaptureProspectiveResearchPauseForTest(_player, false).Proved);
        Assert.Equal(0, GameMain.history.currentTech);
        Assert.Equal(42, GameMain.history.techQueue[0]);
    }

    [Fact]
    public void ProspectiveAppendRechecksEveryExistingQueuedTechnology()
    {
        GameMain.history!.techStates[43] = 1;
        LDB.techs.rows[43] = new() { ID = 43, Items = [6001], ItemPoints = [12],
            UnlockRecipes = [], UnlockFunctions = [26], UnlockValues = [15d] };
        Assert.True(NormalGameActionCoordinator.CaptureProspectiveFactoryResearchForTest(_player, 43).Proved);
        Assert.Equal(42, GameMain.history.techQueue[0]);
        Assert.Equal(0, GameMain.history.techQueue[1]);
        LDB.techs.rows[42].UnlockFunctions = [27]; LDB.techs.rows[42].UnlockValues = [1d];
        Assert.False(NormalGameActionCoordinator.CaptureProspectiveFactoryResearchForTest(_player, 43).Proved);
    }
}
