using System.Text.Json;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class FactoryIssueTests
{
    [Theory]
    [InlineData(1, 1, 90, 45)]
    [InlineData(2, 1, 180, 90)]
    [InlineData(1, 1.25, 90, 56.25)]
    public void RecipeRateSeparatesAccelerationFromExtraProduct(double acceleration, double yieldFactor,
        double consumed, double produced)
    {
        var estimate = new FactoryRateCounter(1001, 600);
        estimate.Recipe(new[] { 1001, 1002 }, new[] { 2, 3 }, new[] { 1001, 1101 }, new[] { 1, 4 },
            7500, 600000, acceleration, yieldFactor);
        estimate.Add(1002, 150, true);
        var result = estimate.Finish();
        Assert.Equal(consumed, result.ConsumptionPerMinute);
        Assert.Equal(produced, result.ProductionPerMinute);
        Assert.Null(result.UnavailableReason);
        Assert.Equal(600, result.CapturedAtGameTick);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidDeviceCannotLeaveAPartialRate(double bad)
    {
        var estimate = new FactoryRateCounter(1001, 600);
        estimate.Add(1001, 150, true);
        estimate.Add(1002, bad, false);
        var result = estimate.Finish();
        Assert.NotNull(result.UnavailableReason);
        Assert.Null(result.ConsumptionPerMinute);
        Assert.Null(result.ProductionPerMinute);
    }

    [Fact]
    public void MissingDeviceDataAndEmptyFactoryAreDifferent()
    {
        var counter = new FactoryRateCounter(1001, 100);
        Assert.Equal(0d, counter.Finish().ProductionPerMinute);
        Assert.Null(counter.Finish("entity_limit").ProductionPerMinute);
        counter.Recipe(new[] { 1001 }, Array.Empty<int>(), new[] { 1101 }, new[] { 1 }, 10000, 600000, 1, 1);
        Assert.Null(counter.Finish().ProductionPerMinute);
    }

    [Fact]
    public void CancellationReceiptIdentifiesTheReleasedTaskWithoutReusingTheChallenge()
    {
        var receipt = new ActionResultSnapshot
        {
            NavigationCancellationReadback = new()
            {
                TargetAstroId = 10, Target = new() { Y = 200 }, WasNavigating = true, UsedFlight = true,
                PreviousStage = "flying", NativeTaskCleared = true, CapturedAtGameTick = 700,
            },
        };
        var json = JsonSerializer.Serialize(receipt);
        var copy = JsonSerializer.Deserialize<ActionResultSnapshot>(json)!.NavigationCancellationReadback!;
        Assert.True(copy.NativeTaskCleared);
        Assert.Equal(10, copy.TargetAstroId);
        Assert.Equal(200f, copy.Target.Y);
        Assert.DoesNotContain("CancelChallenge", json);
    }

    [Fact]
    public void StartFailureReportsSiteWithoutExternalMessagesPathsOrStack()
    {
        try { ThrowFromNativeAdapter(); Assert.Fail("Expected an adapter failure."); }
        catch (InvalidOperationException ex)
        {
            var reason = ActionStartDiagnostics.Describe(ex, typeof(FactoryIssueTests));
            Assert.Contains(nameof(ThrowFromNativeAdapter), reason);
            Assert.Contains(nameof(InvalidOperationException), reason);
            Assert.DoesNotContain("private", reason);
            Assert.DoesNotContain(".cs", reason);
            Assert.True(reason.Length < 256);
        }
        Assert.Contains("interface", ActionStartDiagnostics.Reason(new MissingMethodException("private")));
        Assert.Contains("index", ActionStartDiagnostics.Reason(new IndexOutOfRangeException("private")));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void ThrowFromNativeAdapter() => throw new InvalidOperationException("private path or token");

    [Fact]
    public void SelectedStockCountsOnlyTheRequestedItemAcrossSlotsAndNeverUsesUiCache()
    {
        var counter = new FactorySurveyPolicy.StockCounter(1001);
        Assert.True(counter.Add(1001, 13));
        Assert.True(counter.Add(1002, 240));
        Assert.True(counter.Add(0, 0));
        Assert.True(counter.Add(1001, int.MaxValue));
        Assert.Equal(13L + int.MaxValue, counter.Total);
        var payload = new ListFactoryEntitiesResult
        {
            SelectedItemStock = new() { ItemId = 1001, BeltCargo = 13, StationSlots = null, CapturedAtGameTick = 60 },
            SelectedItemRateEstimate = new() { ItemId = 1001, ProductionPerMinute = 150, CapturedAtGameTick = 60 },
            Production = new() { new() { ItemId = 1001, NativeUiCache = new() { Belts = 0 } } },
        };
        var copy = JsonSerializer.Deserialize<ListFactoryEntitiesResult>(JsonSerializer.Serialize(payload))!;
        Assert.Equal(13L, copy.SelectedItemStock!.BeltCargo);
        Assert.Null(copy.SelectedItemStock.StationSlots);
        Assert.Equal(150d, copy.SelectedItemRateEstimate!.ProductionPerMinute);
        Assert.Equal(0f, copy.Production![0].NativeUiCache!.ReferenceProductionPerMinute);
        Assert.Equal(0L, copy.Production![0].NativeUiCache!.Belts);
    }

    [Theory]
    [InlineData(0, 1)] [InlineData(-1, 0)] [InlineData(1002, -1)] [InlineData(1001, long.MaxValue)]
    public void InvalidStockCannotBePresentedAsPartialOrZero(int item, long count)
    {
        var counter = new FactorySurveyPolicy.StockCounter(1001);
        Assert.True(counter.Add(1001, 13));
        Assert.False(counter.Add(item, count));
        Assert.False(counter.Add(1001, 1));
        Assert.Null(counter.Total);
    }

    [Fact]
    public void IncompleteLocationAtSlotBudgetNeverReportsAPartialTotal()
    {
        var counter = new FactorySurveyPolicy.StockCounter(10);
        for (var i = 0; i < FactorySurveyPolicy.StockCounter.Limit; i++)
            Assert.True(counter.Add(10, 1));
        Assert.Equal((long)FactorySurveyPolicy.StockCounter.Limit, counter.Total);
        Assert.False(counter.Add(20, 0));
        Assert.Null(counter.Total);
    }

    [Fact]
    public void WindowsUseMinuteTenMinuteHourAndTheirOwnConsumptionOffsets()
    {
        var totals = new long[] { 9, 12, 120, 720, 7, 2, 777, 8, 5, 50, 300, 17, 12, 999 };
        var windows = FactorySurveyPolicy.Windows(216007, totals)!;
        Assert.Equal(new[] { 1, 10, 60 }, windows.Select(x => x.Minutes));
        Assert.All(windows, row =>
        {
            Assert.Equal(12d, row.ProducedPerMinute);
            Assert.Equal(5d, row.ConsumedPerMinute);
            Assert.False(row.WarmingUp);
        });
        Assert.Equal(216006, windows[0].EndGameTick);
        Assert.Equal(216000, windows[2].EndGameTick);
        Assert.All(FactorySurveyPolicy.Windows(10, totals)!, row => Assert.True(row.WarmingUp));
        Assert.Null(FactorySurveyPolicy.Windows(88, new long[13]));
        totals[10] = -1;
        Assert.Null(FactorySurveyPolicy.Windows(88, totals));
    }

    [Fact]
    public void BeltsFollowPathCellsAndRefuseAmbiguity()
    {
        Assert.Equal(new[] { 42, 3, 16 }, FactorySurveyPolicy.OrderBelts(new[] { (3, 21), (16, 30), (42, 0) }));
        Assert.Null(FactorySurveyPolicy.OrderBelts(new[] { (4, 5), (2, 5) }));
        Assert.Null(FactorySurveyPolicy.OrderBelts(new[] { (4, 5), (4, 10) }));
        Assert.Null(FactorySurveyPolicy.OrderBelts(new[] { (4, -1) }));
    }

    [Theory]
    [InlineData(1, true)] [InlineData(16, true)] [InlineData(0, false)] [InlineData(17, false)]
    public void PreviewIsExclusiveBoundedAndCannotExposeAPlan(int count, bool valid)
    {
        var r = new PrepareBuildRequest { BuildingItemId = 2201, PreferredDistance = 0,
            CandidatePositions = Enumerable.Range(0, count).Select(i => new Vector3Snapshot { X = i, Y = 200 }).ToList() };
        Assert.Equal(valid, PlacementPreviewPolicy.Valid(r));
        var plan = new PreparedNormalAction { PlacementPreview = r.CandidatePositions.Select((p, i) =>
            new PlacementObservation { Index = i, Requested = p, BuildingItemId = 2201 }).ToList() };
        Assert.Equal(valid, PlacementPreviewPolicy.Matches(r, plan));
        plan.PlanToken = "unexpected";
        Assert.False(PlacementPreviewPolicy.Matches(r, plan));
        r.SourceObjectId = 7;
        Assert.False(PlacementPreviewPolicy.Valid(r));
        r.SourceObjectId = null;
        r.CandidatePositions.Add(new() { X = float.NaN });
        Assert.False(PlacementPreviewPolicy.Valid(r));
    }

    [Fact]
    public void CancelNeedsExactOneTimeEchoAndExplicitConsent()
    {
        var r = new PrepareMoveRequest { PlanetId = 10, ArrivalTolerance = 0, Target = new() { X = 200 },
            ExpectedPlayerStateHash = "player", CancelNavigationChallenge = Guid.NewGuid().ToString("N") };
        Assert.False(NavigationCancellationPolicy.Valid(r));
        r.UserConfirmedInConversation = true;
        var plan = new PreparedNormalAction { Prepared = true, ActionKind = NormalActionKinds.Move,
            ExpectedStateHash = "state", PlanToken = "bound", CancelNavigationChallenge = r.CancelNavigationChallenge };
        Assert.True(NavigationCancellationPolicy.Matches(r, plan));
        plan.CancelNavigationChallenge = Guid.NewGuid().ToString("N");
        Assert.False(NavigationCancellationPolicy.Matches(r, plan));
        r.UseNativeNavigation = true;
        Assert.False(NavigationCancellationPolicy.Valid(r));
        r.UseNativeNavigation = false;
        r.Target.Z = float.PositiveInfinity;
        Assert.False(NavigationCancellationPolicy.Valid(r));
    }

    [Theory]
    [InlineData(10, 12, 15, 85, true, true, true)]
    [InlineData(11, 12, 15, 85, true, true, false)]
    [InlineData(10, 11, 15, 85, true, true, false)]
    [InlineData(10, 12, 15, 100, true, true, false)]
    [InlineData(10, 12, 15, 85, false, true, false)]
    [InlineData(10, 12, 15, 85, true, false, false)]
    public void RecycledOrMovingPilesNeverMatchOnPoolIndexAlone(int count, int inc, int elapsed,
        int life, bool samePose, bool eligible, bool valid)
    {
        Assert.Equal(valid, HandTransferPolicy.SamePile(1101, 1101, 10, count, 12, inc, 123, 100, 123 + elapsed, life, samePose, eligible));
    }

    [Theory]
    [InlineData(5, 12, 5, 12)] [InlineData(5, 12, 4, 10)] [InlineData(5, 12, 3, null)]
    [InlineData(6, 5, 2, 2)] [InlineData(2, 22, 2, null)] [InlineData(2, 0, 4, null)]
    public void FluidWithdrawalFollowsNativePairs(int count, int inc, int amount, int? points) =>
        Assert.Equal(points, HandTransferPolicy.WithdrawalInc(count, inc, amount));

    [Fact]
    public void DepositsRefuseMixingAndOverflow()
    {
        Assert.True(HandTransferPolicy.CanDeposit(0, 0, 100, 1000, 5));
        Assert.True(HandTransferPolicy.CanDeposit(1000, 95, 100, 1000, 5));
        Assert.False(HandTransferPolicy.CanDeposit(1001, 95, 100, 1000, 5));
        Assert.False(HandTransferPolicy.CanDeposit(1000, 96, 100, 1000, 5));
    }

    [Theory]
    [InlineData(TransferDirections.PlayerToTank, 1)]
    [InlineData(TransferDirections.TankToPlayer, -1)]
    public void EveryTankLayerAndPackagePointMustBalance(string direction, int sign)
    {
        var a = Stack();
        var b = Stack();
        var p = new HandTransferPlan { Direction = direction, Selector = 2, ItemId = 1000,
            Count = 2, Inc = 1, TargetCountBefore = 85, TargetIncBefore = 4 };
        b.Layers[1].TankFluidCount += sign * 2;
        b.Layers[1].DeviceState!.FluidInc += sign;
        Assert.True(HandTransferPolicy.TankConserved(p, a, b));
        b.Layers[0].TankFluidCount++;
        Assert.False(HandTransferPolicy.TankConserved(p, a, b));
        b.Layers[0].TankFluidCount--;
        b.Layers[1].DeviceState!.FluidInc++;
        Assert.False(HandTransferPolicy.TankConserved(p, a, b));
        var oldBag = new Dictionary<int,(int,int)> { [1000] = (12, 6), [1001] = (2, 0) };
        var bag = new Dictionary<int,(int,int)> { [1000] = (12 - sign * 2, 6 - sign), [1001] = (2, 0) };
        Assert.True(HandTransferPolicy.PackageConserved(p, oldBag, bag));
        bag[1001] = (2, 1);
        Assert.False(HandTransferPolicy.PackageConserved(p, oldBag, bag));
    }

    [Fact]
    public void LargeCompactPageHasNoCommitHashesOrBuffers()
    {
        var rows = Enumerable.Range(1, 10000).Select(i => new FactoryEntitySnapshot
        {
            ObjectId = i, ObjectKind = "entity", ItemId = 2201, Position = new() { X = i % 200 },
            StateHash = new string('a', 64), EndpointStateHash = new string('b', 64),
            ConfigurationStateHash = new string('c', 64), PowerNetworkId = i % 3, WarningSign = i % 10,
        }).ToList();
        var projected = rows.Select(CompactFactoryEntity.From).ToList();
        Assert.Equal(rows.Select(r => r.ObjectId), projected.Select(r => r.ObjectId));
        var small = JsonSerializer.Serialize(projected.Take(100));
        var full = JsonSerializer.Serialize(rows.Take(100));
        Assert.DoesNotContain("Hash", small);
        Assert.DoesNotContain("Buffers", small);
        Assert.True(small.Length * 4 < full.Length);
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
