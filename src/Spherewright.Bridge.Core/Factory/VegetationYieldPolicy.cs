namespace Spherewright.Bridge.Core.Factory;

public static class VegetationYieldPolicy
{
    public static int ItemCount(bool original, float heightScale, int prototypeCount, int yieldIndex)
    {
        if (!original) return yieldIndex == 0 ? 1 : 0;

        var amount = prototypeCount * (heightScale * heightScale) + 0.5f;
        return amount >= 1f && amount < (float)int.MaxValue ? (int)amount : 0;
    }
}
