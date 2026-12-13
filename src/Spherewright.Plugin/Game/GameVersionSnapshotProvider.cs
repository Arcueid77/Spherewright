using System.Globalization;

namespace Spherewright.Plugin.Game;

internal sealed class GameVersionSnapshotProvider
{
    private (int Major, int Minor, int Release, int Build) _last;
    private string _value = "unknown";

    public string CaptureOnMainThread()
    {
        var version = GameConfig.gameVersion;
        return Capture(version.Major, version.Minor, version.Release, version.Build, GameConfig.build);
    }

    // Early Awake may precede native build initialization. Versions.txt can be
    // stale during an update, so it must never grant gameplay access.
    internal string Capture(int major, int minor, int release, int versionBuild, int build)
    {
        if (build > 0 && versionBuild > 0 && build != versionBuild) return "unknown";
        var actual = build > 0 ? build : versionBuild;
        if (actual <= 0 || major < 0 || minor < 0 || release < 0) return "unknown";
        var key = (major, minor, release, actual);
        if (key != _last)
        {
            _last = key;
            _value = string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}.{3}", major, minor, release, actual);
        }
        return _value;
    }
}
