using System.IO.Pipes;
using BepInEx.Logging;
using Newtonsoft.Json;
using Spherewright.Bridge.Core.Abstractions;
using Spherewright.Bridge.Core.Authentication;
using Spherewright.Bridge.Core.Framing;
using Spherewright.Bridge.Core.Routing;
using Spherewright.Contracts.Actions;
using Spherewright.Contracts.Celestial;
using Spherewright.Contracts.Diagnostics;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Factory;
using Spherewright.Contracts.Resources;
using Spherewright.Contracts.Protocol;
using Spherewright.Contracts.Sessions;
using Spherewright.Contracts.Testing;
using Spherewright.Plugin.Hosting;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.Security;

namespace Spherewright.Plugin.Transport;

internal sealed class NamedPipeBridgeServer : IDisposable
{
    private readonly object _gate = new object();
    private readonly string _pipeName;
    private readonly string _bridgeInstanceId;
    private readonly string _pluginVersion;
    private readonly FrameCodec _frameCodec;
    private readonly TimeSpan _readRequestTimeout;
    private readonly HandshakeAuthenticator _authenticator;
    private readonly BridgeStatusSnapshotProvider _statusProvider;
    private readonly BoundedMainThreadDispatcher _decisions;
    private readonly Func<GameVersionTrialRequest, GameCallResult<BridgeStatus>> _decideTrial;
    private SpherewrightGameplay? _gameplay;
    private SpherewrightGameplay Gameplay => _gameplay ?? throw new InvalidOperationException("Gameplay is blocked.");
    private readonly ManualLogSource _logger;
    private readonly CancellationTokenSource _shutdown = new CancellationTokenSource();
    private Task? _serverTask;
    private NamedPipeServerStream? _activePipe;
    private int _lastAuthWarningTick;

    public NamedPipeBridgeServer(
        BridgeIdentity identity,
        string pluginVersion,
        int maxFrameBytes,
        int readRequestTimeoutSeconds,
        BridgeStatusSnapshotProvider statusProvider,
        BoundedMainThreadDispatcher decisions,
        Func<GameVersionTrialRequest, GameCallResult<BridgeStatus>> decideTrial,
        ManualLogSource logger)
    {
        _pipeName = identity.PipeName;
        _bridgeInstanceId = identity.BridgeInstanceId;
        _pluginVersion = pluginVersion;
        _frameCodec = new FrameCodec(maxFrameBytes);
        _readRequestTimeout = TimeSpan.FromSeconds(readRequestTimeoutSeconds);
        _authenticator = new HandshakeAuthenticator(identity.BridgeInstanceId, identity.AuthToken);
        _statusProvider = statusProvider;
        _decisions = decisions;
        _decideTrial = decideTrial;
        _logger = logger;
    }

    // Published before the status lock admits any gameplay request.
    internal void BindGameplay(SpherewrightGameplay gameplay) => _gameplay = gameplay;

    public void Start()
    {
        lock (_gate)
        {
            if (_serverTask is not null)
            {
                throw new InvalidOperationException("The Named Pipe bridge is already running.");
            }

            _serverTask = Task.Run(() => RunAsync(_shutdown.Token));
        }
    }

    public void Dispose()
    {
        Task? task;
        lock (_gate)
        {
            _shutdown.Cancel();
            _activePipe?.Dispose();
            task = _serverTask;
            _serverTask = null;
        }

        if (task is not null)
        {
            try
            {
                task.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException exception) when (exception.InnerExceptions.All(inner => inner is OperationCanceledException || inner is ObjectDisposedException))
            {
            }
        }

        _shutdown.Dispose();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            using (var pipe = CreateServerPipe())
            using (cancellationToken.Register(pipe.Dispose))
            {
                lock (_gate)
                {
                    _activePipe = pipe;
                }

                try
                {
                    await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                    await HandleConnectionAsync(pipe, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (
                    cancellationToken.IsCancellationRequested
                    && (exception is OperationCanceledException || exception is ObjectDisposedException || exception is IOException))
                {
                    return;
                }
                catch (FrameProtocolException exception)
                {
                    _logger.LogWarning($"Spherewright rejected an invalid bridge frame: {exception.Message}");
                }
                catch (JsonException exception)
                {
                    _logger.LogWarning($"Spherewright rejected malformed bridge JSON: {exception.Message}");
                }
                catch (IOException exception)
                {
                    _logger.LogDebug($"Spherewright bridge connection ended: {exception.Message}");
                }
                catch (Exception exception)
                {
                    _logger.LogError($"Spherewright bridge connection failed: {exception.GetType().Name}: {exception.Message}");
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_activePipe, pipe))
                        {
                            _activePipe = null;
                        }
                    }
                }
            }
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream pipe, CancellationToken cancellationToken)
    {
        var handshakeBytes = await _frameCodec.ReadFrameAsync(pipe, cancellationToken).ConfigureAwait(false);
        if (handshakeBytes is null)
        {
            return;
        }

        var handshakeJson = FrameCodec.DecodeUtf8(handshakeBytes);
        var handshakeHeader = PluginJson.Deserialize<BridgeEnvelopeHeader>(handshakeJson);
        var headerError = ProtocolValidator.ValidateHeader(handshakeHeader, BridgeMessageTypes.Handshake);
        var handshakeEnvelope = PluginJson.Deserialize<BridgeRequestEnvelope<HandshakeRequest>>(handshakeJson);
        var authError = headerError ?? _authenticator.Authenticate(handshakeEnvelope?.Payload);
        if (authError is not null)
        {
            LogAuthenticationFailureWithRateLimit();
            return;
        }

        var handshakeResponse = new BridgeResponseEnvelope<HandshakeResponse>
        {
            RequestId = handshakeEnvelope!.RequestId,
            Success = true,
            Result = new HandshakeResponse
            {
                Accepted = true,
                BridgeInstanceId = _bridgeInstanceId,
                PluginVersion = _pluginVersion,
                ProtocolVersion = ProtocolConstants.CurrentVersion,
            },
        };
        await WriteEnvelopeAsync(pipe, handshakeResponse, cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested && pipe.IsConnected)
        {
            var requestBytes = await _frameCodec.ReadFrameAsync(pipe, cancellationToken).ConfigureAwait(false);
            if (requestBytes is null)
            {
                return;
            }

            var requestJson = FrameCodec.DecodeUtf8(requestBytes);
            var header = PluginJson.Deserialize<BridgeEnvelopeHeader>(requestJson);
            var validationError = ProtocolValidator.ValidateHeader(header, BridgeMessageTypes.Request);
            if (validationError is not null)
            {
                await WriteErrorAsync(pipe, header?.RequestId, validationError, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (header!.Method != BridgeMethods.GetBridgeStatus && header.Method != BridgeMethods.DecideGameVersionTrial
                && _statusProvider.GameplayBlocker() is { } blocker)
            {
                await WriteErrorAsync(pipe, header.RequestId, blocker, cancellationToken).ConfigureAwait(false);
                continue;
            }

            switch (header.Method)
            {
                case BridgeMethods.GetBridgeStatus:
                    await WriteResultAsync(
                        pipe,
                        header.RequestId,
                        null,
                        _statusProvider.Capture(),
                        cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.DecideGameVersionTrial:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GameVersionTrialRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        var deadline = DateTimeOffset.UtcNow + _readRequestTimeout;
                        await DispatchAndWriteAsync(pipe, header.RequestId, null,
                            () => DateTimeOffset.UtcNow >= deadline || cancellationToken.IsCancellationRequested
                                ? GameCallResult<BridgeStatus>.Failed(BridgeError.Create(BridgeErrorCodes.RequestTimeout,
                                    "Trial decision expired before dispatch.", false, "Query status before retrying."))
                                : _decideTrial(request.Payload), cancellationToken, _decisions).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetSessionState:
                    await DispatchAndWriteAsync(
                        pipe,
                        header.RequestId,
                        null,
                        Gameplay.GameStateReader.GetSessionStateOnMainThread,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.GetPlayerState:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<LocalPlanetRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetPlayerStateOnMainThread(header.SessionId, request.Payload,
                                captureMoveInspection: true),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetProgressionState:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<LocalPlanetRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetProgressionStateOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetGameplayJournal:
                    await DispatchAndWriteAsync(
                        pipe,
                        header.RequestId,
                        header.SessionId,
                        () => Gameplay.GameplayJournalManager.CaptureOnMainThread(header.SessionId),
                        cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.GetRecipeCatalog:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<LocalPlanetRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetRecipeCatalogOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetFoundryPlan:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetFoundryPlanRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.GetFoundryPlanOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetGovernorPlan:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetGovernorPlanRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.GetGovernorPlanOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.InspectBlueprint:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<InspectBlueprintRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.InspectBlueprintForBridgeOnMainThread(header.SessionId, request.Payload), cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetBlueprintBuilds:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<BlueprintBuildRequest>>(requestJson);
                        if (request?.Payload is null) { await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false); break; }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.GetBlueprintBuildsOnMainThread(header.SessionId, request.Payload), cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PrepareBlueprintBuild:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareBlueprintBuildRequest>>(requestJson);
                        if (request?.Payload is null) { await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false); break; }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareBlueprintBuildOnMainThread(header.SessionId, request.Payload), cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitBlueprintBuild:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.BlueprintBuild, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareCancelBlueprint:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareCancelBlueprintRequest>>(requestJson);
                        if (request?.Payload is null) { await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false); break; }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareCancelBlueprintOnMainThread(header.SessionId, request.Payload), cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitCancelBlueprint:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.CancelBlueprintBuild, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.ExportBlueprint:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<ExportBlueprintRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.ExportBlueprintOnMainThread(header.SessionId, request.Payload), cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.ListResourceNodes:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<ListResourceNodesRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.ListResourceNodesOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.InspectResourceNode:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<InspectResourceNodeRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.InspectResourceNodeOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.ListFactoryEntities:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<ListFactoryEntitiesRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.ListFactoryEntitiesOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.InspectFactoryEntity:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<InspectFactoryEntityRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.InspectFactoryEntityOnMainThread(
                                header.SessionId, request.Payload, allowCurrentStarRemoteReadOnly: true),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.InspectFactoryComponent:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<InspectFactoryComponentRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.InspectFactoryComponentOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetDysonState:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<Spherewright.Contracts.Celestial.GetDysonStateRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.GetDysonStateOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetPowerSummary:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<LocalPlanetRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetPowerSummaryOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetOverseerProduction:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetOverseerProductionRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetOverseerProductionOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetOverseerSummary:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetOverseerSummaryRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetOverseerSummaryOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetOverseerDiagnosticBundle:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetOverseerDiagnosticBundleRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetOverseerDiagnosticBundleOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetActionResult:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetActionResultRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => GetActionResultOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PrepareMove:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareMoveRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareMoveOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitMove:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Move, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareInterplanetaryFlight:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareInterplanetaryFlightRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareInterplanetaryFlightOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitInterplanetaryFlight:
                    await DispatchNormalCommitAsync(
                        pipe,
                        header,
                        requestJson,
                        NormalActionKinds.InterplanetaryFlight,
                        cancellationToken, expectedVoyagerMode: false).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareVoyagerFlight:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareVoyagerFlightRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareVoyagerFlightOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitVoyagerFlight:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.InterplanetaryFlight,
                        cancellationToken, expectedVoyagerMode: true).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareCancelVoyagerFlight:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareCancelVoyagerFlightRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareCancelVoyagerFlightOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitCancelVoyagerFlight:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.CancelVoyagerFlight,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareHarvest:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareHarvestRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareHarvestOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitHarvest:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Harvest, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareHandcraft:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareHandcraftRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareHandcraftOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitHandcraft:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Handcraft, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareSelectResearch:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareSelectResearchRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareSelectResearchOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitSelectResearch:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.SelectResearch, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareBuild:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareBuildRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareBuildOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitBuild:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Build, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareDismantle:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareDismantleRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareDismantleOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PrepareUpgrade:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareUpgradeRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareUpgradeOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitUpgrade:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Upgrade, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.CommitDismantle:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Dismantle, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareConfigureBuilding:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareConfigureBuildingRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareConfigureBuildingOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitConfigureBuilding:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.ConfigureBuilding, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareTransfer:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareTransferRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareTransferOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitTransfer:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Transfer, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareLogisticsStationFleetTransfer:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareLogisticsStationFleetTransferRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareLogisticsStationFleetTransferOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitLogisticsStationFleetTransfer:
                    await DispatchNormalCommitAsync(
                        pipe,
                        header,
                        requestJson,
                        NormalActionKinds.LogisticsStationFleetTransfer,
                        cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareRefuel:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareRefuelRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareRefuelOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitRefuel:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Refuel, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareSupplyMechaWarpers:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareSupplyMechaWarpersRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareSupplyMechaWarpersOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitSupplyMechaWarpers:
                    await DispatchNormalCommitAsync(
                        pipe, header, requestJson, NormalActionKinds.SupplyMechaWarpers, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareSave:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareSaveRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareSaveOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitSave:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.Save, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareReturnToMainMenu:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareSaveRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareReturnToMainMenuOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitReturnToMainMenu:
                    await DispatchNormalCommitAsync(pipe, header, requestJson, NormalActionKinds.ReturnToMainMenu, cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareQuarantineReconciliation:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareQuarantineReconciliationRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PrepareQuarantineReconciliationOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetLocalStarSystem:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<LocalPlanetRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.GetLocalStarSystemOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetVoyagerStarCatalog:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<GetVoyagerStarCatalogRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.GetVoyagerStarCatalogOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PreviewVoyagerRoute:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PreviewVoyagerRouteRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.GameStateReader.PreviewVoyagerRouteOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PreviewSameSessionSurfaceRecovery:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<SameSessionSurfacePreviewRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }
                        await DispatchAndWriteAsync(pipe, header.RequestId, header.SessionId,
                            () => Gameplay.NormalActionCoordinator.PreviewSameSessionSurfaceRecoveryOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitQuarantineReconciliation:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<CommitNormalActionRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.NormalActionCoordinator.CommitQuarantineReconciliationOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.ListAssemblers:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<ListAssemblersRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.ListAssemblersOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.InspectAssembler:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<InspectAssemblerRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.GameStateReader.InspectAssemblerOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.GetBuildCatalog:
                    await DispatchAndWriteAsync(
                        pipe,
                        header.RequestId,
                        header.SessionId,
                        () => Gameplay.GameStateReader.GetBuildCatalogOnMainThread(header.SessionId),
                        cancellationToken).ConfigureAwait(false);
                    break;
                case BridgeMethods.PrepareNewGame:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareTestWorldRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            null,
                            () => Gameplay.TestWorldCoordinator.PrepareOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitNewGame:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<CommitTestWorldRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            null,
                            () => Gameplay.TestWorldCoordinator.CommitOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PrepareImportCurrentGame:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareUserSaveImportRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.UserSaveImportCoordinator.PrepareOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitImportCurrentGame:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<CommitUserSaveImportRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            header.SessionId,
                            () => Gameplay.UserSaveImportCoordinator.CommitOnMainThread(header.SessionId, request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PrepareResumeOwnedGame:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareOwnedWorldResumeRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            null,
                            () => Gameplay.OwnedWorldResumeCoordinator.PrepareOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitResumeOwnedGame:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<CommitOwnedWorldResumeRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            null,
                            () => Gameplay.OwnedWorldResumeCoordinator.CommitOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.PrepareReloadFlightCheckpoint:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<PrepareFlightCheckpointReloadRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            null,
                            () => Gameplay.FlightCheckpointReloadCoordinator.PrepareOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                case BridgeMethods.CommitReloadFlightCheckpoint:
                    {
                        var request = PluginJson.Deserialize<BridgeRequestEnvelope<CommitFlightCheckpointReloadRequest>>(requestJson);
                        if (request?.Payload is null)
                        {
                            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
                            break;
                        }

                        await DispatchAndWriteAsync(
                            pipe,
                            header.RequestId,
                            null,
                            () => Gameplay.FlightCheckpointReloadCoordinator.CommitOnMainThread(request.Payload),
                            cancellationToken).ConfigureAwait(false);
                        break;
                    }
                default:
                    await WriteErrorAsync(
                        pipe,
                        header.RequestId,
                        BridgeError.Create(
                            BridgeErrorCodes.InvalidRequest,
                            "The requested bridge method is not available.",
                            false,
                            "Call a method advertised by the current Spherewright MCP server."),
                        cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    private GameCallResult<ActionResultSnapshot> GetActionResultOnMainThread(GetActionResultRequest request)
    {
        if (Gameplay.UserSaveImportCoordinator.TryGetActionResultOnMainThread(request.ActionId, out var importResult)
            && importResult is not null)
        {
            return GameCallResult<ActionResultSnapshot>.Succeeded(importResult);
        }

        if (Gameplay.NormalActionCoordinator.TryGetActionResultOnMainThread(request.ActionId, out var normalResult)
            && normalResult is not null)
        {
            return GameCallResult<ActionResultSnapshot>.Succeeded(normalResult);
        }

        if (Gameplay.OwnedWorldResumeCoordinator.TryGetActionResultOnMainThread(request.ActionId, out var resumeResult)
            && resumeResult is not null)
        {
            return GameCallResult<ActionResultSnapshot>.Succeeded(resumeResult);
        }

        if (Gameplay.FlightCheckpointReloadCoordinator.TryGetActionResultOnMainThread(request.ActionId, out var checkpointResult)
            && checkpointResult is not null)
        {
            return GameCallResult<ActionResultSnapshot>.Succeeded(checkpointResult);
        }

        return Gameplay.TestWorldCoordinator.GetActionResultOnMainThread(request);
    }

    private async Task DispatchNormalCommitAsync(
        Stream pipe,
        BridgeEnvelopeHeader header,
        string requestJson,
        string actionKind,
        CancellationToken cancellationToken,
        bool? expectedVoyagerMode = null)
    {
        var request = PluginJson.Deserialize<BridgeRequestEnvelope<CommitNormalActionRequest>>(requestJson);
        if (request?.Payload is null)
        {
            await WriteInvalidPayloadAsync(pipe, header.RequestId, cancellationToken).ConfigureAwait(false);
            return;
        }

        await DispatchAndWriteAsync(
            pipe,
            header.RequestId,
            header.SessionId,
            () => Gameplay.NormalActionCoordinator.CommitOnMainThread(actionKind, header.SessionId, request.Payload, expectedVoyagerMode),
            cancellationToken).ConfigureAwait(false);
    }

    private async Task DispatchAndWriteAsync<T>(
        Stream pipe,
        string requestId,
        string? sessionId,
        Func<GameCallResult<T>> operation,
        CancellationToken cancellationToken,
        BoundedMainThreadDispatcher? dispatcher = null)
    {
        if (!(dispatcher ?? Gameplay.Dispatcher).TryEnqueue(operation, out var completion))
        {
            await WriteErrorAsync(
                pipe,
                requestId,
                BridgeError.Create(
                    BridgeErrorCodes.QueueFull,
                    "The Unity main-thread request queue is full.",
                    true,
                    "Retry after the game has processed pending requests."),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        var timeoutTask = Task.Delay(_readRequestTimeout, cancellationToken);
        var completed = await Task.WhenAny(completion, timeoutTask).ConfigureAwait(false);
        if (!ReferenceEquals(completed, completion))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await WriteErrorAsync(
                pipe,
                requestId,
                BridgeError.Create(
                    BridgeErrorCodes.RequestTimeout,
                    "The Unity main-thread request timed out.",
                    dispatcher is null,
                    dispatcher is null ? "Wait for DSP to become responsive and retry."
                        : "Check spherewright_get_status for the decision outcome before continuing."),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        GameCallResult<T> result;
        try
        {
            result = await completion.ConfigureAwait(false);
        }
        catch (Exception exception) when (NativeCompatibility.IsLinkageFailure(exception))
        {
            _logger.LogError(exception);
            await WriteErrorAsync(pipe, requestId, BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                NativeCompatibility.DescribeFailure(exception), false,
                "Inspect the Plugin log. Reconcile any pending action before retrying."), cancellationToken).ConfigureAwait(false);
            return;
        }
        catch (Exception exception)
        {
            _logger.LogError($"Spherewright main-thread operation failed: {exception}");
            await WriteErrorAsync(
                pipe,
                requestId,
                BridgeError.Create(
                    BridgeErrorCodes.InternalError,
                    "A main-thread game-state read failed.",
                    true,
                    "Retry once. If it repeats, inspect the local Spherewright log."),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!result.Success || result.Value is null)
        {
            await WriteErrorAsync(
                pipe,
                requestId,
                result.Error ?? BridgeError.Create(
                    BridgeErrorCodes.InternalError,
                    "The game-state read returned an incomplete result.",
                    true,
                    "Retry the request."),
                cancellationToken).ConfigureAwait(false);
            return;
        }

        await WriteResultAsync(pipe, requestId, sessionId, result.Value, cancellationToken).ConfigureAwait(false);
    }

    private Task WriteInvalidPayloadAsync(Stream pipe, string requestId, CancellationToken cancellationToken)
    {
        return WriteErrorAsync(
            pipe,
            requestId,
            BridgeError.Create(
                BridgeErrorCodes.InvalidRequest,
                "The bridge request payload is missing or invalid.",
                false,
                "Correct the request payload and retry."),
            cancellationToken);
    }

    private Task WriteResultAsync<T>(
        Stream pipe,
        string requestId,
        string? sessionId,
        T result,
        CancellationToken cancellationToken)
    {
        return WriteEnvelopeAsync(
            pipe,
            new BridgeResponseEnvelope<T>
            {
                RequestId = requestId,
                SessionId = sessionId,
                Success = true,
                Result = result,
            },
            cancellationToken);
    }

    private NamedPipeServerStream CreateServerPipe()
    {
        return WindowsCurrentUserSecurity.CreateSecurePipe(_pipeName, 4096, 4096);
    }

    private async Task WriteErrorAsync(
        Stream pipe,
        string? requestId,
        BridgeError error,
        CancellationToken cancellationToken)
    {
        var response = new BridgeResponseEnvelope<object>
        {
            RequestId = string.IsNullOrWhiteSpace(requestId) ? Guid.Empty.ToString("D") : requestId!,
            Success = false,
            Error = error,
        };
        await WriteEnvelopeAsync(pipe, response, cancellationToken).ConfigureAwait(false);
    }

    private Task WriteEnvelopeAsync<T>(
        Stream pipe,
        BridgeResponseEnvelope<T> envelope,
        CancellationToken cancellationToken)
    {
        var payload = FrameCodec.EncodeUtf8(PluginJson.Serialize(envelope));
        return _frameCodec.WriteFrameAsync(pipe, payload, cancellationToken);
    }

    private void LogAuthenticationFailureWithRateLimit()
    {
        var now = Environment.TickCount;
        var previous = Interlocked.Exchange(ref _lastAuthWarningTick, now);
        if (previous == 0 || unchecked(now - previous) >= 5000)
        {
            _logger.LogWarning("Spherewright rejected a bridge authentication attempt.");
        }
    }
}
