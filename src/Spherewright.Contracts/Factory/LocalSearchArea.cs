using System.Globalization;

namespace Spherewright.Contracts.Factory;

/// <summary>Bounded Euclidean distance in the same planet-local frame as inspection positions.</summary>
public sealed class LocalSearchArea
{
    public float? CenterX { get; set; }
    public float? CenterY { get; set; }
    public float? CenterZ { get; set; }
    public float? Radius { get; set; }

    public bool IsValid() => CenterX is float x && CenterY is float y && CenterZ is float z
        && !float.IsInfinity(x) && !float.IsInfinity(y) && !float.IsInfinity(z)
        && !float.IsNaN(x) && !float.IsNaN(y) && !float.IsNaN(z)
        && Radius is > 0f and <= 1000f;

    public bool Contains(float x, float y, float z)
    {
        if (!IsValid()) return false;
        double dx = x - CenterX!.Value, dy = y - CenterY!.Value, dz = z - CenterZ!.Value;
        return dx * dx + dy * dy + dz * dz <= (double)Radius!.Value * Radius.Value;
    }

    public string FilterKey() => string.Format(CultureInfo.InvariantCulture,
        "{0:R},{1:R},{2:R},{3:R}", CenterX, CenterY, CenterZ, Radius);
}
