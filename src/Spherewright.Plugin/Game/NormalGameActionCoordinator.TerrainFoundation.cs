using System.Reflection;
using Spherewright.Bridge.Core.Factory;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Sessions;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private const float SingleFoundationBrushRadius = 0.990946f;
    private const int StandardFoundationReformType = 1;
    private static readonly FieldInfo? NativeReformScratch = typeof(PlanetFactory)
        .GetField("tmp_levelChanges", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo? NativeFlattenFoundation = typeof(BuildTool_Reform)
        .GetMethod("DoFlattenExecute", BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(float), typeof(int), typeof(bool) }, null);
    private static readonly MethodInfo? CloneNativePlatform = typeof(object)
        .GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

    // Accept only the two layouts for which the single-tile projection is understood.
    // Game version approval never implies support for a new reform method.
    private static bool KnownFoundationInterface()
    {
        var methods = typeof(PlanetFactory).GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(method => method.Name == "FlattenTerrainReform").ToArray();
        if (methods.Length != 1 || methods[0].ReturnType != typeof(void)
            || NativeFlattenFoundation?.ReturnType != typeof(void)
            || NativeReformScratch?.FieldType != typeof(Dictionary<int, int>)) return false;
        var parameters = methods[0].GetParameters();
        if (parameters.Length is not (5 or 6) || parameters[0].ParameterType != typeof(Vector3)
            || parameters[1].ParameterType != typeof(float) || parameters[2].ParameterType != typeof(int)
            || parameters[3].ParameterType != typeof(bool) || parameters[3].Name != "veinBuried"
            || parameters[parameters.Length - 1].ParameterType != typeof(float)
            || parameters[parameters.Length - 1].DefaultValue is not 3f) return false;
        return parameters.Length == 5 || (parameters[4].ParameterType == typeof(bool) && parameters[4].Name == "keepVeges");
    }

    private GameCallResult<PreparedNormalAction> PrepareTerrainFoundation(
        string sessionId, PrepareConfigureBuildingRequest request, SessionState session)
    {
        var player = _reader.GetPlayerStateOnMainThread(sessionId, new LocalPlanetRequest { PlanetId = request.PlanetId });
        if (!player.Success || player.Value is null)
            return GameCallResult<PreparedNormalAction>.Failed(player.Error!);
        if (request.ExpectedFactoryStateHash != player.Value.StateHash)
            return StalePlan("terrain_foundation_player_changed");
        var playerHash = CanonicalStateHash.PlayerAction(player.Value);
        var binding = CaptureTerrainFoundation(sessionId, request.PlanetId, playerHash, request.TerrainFoundationPosition!, request.BuryVeins, out var blocker);
        if (binding is null)
            return InvalidPlan(blocker);

        var payload = NormalActionPlanPayload.ForTerrainFoundation(binding, playerHash);
        var result = AddPreparedPlan(payload, session, 1, request.BuryVeins
            ? "Place one foundation and bury only the approved veins. Verify terrain, costs and unchanged ore amounts."
            : "One ordinary Native foundation tile and its exact soil-pile exchange. Verify the original same-tick readback.");
        if (result.Success && result.Value is { } prepared)
        {
            prepared.PlannedTerrainFoundation = binding.Plan;
            prepared.ItemBudget.Add(new ActionItemBudget
            {
                ItemId = TerrainFoundationPolicy.FoundationItemId, Count = 1, Name = binding.Item.name,
                Direction = "construction-consumption",
            });
        }
        return result;
    }

    private NativeTerrainFoundationBinding? CaptureTerrainFoundation(string sessionId, int planetId, string playerHash,
        Vector3Snapshot requested, bool buryVeins, out string blocker)
    {
        blocker = "terrain_foundation_unsupported_native_reform_interface";
        if (!KnownFoundationInterface()) return null;
        blocker = "terrain_foundation_native_context_unavailable";
        var world = GameMain.data;
        var player = GameMain.mainPlayer;
        var planet = GameMain.localPlanet;
        var factory = planet?.factory;
        var platform = factory?.platformSystem;
        if (world?.gameDesc is null || world.gameDesc.isCombatMode || world.gameDesc.isSandboxMode
            || GameMain.sandboxToolsEnabled || planet is null || planet.id != planetId || planet.type == EPlanetType.Gas
            || factory is null || !ReferenceEquals(world.localLoadedPlanetFactory, factory)
            || platform is null || planet.data?.heightData is null || planet.aux is null || planet.physics?.nearColliderLogic is null
            || factory.enemySystem is null || NativeReformScratch is null || NativeFlattenFoundation is null
            || CloneNativePlatform is null || platform.maxReformCount <= 0)
            return null;
        if (_flightCheckpoints.VoyagerJourney is { } journey && !IsVoyagerJourneyClosed(journey))
        {
            blocker = "terrain_foundation_requires_closed_journey";
            return null;
        }
        blocker = "terrain_foundation_requires_grounded_idle_player";
        if (player?.package is null || player.controller?.actionBuild is null || !ReferenceEquals(player.planetData, planet)
            || !NativeNavigationGroundedStop(player) || !LocalRawMovementInputIdle() || player.controller.cmd.type == ECommand.Build
            || player.currentOrder is not null || player.orders?.orderCount != 0 || GameMain.data.guideRunning
            || player.inhandItemId != 0 || player.inhandItemCount != 0 || player.inhandItemInc != 0
            || player.mecha.forge?.tasks?.Count != 0 || !player.mecha.constructionModule.allDronesIdle)
            return null;
        blocker = "terrain_foundation_requires_one_unlocked_zero_inc_foundation";
        var item = LDB.items.Select(TerrainFoundationPolicy.FoundationItemId);
        var stock = ProductionResetPackage(player.package);
        if (item is null || !GameMain.history.ItemUnlocked(item.ID) || !stock.TryGetValue(item.ID, out var quantity)
            || quantity.Count < 1 || quantity.Inc != 0)
            return null;

        blocker = "terrain_foundation_target_outside_native_surface_or_build_reach";
        var position = ToVector(requested);
        if (Math.Abs(position.magnitude - planet.realRadius) > 8f)
            return null;
        // An untouched Native platform is all default paint. Build the missing
        // preview arrays on a detached view without allocating a GPU buffer.
        var snapPlatform = platform;
        if (platform.reformData is null || platform.reformState is null)
        {
            snapPlatform = (PlatformSystem)CloneNativePlatform.Invoke(platform, null)!;
            snapPlatform.reformData ??= new byte[platform.maxReformCount];
            if (snapPlatform.reformState is null)
                snapPlatform.InitReformState();
        }
        var points = new Vector3[1];
        var indices = new[] { -1 };
        var count = planet.aux.ReformSnap(position, 0, 1, StandardFoundationReformType, 0,
            points, indices, snapPlatform, out var centre);
        if (Vector3.Distance(player.position, centre) > player.mecha.buildArea)
            return null;
        blocker = "terrain_foundation_tile_already_painted_or_banned";
        var tile = indices[0];
        if (count != 1 || tile < 0 || tile >= platform.maxReformCount || snapPlatform.IsReformBanned(tile)
            || snapPlatform.GetReformType(tile) != 0)
            return null;

        var raw = planet.data;
        var heightIndex = raw.QueryIndex(centre);
        blocker = "terrain_foundation_native_height_unavailable";
        if (heightIndex < 0 || heightIndex >= raw.heightData.Length)
            return null;
        // The ordinary Native flatten path expands its effect by the centre height difference.
        var influence = SingleFoundationBrushRadius
            + (3f + Mathf.Min(9f, Mathf.Abs((raw.heightData[heightIndex] - planet.realRadius * 100f + 20f) * .01f * 2f)));
        blocker = "terrain_foundation_affected_area_occupied";
        if (Vector3.Distance(player.position, centre) <= influence || TerrainFoundationAreaOccupied(factory, centre, influence, buryVeins))
            return null;

        var changes = new Dictionary<int, int>();
        var previousScratch = NativeReformScratch.GetValue(factory);
        var cost = 0;
        var gain = 0;
        try
        {
            NativeReformScratch.SetValue(factory, changes);
            factory.ComputeFlattenTerrainReform(points, centre, SingleFoundationBrushRadius, 1, ref cost, ref gain);
        }
        finally
        {
            NativeReformScratch.SetValue(factory, previousScratch);
        }
        blocker = "terrain_foundation_native_cost_or_soil_pile_unproved";
        if (cost < 0 || gain < 0 || player.sandCount < 0
            || changes.Keys.Any(index => index < 0 || index >= raw.heightData.Length))
            return null;
        var soilCost = cost - gain;
        if (player.sandCount < soilCost || (soilCost < 0 && player.sandCount > long.MaxValue + soilCost))
            return null;

        var veins = new List<FoundationVein>();
        byte[]? expectedTerrain = null;
        if (buryVeins && !TryProjectVeins(factory, centre, influence, changes, veins, out expectedTerrain, out blocker))
            return null;
        var beforePaint = snapPlatform.reformData[tile];
        var patch = string.Join(";", changes.OrderBy(row => row.Key).Select(row =>
            $"{row.Key}:{row.Value}:{raw.heightData[row.Key]}:{raw.GetModLevel(row.Key)}"));
        var bindingHash = CanonicalStateHash.Combine("terrain-foundation-v1", sessionId, planetId, playerHash, tile,
            centre.x, centre.y, centre.z, influence, beforePaint, quantity.Count, player.sandCount, cost, gain, patch,
            buryVeins, Spherewright.Plugin.Transport.PluginJson.Serialize(veins));
        return new NativeTerrainFoundationBinding(world, factory, platform, player, item, centre, points[0], changes, expectedTerrain,
            new TerrainFoundationPlan
            {
                SessionId = sessionId, PlanetId = planetId,
                RequestedPosition = Snapshot(position), SnappedPosition = Snapshot(centre), TileIndex = tile,
                BeforeReformType = snapPlatform.GetReformType(tile), FoundationItemId = item.ID, FoundationCount = 1,
                SoilPileBefore = player.sandCount, SoilPileCost = soilCost, AffectedRadiusMetres = influence,
                BuryVeins = buryVeins, AffectedVeins = veins, BindingHash = bindingHash,
            });
    }

    private static bool TerrainFoundationAreaOccupied(PlanetFactory factory, Vector3 centre, float radius, bool buryVeins)
    {
        var near = factory.planet.physics.nearColliderLogic;
        var ids = new int[1024];
        if (near.GetEntitiesInAreaWhenReformNonAlloc(centre, radius, ref ids) != 0
            || near.GetEntitiesInAreaNonAlloc(centre, radius, ref ids) != 0
            || near.GetVegetablesInAreaNonAlloc(centre, radius, ids) != 0
            || (!buryVeins && near.GetVeinsInAreaNonAlloc(centre, radius, ref ids) != 0)
            || (!buryVeins && near.GetVeinsInOceanInAreaNonAlloc(centre, radius, ref ids) != 0))
            return true;
        var prebuilds = factory.prebuildPool;
        if (prebuilds is null || factory.prebuildCursor < 1 || factory.prebuildCursor > prebuilds.Length)
            return true;
        var squareRadius = radius * radius;
        for (var i = 1; i < factory.prebuildCursor; i++)
            if (prebuilds[i].id == i && ((prebuilds[i].pos - centre).sqrMagnitude <= squareRadius
                || (prebuilds[i].pos2 - centre).sqrMagnitude <= squareRadius))
                return true;
        return false;
    }

    // Reproduce the game's one-tile height calculation on a detached mod map.
    // Querying the old height would choose the wrong veins at the brush edge.
    private static bool TryProjectVeins(PlanetFactory factory, Vector3 centre, float influence,
        Dictionary<int, int> changes, List<FoundationVein> rows, out byte[]? expectedTerrain, out string blocker)
    {
        expectedTerrain = null;
        blocker = "terrain_foundation_native_vein_preview_unavailable";
        var planet = factory.planet;
        var raw = planet.data;
        if (raw.modData is null || raw.modData.Length < (raw.heightData.Length + 1) / 2
            || raw.modData.Length > 4_194_304 || factory.veinPool is null || factory.veinCursor < 1
            || factory.veinCursor > factory.veinPool.Length || CloneNativePlatform is null) return false;
        var near = planet.physics.nearColliderLogic;
        var ids = new int[1024];
        var count = near.GetVeinsInAreaNonAlloc(centre, influence, ref ids);
        blocker = "terrain_foundation_requires_one_to_64_visible_unmined_veins";
        if (count is < 1 or > TerrainFoundationPolicy.MaxVeins || count > ids.Length) return false;

        var preview = (PlanetRawData)CloneNativePlatform.Invoke(raw, null)!;
        expectedTerrain = preview.modData = raw.modData.ToArray();
        var plane = Mathf.RoundToInt((centre.magnitude - 0.2f - planet.realRadius) / 1.3333333f);
        var cutoff = plane * 133 + (short)(planet.realRadius * 100f + 20f) - 60;
        foreach (var change in changes)
        {
            var index = change.Key;
            if (change.Value <= 0 || (planet.levelized && raw.heightData[index] < cutoff)) continue;
            if (planet.levelized && preview.GetModLevel(index) < 3) preview.SetModPlane(index, plane);
            preview.AddModLevel(index, change.Value);
        }

        var seen = new HashSet<int>();
        foreach (var id in ids.Take(count).OrderBy(i => i))
        {
            if (id <= 0 || id >= factory.veinCursor || !seen.Add(id)) return false;
            ref var v = ref factory.veinPool[id];
            if (v.id != id || v.type == EVeinType.None || v.productId <= 0 || v.amount <= 0 || v.groupIndex <= 0
                || !UnminedFoundationVein(v) || v.pos.magnitude <= planet.realRadius - 45f)
                return false;
            var collider = planet.physics.GetColliderData(v.colliderId);
            if (collider.objId != id || collider.objType != EObjectType.Vein) return false;
            var height = preview.QueryModifiedHeight(v.pos) - 0.13f;
            var distance = (v.pos.normalized * height - centre).sqrMagnitude;
            if (!(height > 0f) || !(distance >= 0f) || !TerrainFoundationPolicy.IsFinitePosition(Snapshot(v.pos)))
                return false;
            var bury = TerrainFoundationPolicy.InsideBurialBrush(distance, SingleFoundationBrushRadius);
            var outer = SingleFoundationBrushRadius - 0.15f + 10f;
            var expected = distance > outer * outer ? v.pos
                : v.pos.normalized * (bury ? planet.realRadius - 50f : height);
            if (!TerrainFoundationPolicy.IsFinitePosition(Snapshot(expected))) return false;
            rows.Add(new FoundationVein
            {
                NodeId = id, ProductItemId = v.productId, GroupIndex = v.groupIndex, Amount = v.amount,
                ResourceType = v.type.ToString(), Position = Snapshot(v.pos),
                ExpectedPosition = Snapshot(expected), WillBury = bury,
            });
        }
        blocker = "terrain_foundation_no_vein_inside_burial_brush";
        return rows.Any(row => row.WillBury);
    }

    private static bool UnminedFoundationVein(in VeinData vein) =>
        vein.colliderId > 0 && vein.minerCount == 0 && vein.minerId0 == 0 && vein.minerId1 == 0
        && vein.minerId2 == 0 && vein.minerId3 == 0;

    private static bool VerifyReformedVeins(PlanetFactory factory, TerrainFoundationPlan plan)
    {
        if (!TerrainFoundationPolicy.ValidVeins(plan) || factory.veinPool is null
            || factory.veinCursor > factory.veinPool.Length) return false;
        foreach (var row in plan.AffectedVeins)
        {
            if (row.NodeId >= factory.veinCursor) return false;
            ref var v = ref factory.veinPool[row.NodeId];
            if (v.id != row.NodeId || v.productId != row.ProductItemId || v.type.ToString() != row.ResourceType
                || v.groupIndex != row.GroupIndex || v.amount != row.Amount || !UnminedFoundationVein(v)
                || !((v.pos - ToVector(row.ExpectedPosition)).sqrMagnitude < 0.000001f)
                || (v.pos.magnitude < factory.planet.realRadius - 45f) != row.WillBury) return false;
            var collider = factory.planet.physics.GetColliderData(v.colliderId);
            if (collider.objType != EObjectType.Vein || collider.objId != row.NodeId
                || !TerrainFoundationPolicy.IsFinitePosition(Snapshot(collider.pos))
                || (collider.pos.magnitude < factory.planet.realRadius - 45f) != row.WillBury) return false;
            // The native brush puts the buried collider 0.4 m above the vein.
            // The depth threshold alone would also accept a stale collider several metres away.
            if (row.WillBury && !(Mathf.Abs(collider.pos.magnitude - (factory.planet.realRadius - 50f + 0.4f)) < 0.001f))
                return false;
        }
        return true;
    }

    private BridgeError? RevalidateTerrainFoundation(NormalActionPlanPayload plan) =>
        CaptureCommittedTerrainFoundation(plan, out var error) is null ? error : null;

    private NativeTerrainFoundationBinding? CaptureCommittedTerrainFoundation(NormalActionPlanPayload plan, out BridgeError? error)
    {
        var before = plan.TerrainFoundationBinding;
        var player = _reader.GetPlayerStateOnMainThread(plan.SessionId, new LocalPlanetRequest { PlanetId = plan.PlanetId });
        if (!player.Success || player.Value is null)
        {
            error = player.Error;
            return null;
        }
        var playerHash = CanonicalStateHash.PlayerAction(player.Value);
        error = Stale("terrain_foundation_original_player_or_binding_changed");
        if (before is null || playerHash != plan.PlayerStateHash)
            return null;
        var after = CaptureTerrainFoundation(plan.SessionId, plan.PlanetId, playerHash, before.Plan.RequestedPosition, before.Plan.BuryVeins, out var blocker);
        if (after is null)
        {
            error = Stale(blocker);
            return null;
        }
        if (after.Plan.BindingHash != before.Plan.BindingHash || !ReferenceEquals(after.World, before.World)
            || !ReferenceEquals(after.Factory, before.Factory) || !ReferenceEquals(after.Platform, before.Platform)
            || !ReferenceEquals(after.Player, before.Player) || !ReferenceEquals(after.Package, before.Package))
            return null;
        error = null;
        return after;
    }

    private void ExecuteTerrainFoundation(ActionRecord action)
    {
        var binding = CaptureCommittedTerrainFoundation(action.Plan, out _)
            ?? throw new StartCheckException("terrain_binding", "Terrain or player changed before execution.");
        var plan = binding.Plan;
        var tick = GameMain.gameTick;
        var expected = ProductionResetPackage(binding.Package);
        var beforeCount = expected[plan.FoundationItemId].Count;
        if (beforeCount == 1) expected.Remove(plan.FoundationItemId);
        else expected[plan.FoundationItemId] = (beforeCount - 1, 0);
        var expectedPaint = binding.Platform.reformData?.ToArray() ?? new byte[binding.Platform.maxReformCount];
        expectedPaint[plan.TileIndex] = (byte)(StandardFoundationReformType << 5);
        var tool = new BuildTool_Reform();
        var previousScratch = NativeReformScratch!.GetValue(binding.Factory);
        try
        {
            tool._Init(binding.World);
            tool.SetFactoryReferences();
            if (!ReferenceEquals(tool.factory, binding.Factory) || !ReferenceEquals(tool.player, binding.Player))
                throw new StartCheckException("terrain_foundation", "terrain_foundation_native_tool_binding_lost");
            tool.brushSize = 1;
            tool.brushType = StandardFoundationReformType;
            tool.brushColor = 0;
            tool.buryVeins = plan.BuryVeins;
            tool.handItem = binding.Item;
            tool.cursorPointCount = 1;
            tool.cursorPoints[0] = binding.Point;
            tool.cursorIndices[0] = plan.TileIndex;
            tool.reformCenterPoint = binding.Centre;
            NativeReformScratch.SetValue(binding.Factory, binding.Changes);
            binding.Platform.EnsureReformData();
            NativeFlattenFoundation!.Invoke(tool, new object[] { SingleFoundationBrushRadius, plan.SoilPileCost, false });
        }
        finally
        {
            NativeReformScratch.SetValue(binding.Factory, previousScratch);
            tool._Free();
        }
        var current = ProductionResetPackage(binding.Package);
        if (GameMain.gameTick != tick || !SameNativePackageContents(expected, current) || binding.Player.sandCount != plan.SoilPileBefore - plan.SoilPileCost
            || binding.Platform.reformData is null || !binding.Platform.reformData.SequenceEqual(expectedPaint))
            throw new StartCheckException("terrain_foundation", "terrain_foundation_same_tick_debit_and_tile_readback_unproved");

        if (plan.BuryVeins && (binding.ExpectedTerrain is null
            || !binding.Factory.planet.data.modData.SequenceEqual(binding.ExpectedTerrain)
            || !VerifyReformedVeins(binding.Factory, plan)))
            throw new StartCheckException("terrain_vein_readback", "Native burial, terrain or ore conservation could not be verified.");

        action.TargetItemId = plan.FoundationItemId;
        action.TerrainFoundationReadback = new TerrainFoundationReadback
        {
            SnappedPosition = plan.SnappedPosition, TileIndex = plan.TileIndex, BeforeReformType = plan.BeforeReformType,
            AfterReformType = binding.Platform.GetReformType(plan.TileIndex), FoundationCountBefore = beforeCount,
            FoundationCountAfter = beforeCount - 1, SoilPileBefore = plan.SoilPileBefore, SoilPileAfter = binding.Player.sandCount,
            BuriedVeinIds = plan.AffectedVeins.Where(v => v.WillBury).Select(v => v.NodeId).ToList(),
            VeinAmountsPreserved = plan.BuryVeins ? true : null,
            OtherTilePaintPreserved = true, OtherPackageStockPreserved = true, CapturedAtGameTick = GameMain.gameTick,
        };
        Complete(action, "Native single-tile foundation consumed one owned item with the prepared soil-pile change.");
    }

    private sealed class NativeTerrainFoundationBinding(GameData world, PlanetFactory factory, PlatformSystem platform,
        Player player, ItemProto item, Vector3 centre, Vector3 point, Dictionary<int, int> changes, byte[]? expectedTerrain, TerrainFoundationPlan plan)
    {
        public GameData World { get; } = world;
        public PlanetFactory Factory { get; } = factory;
        public PlatformSystem Platform { get; } = platform;
        public Player Player { get; } = player;
        public StorageComponent Package { get; } = player.package;
        public ItemProto Item { get; } = item;
        public Vector3 Centre { get; } = centre;
        public Vector3 Point { get; } = point;
        public Dictionary<int, int> Changes { get; } = changes;
        public byte[]? ExpectedTerrain { get; } = expectedTerrain;
        public TerrainFoundationPlan Plan { get; } = plan;
    }

    private sealed partial class NormalActionPlanPayload
    {
        public NativeTerrainFoundationBinding? TerrainFoundationBinding { get; private set; }

        public static NormalActionPlanPayload ForTerrainFoundation(NativeTerrainFoundationBinding binding, string playerHash) => new()
        {
            ActionKind = NormalActionKinds.ConfigureBuilding, ConfigureMode = BuildingConfigurationModes.TerrainFoundation,
            SessionId = binding.Plan.SessionId, PlanetId = binding.Plan.PlanetId, PlayerStateHash = playerHash,
            FactoryStateHash = binding.Plan.BindingHash, ExpectedStateHash = binding.Plan.BindingHash,
            TerrainFoundationBinding = binding,
        };
    }

    private sealed partial class ActionRecord
    {
        public TerrainFoundationReadback? TerrainFoundationReadback { get; set; }
    }
}
