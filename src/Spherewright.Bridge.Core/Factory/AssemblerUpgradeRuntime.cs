namespace Spherewright.Bridge.Core.Factory;

public readonly struct AssemblerUpgradeRuntime
{
    public AssemblerUpgradeRuntime(int speed, int speedOverride, int extraSpeed, bool replicating, int time, int extraTime)
    {
        Speed = speed;
        SpeedOverride = speedOverride;
        ExtraSpeed = extraSpeed;
        Replicating = replicating;
        Time = time;
        ExtraTime = extraTime;
    }

    public int Speed { get; }
    public int SpeedOverride { get; }
    public int ExtraSpeed { get; }
    public bool Replicating { get; }
    public int Time { get; }
    public int ExtraTime { get; }

    public void Check(UpgradeCheck check, AssemblerUpgradeRuntime actual)
    {
        check.Equal("speed", Speed, actual.Speed);
        check.Equal("speedOverride", SpeedOverride, actual.SpeedOverride);
        check.Equal("extraSpeed", ExtraSpeed, actual.ExtraSpeed);
        check.Equal("replicating", Replicating, actual.Replicating);
        check.Equal("time", Time, actual.Time);
        check.Equal("extraTime", ExtraTime, actual.ExtraTime);
    }

    // Captured from PlanetFactory.UpgradeEntityWithComponents in DSP .29151.
    // The current cycle uses its existing power ratio, even when incServed is zero.
    public static bool TryProject(AssemblerUpgradeRuntime before, int targetSpeed, int extraPowerRatio,
        bool? productive, bool forceAcceleration, IReadOnlyList<int> powerTable,
        IReadOnlyList<double> productionTable, IReadOnlyList<double> accelerationTable,
        out AssemblerUpgradeRuntime expected)
    {
        expected = default;
        if (targetSpeed <= 0 || before.Time < 0 || before.ExtraTime < 0
            || (before.Replicating && before.Time == 0)) return false;
        if (before.Time == 0)
        {
            expected = new AssemblerUpgradeRuntime(targetSpeed, targetSpeed, before.ExtraSpeed, false, 0, 0);
            return true;
        }
        if (!productive.HasValue || powerTable.Count == 0) return false;

        var level = 0;
        for (var i = 0; i < powerTable.Count; i++)
        {
            if (powerTable[i] != extraPowerRatio) continue;
            level = i;
            break;
        }

        var useProductivity = productive.Value && !forceAcceleration;
        var table = useProductivity ? productionTable : accelerationTable;
        if (level >= table.Count) return false;
        var bonus = table[level];
        var speed = useProductivity ? targetSpeed * bonus * 10.0 + 0.1 : targetSpeed * (1.0 + bonus) + 0.1;
        if (double.IsNaN(speed) || speed < 0 || speed > int.MaxValue) return false;
        expected = new AssemblerUpgradeRuntime(targetSpeed,
            useProductivity ? targetSpeed : (int)speed, useProductivity ? (int)speed : 0, true, 0, 0);
        return true;
    }
}
