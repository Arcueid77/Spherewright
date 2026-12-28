using System.Reflection;
using UnityEngine;

namespace Spherewright.Plugin.Game;

// DSP 0.10.35.29659 BuildTool_Click.CheckBuildConditions derives the vein search
// center for vein miners and vein collectors from controller.cmd.test.magnitude,
// which native gameplay fills from the live cursor raycast. An isolated inactive
// click tool never runs that raycast. Bind ONLY our unregistered tool to an
// independent inactive command host carrying the prepared surface point; never
// modify player.controller, GameData, or the real player's command.
internal sealed class NativeClickCommandScope : IDisposable
{
    private static readonly MethodInfo ControllerSetter = typeof(BuildTool).GetProperty("controller")?.GetSetMethod(true)
        ?? throw new MissingMethodException("Native build-controller binding is unsupported.");
    private readonly BuildTool _tool;
    private readonly PlayerController _real;
    private readonly CommandState _original;
    private readonly GameObject _host;
    private readonly PlayerController _detached;
    private bool _disposed;

    internal NativeClickCommandScope(BuildTool tool)
    {
        _tool = tool;
        _real = tool.controller;
        if (!ReferenceEquals(tool.player, GameMain.mainPlayer)
            || !ReferenceEquals(_real, GameMain.mainPlayer.controller) || tool.active)
            throw new InvalidOperationException("Only an inactive local player's private build tool can use detached click validation.");
        _original = _real.cmd;
        _host = new GameObject("Spherewright.IsolatedClickPreview");
        try
        {
            _host.hideFlags = HideFlags.HideAndDontSave;
            _host.SetActive(false);
            _detached = _host.AddComponent<PlayerController>();
            _detached.enabled = false;
            _detached.cmd = new CommandState();
            ControllerSetter.Invoke(tool, new object[] { _detached });
            AssertBound();
        }
        catch
        {
            try { ControllerSetter.Invoke(tool, new object[] { _real }); }
            finally { UnityEngine.Object.DestroyImmediate(_host); }
            throw;
        }
    }

    internal void SetSurfacePoint(Vector3 point)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(NativeClickCommandScope));
        AssertBound();
        _detached.cmd.test = point;
    }

    internal void AssertBound()
    {
        if (_disposed || !ReferenceEquals(_tool.controller, _detached)
            || _host.activeInHierarchy || _detached.enabled)
            throw new InvalidOperationException("Detached click validation requires an inactive, disabled command host.");
        AssertPlayerCommandUnchanged();
    }

    internal void AssertPlayerCommandUnchanged()
    {
        if (!ReferenceEquals(GameMain.mainPlayer.controller, _real) || !_real.cmd.Equals(_original))
            throw new InvalidOperationException("Native click validation unexpectedly changed the player's command; do not retry construction.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            // Never restore/overwrite an unexpected player command change.
            AssertPlayerCommandUnchanged();
        }
        finally
        {
            try { ControllerSetter.Invoke(_tool, new object[] { _real }); }
            finally { UnityEngine.Object.DestroyImmediate(_host); }
        }
    }
}
