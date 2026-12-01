using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

public static class BlueprintSiteTimingPolicy
{
    public static BlueprintSiteTiming Create(long inspectStart, long siteStart, long end, long frequency,
        long startGameTick, long endGameTick, int objectCount)
    {
        if (inspectStart < 0 || siteStart < inspectStart || end < siteStart || frequency <= 0
            || startGameTick < 0 || endGameTick < startGameTick || objectCount < 1
            || objectCount > BlueprintReadLimits.MaximumInspectedObjects)
            throw new ArgumentOutOfRangeException(nameof(siteStart), "Invalid blueprint site timing sample.");
        return new BlueprintSiteTiming
        {
            StartGameTick = startGameTick, EndGameTick = endGameTick, ObjectCount = objectCount,
            SiteAssessmentMilliseconds = (end - siteStart) * (1000d / frequency),
            InspectIncludingDecodeMilliseconds = (end - inspectStart) * (1000d / frequency),
        };
    }
}
