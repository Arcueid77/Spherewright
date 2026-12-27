using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed class McpDependencyTests
{
    [Fact]
    public void LoadedJsonLibraryIncludesDecember2026SecurityFixes()
    {
        // AssemblyVersion stays at 10.0.0.0 across servicing updates.
        var assembly = typeof(JsonSerializer).Assembly;
        var product = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        Assert.NotNull(product);
        var version = Version.Parse(product.InformationalVersion.Split('+')[0]);

        // CVE-2026-128145 and CVE-2026-136570 also affect 11.0.0.
        Assert.True(version >= new Version(10, 0, 16) && version != new Version(11, 0, 0),
            $"Expected a patched System.Text.Json, loaded {product.InformationalVersion}.");
    }
}
