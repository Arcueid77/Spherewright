using System;

namespace Spherewright.Plugin.Game;

internal static class NativeResourceCursorContext
{
    // The click tool's solid-miner validation uses the normally raycast-filled
    // cursor radius. Bind the candidate only for the synchronous native check
    // and restore the player's original command state even if it throws.
    internal static bool Check<T>(Func<T> read, Action<T> write, T candidate, Func<bool> nativeCheck)
    {
        var original = read();
        try
        {
            write(candidate);
            return nativeCheck();
        }
        finally
        {
            write(original);
        }
    }
}
