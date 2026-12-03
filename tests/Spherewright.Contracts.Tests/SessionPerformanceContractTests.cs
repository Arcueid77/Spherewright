using System.Text.Json;
using Spherewright.Contracts.Sessions;
using Xunit;

namespace Spherewright.Contracts.Tests;

public sealed class SessionPerformanceContractTests
{
    private static readonly JsonSerializerOptions CamelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Fact]
    public void LegacySessionHasNoInventedPerformanceAndObservedValuesRoundTrip()
    {
        var legacy = JsonSerializer.Deserialize<SessionState>("{\"gameLoaded\":true}", CamelCase)!;
        Assert.Null(legacy.Performance);

        var observed = new SessionState
        {
            Performance = new SessionPerformanceSnapshot
            {
                CurrentFramesPerSecond = 14.5,
                AverageFramesPerSecond = 15,
                CurrentUpdatesPerSecond = 7.4,
                AverageUpdatesPerSecond = null,
                ConfiguredFramesPerSecond = 60,
                VerticalSynchronizationEnabled = true,
            },
        };
        var restored = JsonSerializer.Deserialize<SessionState>(JsonSerializer.Serialize(observed, CamelCase), CamelCase)!;
        Assert.NotNull(restored.Performance);
        Assert.Equal(14.5, restored.Performance!.CurrentFramesPerSecond);
        Assert.Equal(7.4, restored.Performance.CurrentUpdatesPerSecond);
        Assert.Null(restored.Performance.AverageUpdatesPerSecond);
        Assert.True(restored.Performance.VerticalSynchronizationEnabled);
    }
}
