namespace Spherewright.Bridge.Core.Factory;

// Preserve the original ascending, dependency-wave order without rescanning all
// previous results for every object in a long conveyor chain.
internal static class BlueprintDependencyOrder
{
    internal static bool TryOrder(int count, Func<int, IEnumerable<int>> dependencies, out List<int> order)
    {
        order = new List<int>(count);
        var remaining = new int[count];
        var dependents = new List<int>[count];
        for (var i = 0; i < count; i++) dependents[i] = new List<int>();
        for (var i = 0; i < count; i++)
        {
            foreach (var dependency in dependencies(i))
            {
                if (dependency < 0 || dependency >= count || dependency == i) return false;
                remaining[i]++;
                dependents[dependency].Add(i);
            }
        }
        var ready = new SortedSet<int>(Enumerable.Range(0, count).Where(i => remaining[i] == 0));
        while (ready.Count != 0)
        {
            var next = new SortedSet<int>();
            foreach (var index in ready)
            {
                order.Add(index);
                foreach (var dependent in dependents[index])
                    if (--remaining[dependent] == 0) next.Add(dependent);
            }
            ready = next;
        }
        return order.Count == count;
    }
}
