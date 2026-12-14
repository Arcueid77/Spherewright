using Spherewright.Contracts.Factory;

namespace Spherewright.Contracts.Resources;

public static class ResourceNodeKinds
{
    public const string Vein = "vein";
    public const string VeinGroup = "vein-group";
    public const string Vegetation = "vegetation";
}

public sealed class ListResourceNodesRequest
{
    public bool Compact { get; set; }

    public LocalSearchArea? Area { get; set; }

    public int PlanetId { get; set; }

    public string? Kind { get; set; }

    public string? ResourceType { get; set; }

    public int? ProductItemId { get; set; }

    public int Limit { get; set; } = 50;

    public string? Cursor { get; set; }
}

public sealed class ListResourceNodesResult
{
    public List<CompactResourceNode>? CompactNodes { get; set; }

    public LocalSearchArea? Area { get; set; }

    public string SessionId { get; set; } = string.Empty;

    public int PlanetId { get; set; }

    public long CapturedAtGameTick { get; set; }

    public string SnapshotId { get; set; } = string.Empty;

    public DateTimeOffset SnapshotExpiresAtUtc { get; set; }

    public List<ResourceNodeSnapshot> Nodes { get; set; } = new List<ResourceNodeSnapshot>();

    public string? NextCursor { get; set; }

    public List<VeinGroupSnapshot>? VeinGroups { get; set; }
}

public sealed class InspectResourceNodeRequest
{
    public int PlanetId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public int NodeId { get; set; }
}

public sealed class ResourceNodeSnapshot
{
    public string SessionId { get; set; } = string.Empty;

    public int PlanetId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public int NodeId { get; set; }

    public string ResourceType { get; set; } = string.Empty;

    public int ProtoId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int RemainingAmount { get; set; }

    public int GroupIndex { get; set; }

    public int MinerCount { get; set; }
    public bool? Buried { get; set; }

    public Vector3Snapshot Position { get; set; } = new Vector3Snapshot();

    public float DistanceFromPlayer { get; set; }

    public bool SameLocalPlanet { get; set; }

    public bool WithinPlayerBuildArea { get; set; }

    public List<ResourceYieldSnapshot> Yields { get; set; } = new List<ResourceYieldSnapshot>();

    public long CapturedAtGameTick { get; set; }

    public string StateHash { get; set; } = string.Empty;

    public int StateHashVersion { get; set; } = 1;
}

public sealed class ResourceYieldSnapshot
{
    public int ItemId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Count { get; set; }

    public float Chance { get; set; }
}

public sealed class VeinGroupSnapshot
{
    public int GroupIndex { get; set; }
    public string ResourceType { get; set; } = string.Empty;
    public Vector3Snapshot CenterDirection { get; set; } = new();
    public int VeinCount { get; set; }
    public long RemainingAmount { get; set; }
    public long CapturedAtGameTick { get; set; }
}

public sealed class CompactResourceNode
{
    public int NodeId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public Vector3Snapshot Position { get; set; } = new Vector3Snapshot();
    public int RemainingAmount { get; set; }
    public int GroupIndex { get; set; }
    public int MinerCount { get; set; }
    public bool? Buried { get; set; }
    public float DistanceFromPlayer { get; set; }

    public static CompactResourceNode From(ResourceNodeSnapshot row) => new()
    {
        NodeId = row.NodeId,
        Kind = row.Kind,
        ResourceType = row.ResourceType,
        Position = row.Position,
        RemainingAmount = row.RemainingAmount,
        GroupIndex = row.GroupIndex,
        MinerCount = row.MinerCount,
        Buried = row.Buried,
        DistanceFromPlayer = row.DistanceFromPlayer,
    };
}
