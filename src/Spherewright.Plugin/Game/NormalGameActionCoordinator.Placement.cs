using Spherewright.Contracts.Actions;
using UnityEngine;

namespace Spherewright.Plugin.Game;

internal sealed partial class NormalGameActionCoordinator
{
    private static GameCallResult<PreparedNormalAction> PreviewPlacements(PlanetFactory factory, Player player,
        ItemProto item, PrepareBuildRequest request)
    {
        var model = request.PreferredModelIndex ?? 0;
        var desc = NativeBuildModel(item, model);
        if (desc is null || desc.isInserter || desc.isBelt || desc.isDispenser
            || desc.isSpraycoster || !BuildUiIsIdle(player))
            return InvalidPlan("Placement preview requires an idle build tool and an ordinary native click-build model.");
        var rows = new List<PlacementObservation>();
        var yaw = Mathf.Repeat(request.PreferredYaw ?? 0f, 360f);
        foreach (var point in request.CandidatePositions!)
        {
            var position = factory.planet.aux.Snap(ToVector(point), onTerrain: true);
            var step = BuildStepPlan.Core(item.ID, position, Maths.SphericalRotation(position, yaw), yaw);
            step.ModelIndex = model;
            var evidence = new FoundryNativePreviewEvidence();
            var ok = TryValidateClickBuild(factory, player, item, step, 0, out var accepted, out var reason, evidence);
            if (ok) position = accepted.Position;
            var row = new PlacementObservation
            {
                Index = rows.Count, BuildingItemId = item.ID, Requested = point,
                Position = new() { X = position.x, Y = position.y, Z = position.z },
                Accepted = ok && evidence.NativeCheckPerformed, NativeCondition = evidence.Condition,
                OccupiedObjectId = evidence.OccupiedObjectId, Rejection = ok ? null : reason,
                CenterPowerNetworkId = CenterCoverage(factory, position), CapturedAtGameTick = GameMain.gameTick,
            };
            if (ok && (desc.oilMiner || desc.minerType is EMinerType.Vein or EMinerType.Oil))
                row.BoundVeinIds = accepted.Parameters.Where(id => id > 0 && id < factory.veinCursor
                    && id < factory.veinPool.Length && factory.veinPool[id].id == id).Distinct().ToList();
            rows.Add(row);
        }
        return GameCallResult<PreparedNormalAction>.Succeeded(new PreparedNormalAction
        {
            PlacementPreview = rows, Prepared = false, CommitAllowedNow = false,
            CompletionCondition = "Read-only, no plan. Network coverage at the center is not a connection guarantee.",
        });
    }

    // Same projection as OnConsumerAdded. No consumer allocation or network mutation.
    private static int? CenterCoverage(PlanetFactory factory, Vector3 position)
    {
        var power = factory.powerSystem;
        if (power?.netPool is null || power.netCursor > power.netPool.Length || position.sqrMagnitude < 1) return null;
        var point = position.normalized * (factory.planet.realRadius + .2f);
        for (var i = 1; i < power.netCursor; i++)
        {
            var net = power.netPool[i];
            if (net is null || net.id == 0) continue;
            if (net.id != i || net.nodes is null) return null;
            foreach (var node in net.nodes)
                if ((point - new Vector3(node.x, node.y, node.z)).sqrMagnitude <= node.coverRadius2) return i;
        }
        return 0;
    }
}
