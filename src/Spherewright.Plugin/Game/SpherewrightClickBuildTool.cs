namespace Spherewright.Plugin.Game;

internal sealed class SpherewrightClickBuildTool : BuildTool_Click
{
    private NativeClickCommandScope? _clickCommandScope;

    // Current DSP vein-mine validation reads the live cursor point from
    // controller.cmd.test; supply the prepared surface point through a detached
    // command host only for vein miners/collectors so other buildings are unchanged.
    public new bool CheckBuildConditions()
    {
        if (buildPreviews.Count > 0 && buildPreviews[0].desc?.veinMiner == true)
        {
            _clickCommandScope ??= new NativeClickCommandScope(this);
            _clickCommandScope.SetSurfacePoint(buildPreviews[0].lpos);
        }
        else if (_clickCommandScope is not null)
        {
            _clickCommandScope.Dispose();
            _clickCommandScope = null;
        }

        return base.CheckBuildConditions();
    }

    protected override void _OnFree()
    {
        _clickCommandScope?.Dispose();
        _clickCommandScope = null;
        base._OnFree();
    }

    public bool SnapshotPlayerInventory(int additionalItemId = 0, int additionalItemCount = 0)
    {
        if (tmpPackage is null)
        {
            tmpPackage = new StorageComponent(player.package.size);
        }

        if (tmpPackage.size != player.package.size)
        {
            tmpPackage.SetSize(player.package.size);
        }

        Array.Copy(player.package.grids, tmpPackage.grids, tmpPackage.size);
        tmpInhandId = player.inhandItemId;
        tmpInhandCount = player.inhandItemCount;
        if (additionalItemId <= 0 || additionalItemCount <= 0)
        {
            return true;
        }

        var added = tmpPackage.AddItemStacked(additionalItemId, additionalItemCount, 0, out var remainingInc);
        return added == additionalItemCount && remainingInc == 0;
    }

    public void ReleaseSnapshot()
    {
        tmpPackage?.Free();
        tmpPackage = null;
    }
}
