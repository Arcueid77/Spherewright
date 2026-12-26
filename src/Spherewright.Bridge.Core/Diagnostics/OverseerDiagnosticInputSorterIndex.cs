using System;
using System.Collections.Generic;
using System.Linq;

namespace Spherewright.Bridge.Core.Diagnostics;

/// <summary>One Native inserter-pool slot that may feed a production entity.</summary>
public readonly struct OverseerDiagnosticInputSorterBinding
{
    public OverseerDiagnosticInputSorterBinding(int poolIndex, int componentId, int insertTargetObjectId)
    {
        PoolIndex = poolIndex;
        ComponentId = componentId;
        InsertTargetObjectId = insertTargetObjectId;
    }

    public int PoolIndex { get; }

    public int ComponentId { get; }

    public int InsertTargetObjectId { get; }
}

/// <summary>
/// Immutable lookup over one bounded Native inserter-pool pass. The scan count
/// is the complete pool cursor span, including unused slots, not just matches.
/// </summary>
public sealed class OverseerDiagnosticInputSorterIndex
{
    private static readonly IReadOnlyList<OverseerDiagnosticInputSorterBinding> Empty =
        Array.Empty<OverseerDiagnosticInputSorterBinding>();

    private readonly Dictionary<int, IReadOnlyList<OverseerDiagnosticInputSorterBinding>> _byProductionEntity;

    private OverseerDiagnosticInputSorterIndex(
        Dictionary<int, IReadOnlyList<OverseerDiagnosticInputSorterBinding>> byProductionEntity)
    {
        _byProductionEntity = byProductionEntity;
    }

    public static bool TryCreate(
        IEnumerable<OverseerDiagnosticInputSorterBinding> bindings,
        int scannedComponentCount,
        int maximumComponentScanCount,
        out OverseerDiagnosticInputSorterIndex? index)
    {
        index = null;
        if (bindings is null || scannedComponentCount < 0 || maximumComponentScanCount < 0
            || scannedComponentCount > maximumComponentScanCount)
        {
            return false;
        }

        var grouped = new Dictionary<int, List<OverseerDiagnosticInputSorterBinding>>();
        var poolIndices = new HashSet<int>();
        foreach (var binding in bindings)
        {
            if (binding.PoolIndex <= 0
                || binding.PoolIndex > scannedComponentCount
                || binding.InsertTargetObjectId <= 0
                || !poolIndices.Add(binding.PoolIndex))
            {
                return false;
            }

            if (!grouped.TryGetValue(binding.InsertTargetObjectId, out var rows))
            {
                rows = new List<OverseerDiagnosticInputSorterBinding>();
                grouped.Add(binding.InsertTargetObjectId, rows);
            }

            rows.Add(binding);
        }

        var byProductionEntity = new Dictionary<int, IReadOnlyList<OverseerDiagnosticInputSorterBinding>>();
        foreach (var pair in grouped)
        {
            byProductionEntity.Add(pair.Key, Array.AsReadOnly(pair.Value.ToArray()));
        }

        index = new OverseerDiagnosticInputSorterIndex(byProductionEntity);
        return true;
    }

    public IReadOnlyList<OverseerDiagnosticInputSorterBinding> ForProductionEntity(int entityId) =>
        _byProductionEntity.TryGetValue(entityId, out var rows) ? rows : Empty;
}
