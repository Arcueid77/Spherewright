using Spherewright.Bridge.Core.Factory;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Actions;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class BeltSourceReusePolicyTests
{
    [Theory]
    [InlineData(754,2001,2001,0,0,0,false,0,1,true)]
    [InlineData(754,2002,2002,0,0,0,false,0,0,true)]
    [InlineData(754,2003,2003,0,0,0,false,0,1,true)]
    [InlineData(0,2001,2001,0,0,0,false,0,1,false)]
    [InlineData(-1,2001,2001,0,0,0,false,0,1,false)]
    [InlineData(65537,2001,2001,0,0,0,false,0,1,false)]
    [InlineData(754,2001,2002,0,0,0,false,0,1,false)]
    [InlineData(754,2101,2101,0,0,0,false,0,1,false)]
    [InlineData(754,2001,2001,1,0,0,false,0,1,false)]
    [InlineData(754,2001,2001,0,755,0,false,0,1,false)]
    [InlineData(754,2001,2001,0,0,1,false,0,1,false)]
    [InlineData(754,2001,2001,0,0,0,true,0,1,false)]
    [InlineData(754,2001,2001,0,0,0,false,755,1,false)]
    [InlineData(754,2001,2001,0,0,0,false,0,2,false)]
    public void OnlyFlatSameGradeOpenSourceWithFreeOutput(int id,int oldItem,int newItem,int slot,int destination,
        float tilt,bool closed,int output,int inputs,bool expected) => Assert.Equal(expected,
        BeltSourceReusePolicy.Supports(id,oldItem,newItem,slot,destination,tilt,closed,output,inputs));

    [Fact]
    public void PartitionRetainsEveryNewPointButNotTheZeroCostSource()
    {
        var points = new[] { P(0), P(1), P(2), P(3) };
        Assert.True(BeltSourceReusePolicy.TrySeparateNewPoints(points, P(0), out var newPoints));
        Assert.Equal(3, newPoints.Count);
        Assert.Equal(new[] {1f,2f,3f}, newPoints.Select(p=>p.X));
        points[1].X=99;
        Assert.Equal(1f,newPoints[0].X);
    }
    [Fact]
    public void PartitionIsNotAnOccupancyExemption()
    {
        Assert.True(BeltSourceReusePolicy.TrySeparateNewPoints(new[]{P(0),P(1),P(2)},P(0),out var newPoints));
        Assert.False(BeltBuildOccupancyPolicy.TryValidateNewPath(newPoints,new[]{new BeltBuildObstacle(99,P(1))},out var failure));
        Assert.Equal("belt_path_existing_overlap",failure!.Reason);
    }

    [Fact]
    public void AReusedSourceMustExistExactlyOnceAtItsBoundCentre()
    {
        Assert.True(BeltSourceReusePolicy.HasUniqueSourceCentre(754,P(0),new[]{new BeltBuildObstacle(754,P(0)),new BeltBuildObstacle(755,P(1))}));
        Assert.False(BeltSourceReusePolicy.HasUniqueSourceCentre(754,P(0),new[]{new BeltBuildObstacle(755,P(0))}));
        Assert.False(BeltSourceReusePolicy.HasUniqueSourceCentre(754,P(0),new[]{new BeltBuildObstacle(754,P(1))}));
        Assert.False(BeltSourceReusePolicy.HasUniqueSourceCentre(754,P(0),new[]{new BeltBuildObstacle(754,P(0)),new BeltBuildObstacle(754,P(0))}));
    }
    [Theory]
    [InlineData(755)] [InlineData(-1)]
    public void OldColocatedBeltsAndPrebuildsAreNotLegitimizedByCoverReuse(int other)
    {
        Assert.False(BeltSourceReusePolicy.HasUniqueSourceCentre(754,P(0),new[]{new BeltBuildObstacle(754,P(0)),new BeltBuildObstacle(other,P(.25f))}));
        Assert.True(BeltSourceReusePolicy.HasUniqueSourceCentre(754,P(0),new[]{new BeltBuildObstacle(754,P(0)),new BeltBuildObstacle(other,P(.251f))}));
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(256)] [InlineData(257)]
    public void RejectsInsufficientOrSaturatedPath(int count) => Assert.False(
        BeltSourceReusePolicy.TrySeparateNewPoints(Enumerable.Range(0,count).Select(_=>P(0)).ToArray(),P(0),out _));
    [Fact]
    public void RejectsMismatchedInvalidOrRaisedSourcePath()
    {
        Assert.False(BeltSourceReusePolicy.TrySeparateNewPoints(new[]{P(1),P(2),P(3)},P(0),out _));
        Assert.False(BeltSourceReusePolicy.TrySeparateNewPoints(new[]{P(0),P(float.NaN),P(3)},P(0),out _));
        Assert.False(BeltSourceReusePolicy.TrySeparateNewPoints(new[]{P(0),new Vector3Snapshot{Y=202},P(3)},P(0),out _));
    }
    [Theory]
    [InlineData(754,754,false,true)] [InlineData(754,754,true,false)] [InlineData(754,755,false,false)]
    [InlineData(0,0,false,false)] [InlineData(-1,-1,false,false)]
    public void CoverCannotTurnIntoRemovalOrAnotherIdentity(int expected,int actual,bool remove,bool valid) =>
        Assert.Equal(valid,BeltSourceReusePolicy.IsNonRemovingCover(expected,actual,remove));
    [Theory]
    [InlineData(100)] [InlineData(-100)]
    public void OnlyExactNewPrebuildOrBuiltOutputMayChange(int id)
    {
        var before=Connections(); var after=Connections();
        after[0]=new FactoryConnectionSnapshot{Slot=0,IsOutput=true,OtherObjectId=id,OtherSlot=1};
        Assert.True(BeltSourceReusePolicy.ProvesOnlyOutputChanged(before,after,id));
        after[4].OtherObjectId=99;
        Assert.False(BeltSourceReusePolicy.ProvesOnlyOutputChanged(before,after,id));
    }
    [Fact]
    public void RejectsMissingDuplicateOverwrittenOrWrongDirectionSlots()
    {
        var before=Connections(); var after=Connections();
        after[0]=new FactoryConnectionSnapshot{Slot=0,OtherObjectId=100,OtherSlot=1};
        Assert.False(BeltSourceReusePolicy.ProvesOnlyOutputChanged(before,after,100));
        after[0].IsOutput=true; after[0].OtherSlot=2;
        Assert.False(BeltSourceReusePolicy.ProvesOnlyOutputChanged(before,after,100));
        after[0].OtherSlot=1; before[0].OtherObjectId=101;
        Assert.False(BeltSourceReusePolicy.ProvesOnlyOutputChanged(before,after,100));
        before[0].OtherObjectId=0; after[15].Slot=14;
        Assert.False(BeltSourceReusePolicy.ProvesOnlyOutputChanged(before,after,100));
        Assert.False(BeltSourceReusePolicy.ProvesOnlyOutputChanged(Connections().Take(15).ToArray(),Connections(),100));
    }
    [Theory]
    [InlineData("a","a",true)] [InlineData("a","b",false)] [InlineData("","",false)] [InlineData(null,null,false)]
    public void MissingOrChangedEvidenceCannotProveConservation(string? a,string? b,bool valid) =>
        Assert.Equal(valid,BeltSourceReusePolicy.SameEvidence(a,b));

    private static Vector3Snapshot P(float x) => new(){X=x,Y=200};

    [Fact]
    public void ConfirmedCoverEchoCountsOnlyNewItemsAndRequiresTheRequestedSource()
    {
        var plan=Plan();
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,0));
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,755,0));
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2002,754,0));
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));
    }
    [Theory]
    [InlineData("missing")] [InlineData("mode")] [InlineData("source_mode")] [InlineData("source_id")]
    [InlineData("count")] [InlineData("cost")] [InlineData("path")] [InlineData("null_budget")] [InlineData("preservation")]
    public void MissingOrInconsistentEchoCannotAuthorizeOldDuplicateAnchorPlans(string mutation)
    {
        var plan=Plan();
        switch(mutation)
        {
            case "missing": plan.PlannedBeltPath=null; break;
            case "mode": plan.PlannedBeltPath!.NativeValidationMode="anchor_only_stage0"; break;
            case "source_mode": plan.PlannedBeltPath!.SourceBindingMode="remove_and_replace"; break;
            case "source_id": plan.PlannedBeltPath!.ReusedSourceObjectId=755; break;
            case "preservation": plan.PlannedBeltPath!.SourcePreservationMode=null; break;
            case "count": plan.PlannedBeltPath!.NewObjectCount=3; break;
            case "cost": plan.ItemBudget[0].Count=3; break;
            case "path": plan.PlannedPath=null!; break;
            case "null_budget": plan.ItemBudget=null!; break;
        }
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,0));
    }
    [Fact]
    public void FreeAndNativeDevicePortsDoNotPretendToReuseABelt()
    {
        var p=Plan();p.PlannedBeltPath!.ReusedSourceObjectId=null;p.PlannedBeltPath.SourceBindingMode="native_device_port";
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(p,2001,754,0));
        p.SourceObjectId=null;p.PlannedBeltPath.SourceBindingMode="none";
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(p,2001,0,0));
        p.PlannedBeltPath.ReusedSourceObjectId=754;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(p,2001,0,0));
    }
    [Fact]
    public void TargetCoverRequiresNativeGridExactBindingAndUnchangedNewCost()
    {
        var target=TargetPlan();
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2001,0,755));

        target.PlannedBeltPath!.RoutingMode=BeltPathModes.NativeGeodesic;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2001,0,755));
        target.PlannedBeltPath.RoutingMode=BeltPathModes.NativeGrid;
        target.PlannedBeltPath.ReusedDestinationObjectId=756;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2001,0,755));
        target.PlannedBeltPath.ReusedDestinationObjectId=755;
        target.PlannedBeltPath.DestinationPreservationMode=null;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2001,0,755));
        target.PlannedBeltPath.DestinationPreservationMode=BeltDestinationReusePolicy.PreservationMode;
        target.ItemBudget[0].Count=3;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2001,0,755));
        target.ItemBudget[0].Count=2;
        target.ItemBudget[0].ItemId=2002;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2002,0,755));
    }
    [Fact]
    public void PairedUnpoweredSourceMinerEchoRequiresBothExactPreservedCovers()
    {
        var plan=UnpoweredSourceTargetCoverPlan();
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));

        plan.PlannedBeltPath!.UnpoweredSourceMinerObjectId=null;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));
        plan.PlannedBeltPath.UnpoweredSourceMinerObjectId=756;
        plan.PlannedBeltPath.UnpoweredSourceMinerStateHash=null;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));
    }
    [Fact]
    public void BothNullUnpoweredMinerEchoRemainsCompatibleWithOrdinaryLegacyPlan()
    {
        var plan=Plan();
        Assert.Null(plan.PlannedBeltPath!.UnpoweredSourceMinerObjectId);
        Assert.Null(plan.PlannedBeltPath.UnpoweredSourceMinerStateHash);
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,0));

        var target=TargetPlan();
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(target,2001,0,755));
    }
    [Theory]
    [InlineData("source_free")]
    [InlineData("source_device_port")]
    [InlineData("source_cover_id")]
    [InlineData("source_preservation")]
    [InlineData("destination_free")]
    [InlineData("destination_device_port")]
    [InlineData("destination_cover_id")]
    [InlineData("destination_preservation")]
    public void RejectsUnpoweredMinerEchoWithoutExactSourceAndDestinationCovers(string mutation)
    {
        var plan=UnpoweredSourceTargetCoverPlan();
        switch(mutation)
        {
            case "source_free":
                plan.SourceObjectId=null;
                plan.PlannedBeltPath!.SourceBindingMode="none";
                plan.PlannedBeltPath.ReusedSourceObjectId=null;
                plan.PlannedBeltPath.SourcePreservationMode=null;
                break;
            case "source_device_port":
                plan.PlannedBeltPath!.SourceBindingMode="native_device_port";
                plan.PlannedBeltPath.ReusedSourceObjectId=null;
                plan.PlannedBeltPath.SourcePreservationMode=null;
                break;
            case "source_cover_id": plan.PlannedBeltPath!.ReusedSourceObjectId=753; break;
            case "source_preservation": plan.PlannedBeltPath!.SourcePreservationMode=null; break;
            case "destination_free":
                plan.DestinationObjectId=null;
                plan.PlannedBeltPath!.DestinationBindingMode="none";
                plan.PlannedBeltPath.ReusedDestinationObjectId=null;
                plan.PlannedBeltPath.DestinationPreservationMode=null;
                break;
            case "destination_device_port":
                plan.PlannedBeltPath!.DestinationBindingMode="native_device_port";
                plan.PlannedBeltPath.ReusedDestinationObjectId=null;
                plan.PlannedBeltPath.DestinationPreservationMode=null;
                break;
            case "destination_cover_id": plan.PlannedBeltPath!.ReusedDestinationObjectId=753; break;
            case "destination_preservation": plan.PlannedBeltPath!.DestinationPreservationMode=null; break;
        }

        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));
    }
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(754)]
    [InlineData(755)]
    [InlineData(65537)]
    public void MinerIdentityMustBePositiveBoundedAndDistinctFromBothCovers(int minerObjectId)
    {
        var plan=UnpoweredSourceTargetCoverPlan();
        plan.PlannedBeltPath!.UnpoweredSourceMinerObjectId=minerObjectId;

        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));
    }
    [Theory]
    [InlineData("prefix")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("uppercase")]
    [InlineData("non_hex")]
    public void MinerStateHashMustBeCanonicalSha256Hex(string mutation)
    {
        var plan=UnpoweredSourceTargetCoverPlan();
        var hash="sha256:"+new string('a',64);
        plan.PlannedBeltPath!.UnpoweredSourceMinerStateHash=mutation switch
        {
            "prefix" => "sha-256:"+new string('a',64),
            "short" => "sha256:"+new string('a',63),
            "long" => "sha256:"+new string('a',65),
            "uppercase" => "sha256:"+new string('A',64),
            "non_hex" => "sha256:"+new string('a',63)+"g",
            _ => hash
        };

        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));
    }
    [Fact]
    public void UnpoweredMinerEchoIsSpecificToNormalBeltConstruction()
    {
        var plan=UnpoweredSourceTargetCoverPlan();
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2002,754,755));

        plan.ItemBudget[0].ItemId=2002;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2002,754,755));
    }
    [Fact]
    public void DeviceDestinationRetainsLegacyFreeAndDeviceSourceEchoesOnly()
    {
        var free=DeviceDestinationPlan("native_device_port");
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(free,2001,0,755));
        free.PlannedBeltPath!.DestinationBindingMode="none";
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(free,2001,0,755));
        free.PlannedBeltPath.RoutingMode=BeltPathModes.NativeGeodesic;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(free,2001,0,755));

        var device=DeviceDestinationPlan("native_device_port");
        device.SourceObjectId=754;
        device.PlannedBeltPath!.SourceBindingMode="native_device_port";
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(device,2001,754,755));
        device.PlannedBeltPath.SourceBindingMode="non_removing_belt_cover";
        device.PlannedBeltPath.ReusedSourceObjectId=754;
        device.PlannedBeltPath.SourcePreservationMode=BeltSourceRotationPolicy.PreservationMode;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(device,2001,754,755));
        device.PlannedBeltPath.SourceBindingMode="native_device_port";
        device.PlannedBeltPath.ReusedSourceObjectId=null;
        device.PlannedBeltPath.SourcePreservationMode=null;
        device.PlannedBeltPath.ReusedDestinationObjectId=756;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(device,2001,754,755));
    }
    [Fact]
    public void TargetCoverGeodesicRequiresBothExactNonRemovingCovers()
    {
        var plan=Plan();
        plan.DestinationObjectId=755;
        plan.PlannedBeltPath!.DestinationBindingMode="non_removing_belt_cover";
        plan.PlannedBeltPath.ReusedDestinationObjectId=755;
        plan.PlannedBeltPath.DestinationPreservationMode=BeltDestinationReusePolicy.PreservationMode;
        plan.PlannedBeltPath.RoutingMode=BeltPathModes.NativeGeodesic;
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,754,755));

        plan.PlannedBeltPath.SourceBindingMode="none";
        plan.PlannedBeltPath.ReusedSourceObjectId=null;
        plan.PlannedBeltPath.SourcePreservationMode=null;
        plan.SourceObjectId=null;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan,2001,0,755));
    }
    [Fact]
    public void TargetCoverAllowsOnlyFreeOrCorrectlyPreservedSourceCover()
    {
        var sourceAndTarget=Plan();
        sourceAndTarget.DestinationObjectId=755;
        sourceAndTarget.PlannedBeltPath!.DestinationBindingMode="non_removing_belt_cover";
        sourceAndTarget.PlannedBeltPath.ReusedDestinationObjectId=755;
        sourceAndTarget.PlannedBeltPath.DestinationPreservationMode=BeltDestinationReusePolicy.PreservationMode;
        sourceAndTarget.PlannedBeltPath.RoutingMode=BeltPathModes.NativeGrid;
        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(sourceAndTarget,2001,754,755));

        sourceAndTarget.PlannedBeltPath.SourcePreservationMode=null;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(sourceAndTarget,2001,754,755));
        sourceAndTarget.PlannedBeltPath.SourcePreservationMode=BeltSourceRotationPolicy.PreservationMode;
        sourceAndTarget.PlannedBeltPath.SourceBindingMode="native_device_port";
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(sourceAndTarget,2001,754,755));
        sourceAndTarget.PlannedBeltPath.SourceBindingMode="non_removing_belt_cover";
        sourceAndTarget.DestinationObjectId=754;
        sourceAndTarget.PlannedBeltPath.ReusedDestinationObjectId=754;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(sourceAndTarget,2001,754,754));
    }

    [Fact]
    public void StationDeviceSourceIsAcceptedOnlyWithExactPortEchoAndOpenBeltInputOne()
    {
        var hash = "sha256:" + new string('a', 64);
        var plan = TargetPlan();
        plan.SourceObjectId = 754;
        plan.PlannedBeltPath!.SourceBindingMode = "native_device_port";
        plan.PlannedBeltPath.RoutingMode = BeltPathModes.NativeGrid;
        plan.PlannedBeltPath.SourcePortIndex = 4;
        plan.PlannedBeltPath.SourcePortStateHash = hash;
        plan.PlannedBeltPath.SourcePortPosition = P(10);
        plan.PlannedBeltPath.SourcePortRotation = new QuaternionSnapshot { W = 1 };
        plan.PlannedBeltPath.DestinationPortIndex = 1;

        Assert.True(BeltSourceReusePolicy.ConfirmsPlanEcho(plan, 2001, 754, 755, 4, hash, 1));
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan, 2001, 754, 755, 3, hash, 1));
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan, 2001, 754, 755, 4, hash + "x", 1));
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan, 2001, 754, 755, 4, hash, 0));

        plan.PlannedBeltPath.SourcePortPosition = null;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(plan, 2001, 754, 755, 4, hash, 1));
    }
    [Fact]
    public void StaleTargetModeCannotAuthorizeAFormerSourceOnlyEcho()
    {
        var stale=Plan();
        stale.DestinationObjectId=755;
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(stale,2001,754,755));
        stale.PlannedBeltPath!.DestinationBindingMode="remove_and_replace";
        Assert.False(BeltSourceReusePolicy.ConfirmsPlanEcho(stale,2001,754,755));
    }
    private static PreparedNormalAction Plan() => new()
    {
        Prepared=true,BuildKind="belt",SourceObjectId=754,PlannedPath=new(){P(1),P(2)},
        ItemBudget=new(){new ActionItemBudget{ItemId=2001,Count=2,Direction="construction-consumption"}},
        PlannedBeltPath=new(){NativeValidationMode="full_path_stage1",SourceBindingMode="non_removing_belt_cover",ReusedSourceObjectId=754,NewObjectCount=2,SourcePreservationMode=BeltSourceRotationPolicy.PreservationMode}
    };
    private static PreparedNormalAction TargetPlan() => new()
    {
        Prepared=true,BuildKind="belt",DestinationObjectId=755,PlannedPath=new(){P(1),P(2)},
        ItemBudget=new(){new ActionItemBudget{ItemId=2001,Count=2,Direction="construction-consumption"}},
        PlannedBeltPath=new(){NativeValidationMode="full_path_stage1",SourceBindingMode="none",NewObjectCount=2,
            DestinationBindingMode="non_removing_belt_cover",ReusedDestinationObjectId=755,
            DestinationPreservationMode=BeltDestinationReusePolicy.PreservationMode,RoutingMode=BeltPathModes.NativeGrid}
    };
    private static PreparedNormalAction UnpoweredSourceTargetCoverPlan()
    {
        var plan=Plan();
        plan.DestinationObjectId=755;
        plan.PlannedBeltPath!.DestinationBindingMode="non_removing_belt_cover";
        plan.PlannedBeltPath.ReusedDestinationObjectId=755;
        plan.PlannedBeltPath.DestinationPreservationMode=BeltDestinationReusePolicy.PreservationMode;
        plan.PlannedBeltPath.RoutingMode=BeltPathModes.NativeGrid;
        plan.PlannedBeltPath.UnpoweredSourceMinerObjectId=756;
        plan.PlannedBeltPath.UnpoweredSourceMinerStateHash="sha256:"+new string('a',64);
        return plan;
    }
    private static PreparedNormalAction DeviceDestinationPlan(string destinationMode) => new()
    {
        Prepared=true,BuildKind="belt",DestinationObjectId=755,PlannedPath=new(){P(1),P(2)},
        ItemBudget=new(){new ActionItemBudget{ItemId=2001,Count=2,Direction="construction-consumption"}},
        PlannedBeltPath=new(){NativeValidationMode="full_path_stage1",SourceBindingMode="none",NewObjectCount=2,
            DestinationBindingMode=destinationMode}
    };
    private static List<FactoryConnectionSnapshot> Connections() => Enumerable.Range(0,16)
        .Select(i=>new FactoryConnectionSnapshot{Slot=i}).ToList();
}
