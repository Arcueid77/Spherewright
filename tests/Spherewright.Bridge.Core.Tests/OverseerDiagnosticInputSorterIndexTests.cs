using System.Collections;
using System.Collections.Generic;
using Spherewright.Bridge.Core.Diagnostics;
using Xunit;

namespace Spherewright.Bridge.Core.Tests;

public sealed class OverseerDiagnosticInputSorterIndexTests
{
    [Fact]
    public void BuildsOneIndexForOneBoundedPoolPassAndReturnsOnlyTheRequestedProductionRoute()
    {
        var sourceItems = new List<OverseerDiagnosticInputSorterBinding>
        {
            Binding(1, 101, 814),
            Binding(2, 102, 814),
            Binding(3, 103, 9557),
        };
        var source = new SinglePassEnumerable<OverseerDiagnosticInputSorterBinding>(sourceItems);

        Assert.True(OverseerDiagnosticInputSorterIndex.TryCreate(
            source,
            scannedComponentCount: 8,
            maximumComponentScanCount: 131072,
            out var index));

        sourceItems[0] = Binding(8, 108, 814);
        Assert.NotNull(index);
        var turbineFeed = index!.ForProductionEntity(814);
        Assert.Collection(turbineFeed,
            first => Assert.Equal((1, 101), (first.PoolIndex, first.ComponentId)),
            second => Assert.Equal((2, 102), (second.PoolIndex, second.ComponentId)));
        Assert.Single(index.ForProductionEntity(9557));
        Assert.Empty(index.ForProductionEntity(9999));
    }

    [Theory]
    [InlineData(131073, 131072)]
    [InlineData(8, 7)]
    public void RejectsPoolScanBeyondItsBound(int scannedComponentCount, int maximumComponentScanCount)
    {
        Assert.False(OverseerDiagnosticInputSorterIndex.TryCreate(
            new[] { Binding(1, 101, 814) },
            scannedComponentCount,
            maximumComponentScanCount,
            out var index));
        Assert.Null(index);
    }

    [Fact]
    public void RejectsDuplicatePoolSlotsInsteadOfDroppingAnInputSorter()
    {
        var bindings = new[]
        {
            Binding(7, 101, 814),
            Binding(7, 102, 814),
        };

        Assert.False(OverseerDiagnosticInputSorterIndex.TryCreate(bindings, 8, 131072, out var index));
        Assert.Null(index);
    }

    private static OverseerDiagnosticInputSorterBinding Binding(int poolIndex, int componentId, int destinationId) =>
        new OverseerDiagnosticInputSorterBinding(poolIndex, componentId, destinationId);

    private sealed class SinglePassEnumerable<T> : IEnumerable<T>
    {
        private readonly IReadOnlyList<T> _items;
        private bool _enumerated;

        public SinglePassEnumerable(IReadOnlyList<T> items) => _items = items;

        public IEnumerator<T> GetEnumerator()
        {
            if (_enumerated) throw new System.InvalidOperationException("The source was enumerated more than once.");
            _enumerated = true;
            return _items.GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
