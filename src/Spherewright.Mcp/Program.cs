using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;
using Spherewright.Mcp.BridgeClient;

var options = BridgeClientOptions.FromArgs(args);
var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole(consoleOptions =>
{
    consoleOptions.LogToStandardErrorThreshold = LogLevel.Trace;
});

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<BridgeDescriptorLocator>();
builder.Services.AddSingleton<IBridgeClient, NamedPipeBridgeClient>();
builder.Services
    .AddMcpServer(options => options.ServerInstructions =
        "Start with spherewright_get_status. If the version is unknown at startup, recheck after DSP initialization. If trialPrompt is present, immediately ask that question in the user's language, including the exact DSP version and risks. Wait for an explicit reply. Only after the user agrees call spherewright_decide_game_version_trial. A request to play is not consent.")
    .WithStdioServerTransport()
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly();

await builder.Build().RunAsync().ConfigureAwait(false);
