using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

/// <summary>Accumulate one item only. Any incomplete calculation invalidates both totals.</summary>
public sealed class FactoryRateCounter
{
    public const int MaxEntities = 65536;
    private readonly int _item;
    private readonly long _tick;
    private double _production, _consumption;
    private bool _invalid;

    public FactoryRateCounter(int item, long tick)
    {
        _item = item;
        _tick = tick;
        _invalid = item <= 0 || tick < 0;
    }

    public void Add(int item, double rate, bool output)
    {
        if (item <= 0 || !(rate >= 0 && rate < double.PositiveInfinity)) _invalid = true;
        if (_item != item || _invalid) return;
        if (output) _production += rate;
        else _consumption += rate;
        if (double.IsInfinity(_production) || double.IsInfinity(_consumption)) _invalid = true;
    }

    public void Recipe(int[] inputs, int[] inputCounts, int[] outputs, int[] outputCounts,
        int speed, int cycle, double acceleration, double yieldFactor)
    {
        if (speed <= 0 || cycle <= 0 || !(acceleration >= 1 && yieldFactor >= 1)
            || (acceleration > 1 && yieldFactor > 1) || inputs is not { Length: > 0 and <= 64 }
            || outputs is not { Length: > 0 and <= 64 } || inputCounts?.Length != inputs.Length
            || outputCounts?.Length != outputs.Length)
        {
            _invalid = true;
            return;
        }
        var cycles = 3600d * speed / cycle * acceleration;
        for (var i = 0; i < inputs.Length; i++) Add(inputs[i], cycles * inputCounts[i], false);
        for (var i = 0; i < outputs.Length; i++) Add(outputs[i], cycles * outputCounts[i] * yieldFactor, true);
    }

    public FactoryRateEstimate Finish(string? unavailable = null)
    {
        if (_invalid) unavailable ??= "invalid_rate_inputs";
        return new FactoryRateEstimate
        {
            ItemId = _item, CapturedAtGameTick = _tick, UnavailableReason = unavailable,
            ProductionPerMinute = unavailable is null ? _production : null,
            ConsumptionPerMinute = unavailable is null ? _consumption : null,
        };
    }
}
