namespace Spherewright.Bridge.Core.Safety;

/// <summary>Applicable only on the synchronous return path of our own Navigate call.</summary>
public static class NavigationStartPolicy
{
    public static bool CanRelease(bool wasIdle, bool sameBinding, bool hasTask, int planetId,
        int targetAstroId, bool exactTarget, bool inputIdle, bool inSpace) =>
        wasIdle && sameBinding && hasTask && planetId > 0 && targetAstroId == planetId
        && exactTarget && inputIdle && !inSpace;
}
