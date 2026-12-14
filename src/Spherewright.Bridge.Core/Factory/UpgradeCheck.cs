using System.Globalization;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Factory;

namespace Spherewright.Bridge.Core.Factory;

/// <summary>Collects only explicitly supplied, bounded comparisons from a native upgrade.</summary>
public sealed class UpgradeCheck
{
    private const int MaximumDifferences = 8;
    private readonly UpgradeFailureReadback _failure;

    public UpgradeCheck(string stage) => _failure = new UpgradeFailureReadback { Stage = stage };

    public UpgradeFailureReadback? Failure => _failure.Differences.Count == 0 ? null : _failure;

    // Keep the quarantine message meaningful even when a client hides the
    // structured differences. Never interpolate native text or field values.
    public static string DescribeFailure(string stage) => stage switch
    {
        UpgradeFailureStages.BeforeReadback => "The original building could not be inspected before the upgrade.",
        UpgradeFailureStages.SorterTiming => "DSP did not confirm the expected sorter timing.",
        UpgradeFailureStages.NativeRejected => "DSP rejected the native upgrade request.",
        UpgradeFailureStages.ResultIdentity => "The upgraded building could not be identified uniquely.",
        UpgradeFailureStages.ResultReadback => "The upgraded building could not be inspected.",
        UpgradeFailureStages.Preservation => "The original building settings or buffers were not preserved.",
        UpgradeFailureStages.Component => "The upgraded component did not match the expected identity or type.",
        UpgradeFailureStages.Topology => "A building connection or its reverse link did not match.",
        UpgradeFailureStages.Runtime => "The expected runtime configuration or progress could not be verified.",
        UpgradeFailureStages.Inventory => "The package debit and returned items did not match the upgrade budget.",
        _ => "The native upgrade outcome could not be verified.",
    };

    public void Equal<T>(string field, T expected, T actual)
    {
        if (_failure.Differences.Count == MaximumDifferences
            || EqualityComparer<T>.Default.Equals(expected, actual)) return;
        _failure.Differences.Add(new UpgradeFieldDifference
        {
            Field = field,
            Expected = Format(expected),
            Actual = Format(actual),
        });
    }

    public void Sequence(string field, IReadOnlyList<int> expected, IReadOnlyList<int> actual)
    {
        Equal(field + ".length", expected.Count, actual.Count);
        for (var i = 0; i < Math.Min(expected.Count, actual.Count) && _failure.Differences.Count < MaximumDifferences; i++)
            Equal(field + "[" + i.ToString(CultureInfo.InvariantCulture) + "]", expected[i], actual[i]);
    }

    public static UpgradeFailureReadback? CompareComponentFields(IReadOnlyDictionary<string, object> expected,
        IReadOnlyDictionary<string, object> actual)
    {
        var check = new UpgradeCheck(UpgradeFailureStages.Component);
        foreach (var field in expected.Keys.Concat(actual.Keys).Distinct())
        {
            expected.TryGetValue(field, out var before);
            actual.TryGetValue(field, out var after);
            if (before is int[] a && after is int[] b) check.Sequence(field, a, b);
            else check.Equal(field, before, after);
        }
        return check.Failure;
    }

    public static UpgradeFailureReadback? CheckTarget(int candidateCount, bool originalSurvivedUnderAnotherId)
    {
        var check = new UpgradeCheck(UpgradeFailureStages.ResultIdentity);
        check.Equal("candidateCount", 1, candidateCount);
        check.Equal("originalIdStillOccupied", false, originalSurvivedUnderAnotherId);
        return check.Failure;
    }

    public static UpgradeFailureReadback? CheckReadback(bool beforeCall, bool available)
    {
        var check = new UpgradeCheck(beforeCall ? UpgradeFailureStages.BeforeReadback : UpgradeFailureStages.ResultReadback);
        check.Equal("entityReadbackAvailable", true, available);
        return check.Failure;
    }

    public static UpgradeFailureReadback? CheckNativeReturn(bool accepted, int error)
    {
        if (accepted) return null;
        var check = new UpgradeCheck(UpgradeFailureStages.NativeRejected);
        check.Equal("nativeAccepted", true, accepted);
        check.Equal("nativeError", 0, error);
        return check.Failure;
    }

    public static void CheckReverseConnection(UpgradeCheck check, FactoryConnectionSnapshot forward,
        int target, int actualPeer, int actualSlot, bool actualOutput)
    {
        var slot = "reverse[" + forward.Slot.ToString(CultureInfo.InvariantCulture) + "]";
        check.Equal(slot + ".objectId", target, actualPeer);
        check.Equal(slot + ".slot", forward.Slot, actualSlot);
        check.Equal(slot + ".isOutput", !forward.IsOutput, actualOutput);
    }

    private static string Format<T>(T value)
    {
        // No strings from exception messages, save paths, or external data.
        var text = value is null ? "null" : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "null";
        return text.Length <= 64 ? text : text.Substring(0, 64);
    }
}
