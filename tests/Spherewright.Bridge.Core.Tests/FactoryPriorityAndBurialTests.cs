using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class FactoryPriorityAndBurialTests
{
    private static NativeStackDeviceState Splitter() => new()
    {
        SplitterId = 8, InputPriority = false, OutputPriority = false,
        InputPrioritySlot = -1, OutputPrioritySlot = -1, OutputFilterItemId = 0,
        PrioritySlotPresets = 0, OutputFilterPreset = 0,
        NativeBeltIds = new() { 501, 502, 503, 504 },
        NativeInputBeltIds = new() { 503, 501, 0, 0 },
        NativeOutputBeltIds = new() { 502, 504, 0, 0 },
    };

    [Theory]
    [InlineData(0, 3, 1001, true)]
    [InlineData(2, 1, 0, true)]
    [InlineData(-1, -1, 0, true)]
    [InlineData(-1, 3, 1001, true)]
    [InlineData(2, -1, 0, true)]
    [InlineData(2, -1, 1001, false)]
    [InlineData(3, 0, 0, false)]
    [InlineData(1, 1, 0, false)]
    [InlineData(0, 4, 0, false)]
    [InlineData(-2, -1, 0, false)]
    [InlineData(0, 1, 65535, false)]
    public void PhysicalPortsAreIndependentOfRotatingOrder(int input, int output, int item, bool valid)
    {
        var device = Splitter();
        Assert.Equal(valid, SplitterPriorityPolicy.CanApply(device, input, output, item));
        device.NativeInputBeltIds!.Reverse(0, 2);
        device.NativeOutputBeltIds!.Reverse(0, 2);
        Assert.Equal(valid, SplitterPriorityPolicy.CanApply(device, input, output, item));
    }

    [Fact]
    public void RejectsPresetsGapsDuplicatesDetachedPortsAndInconsistentPriority()
    {
        var device = Splitter();
        device.PrioritySlotPresets = 1;
        Assert.False(SplitterPriorityPolicy.CanApply(device, 0, 1, 0));
        device.PrioritySlotPresets = 0;
        device.OutputFilterPreset = 1001;
        Assert.False(SplitterPriorityPolicy.CanApply(device, 0, 1, 0));
        device.OutputFilterPreset = 0;
        device.NativeInputBeltIds = new() { 503, 0, 501, 0 };
        Assert.False(SplitterPriorityPolicy.CanApply(device, 0, 1, 0));
        device.NativeInputBeltIds = new() { 503, 503, 0, 0 };
        Assert.False(SplitterPriorityPolicy.CanApply(device, 0, 1, 0));
        device.NativeInputBeltIds = new() { 503, 0, 0, 0 };
        device.NativeBeltIds![0] = 0;
        Assert.False(SplitterPriorityPolicy.CanApply(device, 0, 1, 0));
        Assert.True(SplitterPriorityPolicy.CanApply(device, 2, 1, 0));
        device.OutputPriority = true;
        device.OutputPrioritySlot = 3;
        Assert.False(SplitterPriorityPolicy.CanApply(device, 2, 1, 0));
        device.OutputPrioritySlot = 1;
        Assert.True(SplitterPriorityPolicy.CanApply(device, 2, 1, 0));
    }

    [Fact]
    public void SplitterPlanMustEchoBothPortsAndStack()
    {
        var request = new PrepareConfigureBuildingRequest
        {
            Mode = BuildingConfigurationModes.SplitterPriority, EntityId = 5, PlanetId = 101,
            FilterItemId = 1101, SplitterInputSlot = 0, SplitterOutputSlot = 3, ExpectedFactoryStateHash = "physical",
        };
        var priority = new SplitterPriorityPlan
        {
            EntityId = 5, ComponentId = 8, StackStateHash = "physical", InputSlot = 0, OutputSlot = 3,
            InputBeltObjectId = 41, OutputBeltObjectId = 42, FilterItemId = 1101,
        };
        var prepared = new PreparedNormalAction
        {
            Prepared = true, CommitAllowedNow = true, PlanToken = "once", TargetObjectId = 5,
            ExpectedStateHash = "bound", PlannedSplitterPriority = priority, ActionKind = NormalActionKinds.ConfigureBuilding,
        };
        Assert.True(SplitterPriorityPolicy.Matches(request, prepared));
        priority.OutputBeltObjectId = 41;
        Assert.False(SplitterPriorityPolicy.Matches(request, prepared));
        priority.OutputBeltObjectId = 42;
        priority.OutputSlot = 1;
        Assert.False(SplitterPriorityPolicy.Matches(request, prepared));
        priority.OutputSlot = 3;
        priority.StackStateHash = "old";
        Assert.False(SplitterPriorityPolicy.Matches(request, prepared));
        priority.StackStateHash = "physical";
        prepared.CommitAllowedNow = false;
        Assert.False(SplitterPriorityPolicy.Matches(request, prepared));
        request.SplitterInputSlot = null;
        Assert.False(SplitterPriorityPolicy.ValidRequest(request));
        request.Mode = BuildingConfigurationModes.Production;
        Assert.False(SplitterPriorityPolicy.ValidRequest(request));
    }

    [Fact]
    public void SingleTileBindsExactVeinsAndSeparatesNeighbours()
    {
        var plan = new TerrainFoundationPlan();
        Assert.True(TerrainFoundationPolicy.ValidVeins(plan));
        var ore = new FoundationVein
        {
            NodeId = 7, ProductItemId = 1001, GroupIndex = 2, Amount = 11000, ResourceType = "Iron",
            Position = new() { X = 200 }, ExpectedPosition = new() { X = 150 }, WillBury = true,
        };
        plan.AffectedVeins.Add(ore);
        Assert.False(TerrainFoundationPolicy.ValidVeins(plan));
        plan.BuryVeins = true;
        Assert.True(TerrainFoundationPolicy.ValidVeins(plan));
        plan.AffectedVeins.Add(ore);
        Assert.False(TerrainFoundationPolicy.ValidVeins(plan));
        plan.AffectedVeins.RemoveAt(1);
        ore.WillBury = false;
        Assert.False(TerrainFoundationPolicy.ValidVeins(plan));
        ore.WillBury = true;
        ore.Amount = 0;
        Assert.False(TerrainFoundationPolicy.ValidVeins(plan));
        ore.Amount = 11000;
        ore.ExpectedPosition.Y = float.NaN;
        Assert.False(TerrainFoundationPolicy.ValidVeins(plan));
        const float radius = 0.990946f;
        const float inner = radius - 0.15f + 1f;
        Assert.True(TerrainFoundationPolicy.InsideBurialBrush(inner * inner - .00001f, radius));
        Assert.False(TerrainFoundationPolicy.InsideBurialBrush(inner * inner, radius));
        Assert.False(TerrainFoundationPolicy.InsideBurialBrush(float.NaN, radius));
    }

    [Fact]
    public void BurialRequiresAnExplicitSingleTileRequest()
    {
        var request = new PrepareConfigureBuildingRequest
        {
            TerrainFoundationPosition = new Vector3Snapshot { Y = 200 }, BuryVeins = true,
            Mode = BuildingConfigurationModes.TerrainFoundation, ExpectedFactoryStateHash = "player",
        };
        Assert.Null(TerrainFoundationPolicy.ValidateRequest(request));
        request.SplitterInputSlot = 0;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
        request.SplitterInputSlot = null;
        request.TerrainFoundationPosition = null;
        request.Mode = BuildingConfigurationModes.Production;
        Assert.NotNull(TerrainFoundationPolicy.ValidateRequest(request));
    }

    [Fact]
    public void GroundDropBindsOneGridAndChecksEveryItemAndInc()
    {
        var hand = new HandTransferPlan
        {
            Direction = TransferDirections.PlayerToGround, ItemId = 1001, Count = 2, Inc = 3,
            SourceHash = "player", PackageGrid = 0,
        };
        var prepared = new PreparedNormalAction
        {
            Prepared = true, PlanToken = "once", ExpectedStateHash = "bound",
            ActionKind = NormalActionKinds.Transfer, HandTransfer = hand,
        };
        bool Matches() => HandTransferPolicy.Matches(prepared, hand.Direction, hand.Selector, hand.ItemId, hand.Count, "player");
        Assert.True(Matches());
        var before = new Dictionary<int, (int, int)> { [1001] = (5, 7), [1002] = (2, 0) };
        var after = new Dictionary<int, (int, int)> { [1001] = (3, 4), [1002] = (2, 0) };
        Assert.True(HandTransferPolicy.PackageConserved(hand, before, after));
        after[1001] = (3, 3);
        Assert.False(HandTransferPolicy.PackageConserved(hand, before, after));
        after[1001] = (3, 4);
        after.Remove(1002);
        Assert.False(HandTransferPolicy.PackageConserved(hand, before, after));
        hand.Selector = 9;
        Assert.False(Matches());
        hand.Selector = 0;
        hand.ItemId = 1099;
        Assert.False(Matches());
        hand.ItemId = 1001;
        hand.PackageGrid = null;
        Assert.False(Matches());
        hand.PackageGrid = 1;
        hand.Count = 101;
        Assert.False(Matches());
    }

    [Fact]
    public void UpgradeStagesHaveDistinctPublicReasonsIndependentOfPrivateValues()
    {
        var stages = typeof(UpgradeFailureStages).GetFields().Where(field => field.IsLiteral)
            .Select(field => (string)field.GetRawConstantValue()!).ToList();
        Assert.Equal(stages.Count, stages.Select(UpgradeCheck.DescribeFailure).Distinct().Count());
        Assert.Contains("rejected", UpgradeCheck.DescribeFailure(UpgradeCheck.CheckNativeReturn(false, 3)!.Stage));
        Assert.Contains("uniquely", UpgradeCheck.DescribeFailure(UpgradeCheck.CheckTarget(2, false)!.Stage));
        Assert.DoesNotContain("private", UpgradeCheck.DescribeFailure("private"));
    }

    [Fact]
    public void ReflectionErrorsPreserveTheActualFailureWithoutRawMessages()
    {
        var error = new System.Reflection.TargetInvocationException("private outer",
            new TypeInitializationException("private type", new MissingMethodException("private inner")));
        var message = ActionStartDiagnostics.Describe(error, GetType());
        Assert.Contains("MissingMethodException", message);
        Assert.Contains("required runtime interface", message);
        Assert.DoesNotContain("private", message);
    }
}
