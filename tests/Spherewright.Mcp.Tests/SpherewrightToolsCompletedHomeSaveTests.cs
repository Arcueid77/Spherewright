using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Text.Json;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Mcp.BridgeClient;
using Spherewright.Mcp.Tools;
using Xunit;

namespace Spherewright.Mcp.Tests;

public sealed partial class SpherewrightToolsTests
{
    [Fact]
    public async Task ContinueCompletedHomeSaveForwardsPublicFlagAndExactEcho()
    {
        const long candidateTick = 5000;
        var bridge = new FakeBridgeClient(SuccessResult())
        {
            ResumePlan = CompletedHomeSaveContinuationPlan(candidateTick),
        };
        var services = new ServiceCollection();
        services.AddSingleton<IBridgeClient>(bridge);
        services.AddMcpServer().WithToolsFromAssembly(typeof(SpherewrightTools).Assembly);
        using var provider = services.BuildServiceProvider();
        var tool = Assert.Single(provider.GetServices<McpServerTool>(),
            t => t.ProtocolTool.Name == "spherewright_prepare_resume_owned_game");
        await using var server = McpServer.Create(new StreamServerTransport(Stream.Null, Stream.Null),
            new McpServerOptions(), null, provider);
        var parameters = new CallToolRequestParams
        {
            Name = tool.ProtocolTool.Name,
            Arguments = new Dictionary<string, JsonElement>
            {
                ["resumeToken"] = JsonSerializer.SerializeToElement("synthetic-current-credential"),
                ["recoveryMode"] = JsonSerializer.SerializeToElement(OwnedWorldResumeModes.OpenSavedLastExit),
                ["minimumRecoveryGameTick"] = JsonSerializer.SerializeToElement(candidateTick),
                ["expectedRecoveryGameTick"] = JsonSerializer.SerializeToElement(candidateTick),
                ["continueCompletedHomeSave"] = JsonSerializer.SerializeToElement(true),
            },
        };
        var context = new RequestContext<CallToolRequestParams>(server,
            new JsonRpcRequest { Id = new RequestId(1), Method = "tools/call" }, parameters)
        { Services = provider };

        var result = await tool.InvokeAsync(context);

        Assert.False(result.IsError, result.StructuredContent?.GetRawText());
        var request = bridge.LastResumePrepareRequest!;
        Assert.True(request.ContinueCompletedHomeSave);
        Assert.Equal(candidateTick, request.MinimumRecoveryGameTick);
        Assert.Equal(candidateTick, request.ExpectedRecoveryGameTick);
        var plan = result.StructuredContent!.Value.GetProperty("result");
        Assert.False(plan.GetProperty("commitAllowedNow").GetBoolean());
        var blockers = plan.GetProperty("commitBlockers");
        Assert.Equal(1, blockers.GetArrayLength());
        Assert.Equal(BridgeErrorCodes.UserConfirmationRequired,
            blockers[0].GetProperty("code").GetString());
        Assert.True(plan.GetProperty("completedHomeSaveContinuationUsed").GetBoolean());
        Assert.Equal("synthetic-home-save-journey", plan.GetProperty("completedHomeSaveJourneyId").GetString());
        Assert.Equal("synthetic-successful-return", plan.GetProperty("completedHomeSaveReturnActionId").GetString());
        Assert.Equal("synthetic-original-failed-return",
            plan.GetProperty("completedHomeSaveOriginalFailedActionId").GetString());
        Assert.Equal("synthetic-native-continuation",
            plan.GetProperty("completedHomeSaveNativeContinuationActionId").GetString());
        Assert.Equal("synthetic-return-checkpoint", plan.GetProperty("completedHomeSaveCheckpointId").GetString());
        Assert.Equal("sha256:synthetic-last-exit-file",
            plan.GetProperty("completedHomeSaveSourceFileFingerprint").GetString());
        Assert.Equal("sha256:synthetic-last-exit-content",
            plan.GetProperty("completedHomeSaveSourceContentFingerprint").GetString());
        Assert.Equal(4000, plan.GetProperty("completedHomeSaveCheckpointGameTick").GetInt64());
        Assert.Equal(4600, plan.GetProperty("completedHomeSaveNativeHealthVerifiedGameTick").GetInt64());
        Assert.Equal(4700, plan.GetProperty("completedHomeSaveLastAttemptStartedGameTick").GetInt64());
        Assert.Equal(4800, plan.GetProperty("completedHomeSaveSuccessfulFlightGameTick").GetInt64());
        Assert.Equal(4800, plan.GetProperty("completedHomeSaveLastLandedGameTick").GetInt64());
        Assert.DoesNotContain("synthetic-current-credential", result.StructuredContent.Value.GetRawText());
    }

    [Theory]
    [InlineData("missing_used_marker")]
    [InlineData("missing_return_action")]
    [InlineData("duplicate_action_id")]
    [InlineData("failed_action_equals_return")]
    [InlineData("missing_checkpoint_tick")]
    [InlineData("missing_source_fingerprint")]
    [InlineData("missing_source_content_fingerprint")]
    [InlineData("missing_native_health_tick")]
    [InlineData("timeline_regression")]
    [InlineData("attempt_after_success")]
    [InlineData("flight_landing_mismatch")]
    [InlineData("wrong_candidate_tick")]
    [InlineData("charging_allowed")]
    [InlineData("missing_digest")]
    public async Task ContinueCompletedHomeSaveRejectsIncompletePluginEcho(string fault)
    {
        const long candidateTick = 5000;
        var plan = CompletedHomeSaveContinuationPlan(candidateTick);
        switch (fault)
        {
            case "missing_used_marker": plan.CompletedHomeSaveContinuationUsed = false; break;
            case "missing_return_action": plan.CompletedHomeSaveReturnActionId = string.Empty; break;
            case "duplicate_action_id": plan.CompletedHomeSaveNativeContinuationActionId = plan.CompletedHomeSaveReturnActionId; break;
            case "failed_action_equals_return": plan.CompletedHomeSaveOriginalFailedActionId = plan.CompletedHomeSaveReturnActionId; break;
            case "missing_checkpoint_tick": plan.CompletedHomeSaveCheckpointGameTick = null; break;
            case "missing_source_fingerprint": plan.CompletedHomeSaveSourceFileFingerprint = string.Empty; break;
            case "missing_source_content_fingerprint": plan.CompletedHomeSaveSourceContentFingerprint = string.Empty; break;
            case "missing_native_health_tick": plan.CompletedHomeSaveNativeHealthVerifiedGameTick = null; break;
            case "timeline_regression": plan.CompletedHomeSaveLastAttemptStartedGameTick = 4500; break;
            case "attempt_after_success": plan.CompletedHomeSaveLastAttemptStartedGameTick = 4900; break;
            case "flight_landing_mismatch": plan.CompletedHomeSaveSuccessfulFlightGameTick++; break;
            case "wrong_candidate_tick": plan.CandidateGameTick++; break;
            case "charging_allowed": plan.NewChargingProhibited = false; break;
            case "missing_digest": plan.ConfirmationDigest = string.Empty; break;
        }
        var bridge = new FakeBridgeClient(SuccessResult()) { ResumePlan = plan };

        var result = await SpherewrightTools.PrepareOwnedWorldResumeAsync(
            bridge, "synthetic-current-credential",
            recoveryMode: OwnedWorldResumeModes.OpenSavedLastExit,
            minimumRecoveryGameTick: candidateTick,
            expectedRecoveryGameTick: candidateTick,
            continueCompletedHomeSave: true);

        Assert.True(result.IsError);
        Assert.DoesNotContain(plan.PlanToken, result.StructuredContent!.Value.GetRawText());
        Assert.Equal(BridgeErrorCodes.BridgeNotReady,
            result.StructuredContent.Value.GetProperty("error").GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(OwnedWorldResumeModes.OpenSavedPrimary, 5000, 5000)]
    [InlineData(OwnedWorldResumeModes.OpenSavedLastExit, 5000, 5001)]
    public async Task ContinueCompletedHomeSaveRejectsWrongModeOrTickBoundary(
        string recoveryMode, long minimumTick, long expectedTick)
    {
        var bridge = new FakeBridgeClient(SuccessResult())
        {
            ResumePlan = CompletedHomeSaveContinuationPlan(expectedTick),
        };

        var result = await SpherewrightTools.PrepareOwnedWorldResumeAsync(
            bridge, "synthetic-current-credential",
            recoveryMode: recoveryMode,
            minimumRecoveryGameTick: minimumTick,
            expectedRecoveryGameTick: expectedTick,
            continueCompletedHomeSave: true);

        Assert.True(result.IsError);
        Assert.Null(bridge.LastResumePrepareRequest);
        Assert.DoesNotContain("synthetic-completed-home-save-plan",
            result.StructuredContent!.Value.GetRawText());
    }

    private static PreparedOwnedWorldResumePlan CompletedHomeSaveContinuationPlan(long candidateTick) => new()
    {
        Prepared = true,
        PlanToken = "synthetic-completed-home-save-plan",
        RecoveryMode = OwnedWorldResumeModes.OpenSavedLastExit,
        RecoveryEvidenceVersion = OwnedLastExitOpenPolicy.EvidenceVersion,
        OpensExactLastExitOnly = true,
        OpensSavedWorldOnly = true,
        PreviousAutomationRemainsStopped = true,
        NewChargingProhibited = true,
        ExactEmbeddedIdentityVerified = true,
        UserConfirmationRequired = true,
        CommitAllowedNow = false,
        CommitBlockers = new()
        {
            new() { Code = BridgeErrorCodes.UserConfirmationRequired },
        },
        CandidateGameTick = candidateTick,
        MinimumGameTick = candidateTick,
        DiscardedUnstoredProgressGameTicks = 0,
        ConfirmationDigest = "sha256:synthetic-completed-home-save-plan",
        CompletedHomeSaveContinuationUsed = true,
        CompletedHomeSaveJourneyId = "synthetic-home-save-journey",
        CompletedHomeSaveReturnActionId = "synthetic-successful-return",
        CompletedHomeSaveOriginalFailedActionId = "synthetic-original-failed-return",
        CompletedHomeSaveNativeContinuationActionId = "synthetic-native-continuation",
        CompletedHomeSaveCheckpointId = "synthetic-return-checkpoint",
        CompletedHomeSaveSourceFileFingerprint = "sha256:synthetic-last-exit-file",
        CompletedHomeSaveSourceContentFingerprint = "sha256:synthetic-last-exit-content",
        CompletedHomeSaveCheckpointGameTick = 4000,
        CompletedHomeSaveNativeHealthVerifiedGameTick = 4600,
        CompletedHomeSaveLastAttemptStartedGameTick = 4700,
        CompletedHomeSaveSuccessfulFlightGameTick = 4800,
        CompletedHomeSaveLastLandedGameTick = 4800,
    };
}
