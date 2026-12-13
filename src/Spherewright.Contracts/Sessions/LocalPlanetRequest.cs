namespace Spherewright.Contracts.Sessions;

public sealed class LocalPlanetRequest
{
    public int PlanetId { get; set; }

    public bool IncludeNativePhysics { get; set; } = true;

    public float GroundItemRadius { get; set; }
}
