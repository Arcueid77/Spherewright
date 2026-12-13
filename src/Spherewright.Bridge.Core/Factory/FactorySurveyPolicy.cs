using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class FactorySurveyPolicy
{
    // DSP stores six 600-sample windows and a lifetime total per direction.
    public static List<FactoryProductionWindow>? Windows(long tick, long[]? totals)
    {
        if (tick < 0 || totals?.Length != 14) return null;
        var windows = new List<FactoryProductionWindow>(3);
        for (var i = 1; i <= 3; i++)
        {
            if (totals[i] < 0 || totals[i + 7] < 0) return null;
            var step = i == 1 ? 6 : i == 2 ? 60 : 360;
            var duration = step * 600;
            var end = tick - tick % step;
            var observed = end >= duration - 1 ? duration : end + 1;
            windows.Add(new FactoryProductionWindow
            {
                Minutes = duration / 3600, EndGameTick = end, WarmingUp = observed < duration,
                Produced = totals[i], Consumed = totals[i + 7],
                ProducedPerMinute = totals[i] * 3600d / observed,
                ConsumedPerMinute = totals[i + 7] * 3600d / observed,
            });
        }
        return windows;
    }

    // A counter is valid only after visiting a whole location. One invalid
    // slot or budget failure poisons the subtotal, even for an unrelated item.
    public sealed class StockCounter
    {
        public const int Limit = 65536;
        private readonly int _selected;
        private int _visited;
        public long? Total { get; private set; } = 0;

        public StockCounter(int selected) => _selected = selected;

        public bool Add(int itemId, long count)
        {
            if (Total is null || _selected <= 0 || ++_visited > Limit || itemId < 0 || count < 0
                || (count > 0 && itemId == 0) || (itemId == _selected && count > long.MaxValue - Total.Value))
            {
                Total = null;
                return false;
            }
            if (itemId == _selected) Total += count;
            return true;
        }
    }

    public static List<int>? OrderBelts(IEnumerable<(int ObjectId, int Segment)> members)
    {
        var ordered = members.OrderBy(m => m.Segment).ToList();
        if (ordered.Count == 0 || ordered.Any(m => m.ObjectId <= 0 || m.Segment < 0)
            || ordered.Select(m => m.Segment).Distinct().Count() != ordered.Count
            || ordered.Select(m => m.ObjectId).Distinct().Count() != ordered.Count) return null;
        return ordered.Select(m => m.ObjectId).ToList();
    }
}
