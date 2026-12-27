using System.Diagnostics;
using BepInEx.Logging;
using Spherewright.Bridge.Core.Abstractions;
using Spherewright.Bridge.Core.Safety;
using Spherewright.Contracts.Protocol;
using Spherewright.Contracts.Errors;
using Spherewright.Contracts.Sessions;
using Spherewright.Plugin.Bootstrap;
using Spherewright.Plugin.Game;
using Spherewright.Plugin.RuntimeDescriptor;
using Spherewright.Plugin.Transport;

namespace Spherewright.Plugin.Hosting;

internal sealed class SpherewrightBridgeHost : IDisposable
{
    private readonly SpherewrightConfiguration _configuration;
    private readonly ManualLogSource _logger;
    private readonly GameVersionSnapshotProvider _gameVersionProvider;
    private readonly BridgeStatusSnapshotProvider _statusProvider;
    private readonly RuntimeDescriptorPublisher _descriptorPublisher;
    private readonly NamedPipeBridgeServer _pipeServer;
    private readonly BridgeRuntimeDescriptor _descriptor;
    private readonly BridgeIdentity _identity;
    private readonly BoundedMainThreadDispatcher _decisions = new BoundedMainThreadDispatcher(1);
    private SpherewrightGameplay? _gameplay;
    private string? _boundVersion;
    private bool _started;

    public SpherewrightBridgeHost(SpherewrightConfiguration configuration, ManualLogSource logger, string pluginVersion)
    {
        _configuration = configuration;
        _logger = logger;
        _identity = BridgeIdentity.Create(configuration.PipeNamePrefix);
        _gameVersionProvider = new GameVersionSnapshotProvider();
        _statusProvider = new BridgeStatusSnapshotProvider(_identity.BridgeInstanceId, pluginVersion,
            GameVersionAdmission.Evaluate("unknown", null), configuration.AllowWrites);
        _descriptorPublisher = new RuntimeDescriptorPublisher(configuration.RuntimeDescriptorDirectory, logger);
        _pipeServer = new NamedPipeBridgeServer(_identity, pluginVersion, configuration.MaxFrameBytes,
            configuration.ReadRequestTimeoutSeconds, _statusProvider, _decisions, DecideTrial, logger);
        _descriptor = new BridgeRuntimeDescriptor
        {
            ProcessId = Process.GetCurrentProcess().Id,
            BridgeInstanceId = _identity.BridgeInstanceId,
            PipeName = _identity.PipeName,
            AuthToken = _identity.AuthToken,
            ProtocolVersion = ProtocolConstants.CurrentVersion,
            PluginVersion = pluginVersion,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public void Start()
    {
        if (_started) throw new InvalidOperationException("Spherewright bridge host is already started.");
        RefreshVersion();
        _pipeServer.Start();
        _descriptorPublisher.Publish(_descriptor);
        _started = true;
    }

    public void PumpMainThread()
    {
        if (!_started) return;
        try
        {
            RefreshVersion();
            _decisions.Pump(1, TimeSpan.FromMilliseconds(_configuration.FrameBudgetMs));
            _gameplay?.PumpMainThread();
        }
        catch (Exception error) when (NativeCompatibility.IsLinkageFailure(error))
        {
            BlockDependency(error);
        }
    }

    private void RefreshVersion()
    {
        // A blocked host serves only authenticated status and trial decisions. Do not
        // open/retire tickets, hook ticks or dismiss UI before version admission.
        if (_boundVersion is not null && _gameplay is null) return;
        string detected;
        try { detected = _gameVersionProvider.CaptureOnMainThread(); }
        catch (Exception error) when (NativeCompatibility.IsLinkageFailure(error))
        {
            BlockDependency(error);
            return;
        }
        if (_boundVersion == detected || (_boundVersion is null && detected == "unknown")) return;
        var admission = GameVersionAdmission.Evaluate(detected, _configuration.ApprovedTrialGameVersion);
        if (_boundVersion is not null)
        {
            Block(admission, $"DSP changed from {_boundVersion} to {detected}. Restart DSP to recheck compatibility.");
            return;
        }

        _boundVersion = detected;
        Activate(admission);
    }

    private GameCallResult<BridgeStatus> DecideTrial(GameVersionTrialRequest request)
    {
        var detected = _gameVersionProvider.CaptureOnMainThread();
        var error = _statusProvider.ConsumeDecision(request, detected, DateTimeOffset.UtcNow);
        if (error is not null) return GameCallResult<BridgeStatus>.Failed(error);

        var approve = request.Decision == "approve";
        if (approve)
        {
            try { NativeCompatibility.CheckTrialDependencies(); }
            catch (Exception exception) when (NativeCompatibility.IsLinkageFailure(exception))
            {
                BlockDependency(exception);
                return GameCallResult<BridgeStatus>.Failed(_statusProvider.GameplayBlocker()!);
            }
        }
        try { _configuration.SaveTrialVersion(approve ? detected : string.Empty); }
        catch (Exception exception)
        {
            _logger.LogError(exception);
            return GameCallResult<BridgeStatus>.Failed(BridgeError.Create(BridgeErrorCodes.BridgeNotReady,
                "Could not persist the trial decision. The current admission has not changed.", false,
                "Check BepInEx configuration access and query status before retrying."));
        }

        var admission = GameVersionAdmission.Evaluate(detected, _configuration.ApprovedTrialGameVersion);
        if (approve)
        {
            try { Activate(admission, dependenciesChecked: true); }
            catch (Exception exception)
            {
                _logger.LogError(exception);
                Block(admission, "Gameplay initialization failed. Inspect the Plugin log and restart DSP.");
            }
            if (_statusProvider.GameplayBlocker() is { } blocker) return GameCallResult<BridgeStatus>.Failed(blocker);
        }
        else
        {
            // Close the gate before releasing hooks and queued actions. Never
            // save, unload or replace the user's live world as part of revocation.
            _statusProvider.SetVersionOnMainThread(admission);
            StopGameplay();
        }
        return GameCallResult<BridgeStatus>.Succeeded(_statusProvider.Capture());
    }

    private void Activate(GameVersionAdmission admission, bool dependenciesChecked = false)
    {
        if (admission.Notice is not null) _logger.LogWarning(admission.Notice);
        if (admission.Allowed)
        {
            try
            {
                if (admission.IsTrial && !dependenciesChecked) NativeCompatibility.CheckTrialDependencies();
                _gameplay = new SpherewrightGameplay(_configuration, _logger, _identity, admission, _statusProvider);
                _pipeServer.BindGameplay(_gameplay);
            }
            catch (Exception error) when (NativeCompatibility.IsLinkageFailure(error))
            {
                BlockDependency(error);
                return;
            }
        }
        _statusProvider.SetVersionOnMainThread(admission);
    }

    private void BlockDependency(Exception error)
    {
        _boundVersion ??= "unknown";
        Block(GameVersionAdmission.Evaluate(_boundVersion, _configuration.ApprovedTrialGameVersion),
            NativeCompatibility.DescribeFailure(error));
        _logger.LogError(error);
    }

    private void Block(GameVersionAdmission admission, string reason)
    {
        _statusProvider.BlockOnMainThread(admission, reason);
        _logger.LogError(reason);
        StopGameplay();
    }

    private void StopGameplay()
    {
        var previous = _gameplay;
        _gameplay = null;
        previous?.Dispose();
    }

    public void Dispose()
    {
        _started = false;
        _gameplay?.Dispose();
        _decisions.Dispose();
        _pipeServer.Dispose();
        _descriptorPublisher.Dispose();
    }
}

internal sealed class SpherewrightGameplay : IDisposable
{
    private readonly SpherewrightConfiguration _configuration;
    private readonly ManualLogSource _logger;
    private readonly BridgeStatusSnapshotProvider _statusProvider;
    private readonly GameSessionTracker _sessionTracker;
    private readonly OverseerLogisticsProgressStore _overseerLogisticsProgressStore;
    private readonly ResearchResultAutoAcknowledger _researchResultAutoAcknowledger;
    internal BoundedMainThreadDispatcher Dispatcher { get; }
    internal GameStateReader GameStateReader { get; }
    internal GameplayJournalManager GameplayJournalManager { get; }
    internal NormalGameActionCoordinator NormalActionCoordinator { get; }
    internal TestWorldCoordinator TestWorldCoordinator { get; }
    internal UserSaveImportCoordinator UserSaveImportCoordinator { get; }
    internal OwnedWorldResumeCoordinator OwnedWorldResumeCoordinator { get; }
    internal FlightCheckpointReloadCoordinator FlightCheckpointReloadCoordinator { get; }
    private bool _pumpLogged;
    private GameLogic? _voyagerTickLogic;
    private Action? _voyagerTickHandler;
    private readonly int _unityThreadId = System.Threading.Thread.CurrentThread.ManagedThreadId;
    private bool _voyagerStopping;
    private bool _gameEndHooked;
    private GameLogic? _localPrePlayerLogic;
    private GameData? _localPrePlayerWorld;
    private ThreadManager? _localPrePlayerManager;
    private ThreadManager.TaskFunc? _localPrePlayerHandler;

    internal SpherewrightGameplay(SpherewrightConfiguration configuration, ManualLogSource logger,
        BridgeIdentity identity, GameVersionAdmission admission, BridgeStatusSnapshotProvider statusProvider)
    {
        _configuration = configuration;
        _logger = logger;
        _statusProvider = statusProvider;
        var gameVersion = admission.GameVersion;
        Dispatcher = new BoundedMainThreadDispatcher(configuration.MaxMainThreadQueue);
        var resumeTickets = new OwnedWorldResumeTicketStore(
            configuration.RuntimeDescriptorDirectory,
            identity.BridgeInstanceId,
            gameVersion,
            logger, admission);
        var flightCheckpoints = new FlightCheckpointStore(identity.BridgeInstanceId, gameVersion, logger, admission);
        _sessionTracker = new GameSessionTracker(
            configuration.AllowWrites,
            configuration.AllowUserSaveImport,
            gameVersion,
            resumeTickets,
            flightCheckpoints,
            logger);
        UserSaveImportCoordinator = new UserSaveImportCoordinator(
            configuration.AllowUserSaveImport,
            configuration.AllowWrites,
            configuration.PlanTokenLifetimeSeconds,
            configuration.IdempotencyRetentionMinutes,
            configuration.MaxIdempotencyEntriesPerSession,
            _sessionTracker);
        GameplayJournalManager = new GameplayJournalManager(
            configuration.RuntimeDescriptorDirectory,
            gameVersion,
            _sessionTracker,
            logger);
        _overseerLogisticsProgressStore = new OverseerLogisticsProgressStore(
            configuration.RuntimeDescriptorDirectory,
            gameVersion,
            _sessionTracker,
            logger,
            () =>
            {
                var journal = GameplayJournalManager.CaptureOnMainThread(_sessionTracker.SessionId);
                return journal.Success ? journal.Value : null;
            });
        GameStateReader = new GameStateReader(_sessionTracker, _overseerLogisticsProgressStore,
            new GovernorDeclarationStore(configuration.RuntimeDescriptorDirectory, gameVersion, _sessionTracker, logger));
        GameStateReader.VoyagerCheckpoints = flightCheckpoints;
        _sessionTracker.SetGameplayJournalCheckpointProvider(
            GameplayJournalManager.CaptureResumeCheckpointOnMainThread);
        _sessionTracker.SetQuiescentSurfaceJournalProvider(
            GameplayJournalManager.CaptureQuiescentSurfaceCheckpointOnMainThread);
        NormalActionCoordinator = new NormalGameActionCoordinator(
            configuration.PlanTokenLifetimeSeconds,
            configuration.IdempotencyRetentionMinutes,
            configuration.MaxIdempotencyEntriesPerSession,
            _sessionTracker,
            GameStateReader,
            flightCheckpoints,
            new BlueprintBuildStore(configuration.RuntimeDescriptorDirectory, gameVersion, _sessionTracker, logger, () =>
            {
                var journal = GameplayJournalManager.CaptureOnMainThread(_sessionTracker.SessionId);
                return journal.Success ? journal.Value : null;
            }, admission: admission));
        _researchResultAutoAcknowledger = new ResearchResultAutoAcknowledger(
            configuration.AutoAcknowledgeResearchResults,
            logger);
        _sessionTracker.SetRemoteResumeAdmissionGuard(NormalActionCoordinator.AdmitVerifiedVoyagerRemoteResumeOnMainThread,
            NormalActionCoordinator.PreflightVerifiedVoyagerRemoteResumeOnMainThread,
            NormalActionCoordinator.ObserveVerifiedRemoteResumeUniverseOnMainThread,
            NormalActionCoordinator.ContinueVerifiedRemoteInitializationOnMainThread);
        GameStateReader.MatchesActiveNavigation = NormalActionCoordinator.MatchesActiveNavigation;
        TestWorldCoordinator = new TestWorldCoordinator(
            configuration.AllowWrites,
            configuration.PlanTokenLifetimeSeconds,
            configuration.IdempotencyRetentionMinutes,
            configuration.MaxIdempotencyEntriesPerSession,
            _sessionTracker);
        OwnedWorldResumeCoordinator = new OwnedWorldResumeCoordinator(
            configuration.AllowWrites,
            configuration.PlanTokenLifetimeSeconds,
            configuration.IdempotencyRetentionMinutes,
            configuration.MaxIdempotencyEntriesPerSession,
            _sessionTracker,
            resumeTickets);
        FlightCheckpointReloadCoordinator = new FlightCheckpointReloadCoordinator(
            configuration.AllowWrites,
            configuration.PlanTokenLifetimeSeconds,
            configuration.IdempotencyRetentionMinutes,
            configuration.MaxIdempotencyEntriesPerSession,
            _sessionTracker,
            flightCheckpoints,
            NormalActionCoordinator);
        _sessionTracker.SetRemoteResumeLoadCompleteGuard(OnRemoteResumeNativeLoadComplete);
        NormalActionCoordinator.SetStoppedSpaceObserverProof(ProveStoppedSpaceObserver);
        GameMain.onGameEnded += OnNativeGameEnded;
        _gameEndHooked = true;
    }

    internal void PumpMainThread()
    {
        RefreshVoyagerNativeTickBinding();
        RefreshVoyagerLocalPrePlayerBinding();
        _sessionTracker.PumpRemoteResumeInitializationOnMainThread();
        _sessionTracker.UpdateOnMainThread();
        _statusProvider.UpdateGameLoadedOnMainThread(_sessionTracker.GameLoaded);
        GameplayJournalManager.UpdateOnMainThread();
        NormalActionCoordinator.UpdateOnMainThread();
        _sessionTracker.ObservePausedOwnedSaveOnMainThread();
        _researchResultAutoAcknowledger.UpdateOnMainThread();

        Dispatcher.Pump(
            _configuration.MaxRequestsPerFrame,
            TimeSpan.FromMilliseconds(_configuration.FrameBudgetMs));

        if (!_pumpLogged)
        {
            _pumpLogged = true;
            _logger.LogInfo("Spherewright main-thread pump active");
        }
    }

    public void Dispose()
    {
        StopVoyagerLocalPrePlayerControl();
        StopVoyagerNativeControl();
        if (_gameEndHooked)
        {
            GameMain.onGameEnded -= OnNativeGameEnded;
            _gameEndHooked = false;
        }
        _sessionTracker.Dispose();
        _overseerLogisticsProgressStore.Dispose();
        GameplayJournalManager.Dispose();
        Dispatcher.Dispose();
    }

    private void RefreshVoyagerNativeTickBinding()
    {
        var next = GameMain.isRunning ? GameMain.logic : null;
        if (ReferenceEquals(next, _voyagerTickLogic)) return;
        StopVoyagerNativeControl();
        _voyagerStopping = false;
        if (next is null) return;
        var captured = next;
        _voyagerTickHandler = () => OnVoyagerNativePlayerTick(captured);
        _voyagerTickLogic = captured;
        captured.onFactoryFrameBegin += _voyagerTickHandler;
    }

    private void OnVoyagerNativePlayerTick(GameLogic source)
    {
        if (_voyagerStopping || System.Threading.Thread.CurrentThread.ManagedThreadId != _unityThreadId
            || !ReferenceEquals(source, GameMain.logic) || !ReferenceEquals(source.data, GameMain.data)) return;
        // The event follows native Player.GameTick in each logic frame, including
        // multiple FixedUpdates in one rendered frame. Do not pump RPCs or save here.
        try
        {
            NormalActionCoordinator.VoyagerNativeTickAvailable = true;
            NormalActionCoordinator.VoyagerLastNativeTickObservedAtUtc = DateTimeOffset.UtcNow;
            NormalActionCoordinator.UpdateVoyagerNativeTickOnMainThread();
            NormalActionCoordinator.UpdateOrdinarySolidLandingNativeTickOnMainThread();
            NormalActionCoordinator.UpdateStructuredConstructionNativeTickOnMainThread();
        }
        catch (Exception exception)
        {
            // Never let our event subscriber interrupt native factory/game ticks.
            StopVoyagerNativeControl();
            LogVoyagerStopFailure(exception);
        }
    }

    private void OnNativeGameEnded()
    {
        StopVoyagerLocalPrePlayerControl();
        StopVoyagerNativeControl();
    }

    private string? OnRemoteResumeNativeLoadComplete()
    {
        if (!_gameEndHooked || System.Threading.Thread.CurrentThread.ManagedThreadId != _unityThreadId)
            return "remote_resume_loader_main_thread_unproved";
        RefreshVoyagerNativeTickBinding();
        RefreshVoyagerLocalPrePlayerBinding();
        var logic = GameMain.logic;
        var manager = logic?.threadController?.threadManager;
        if (logic is null || manager is null || _localPrePlayerHandler is null
            || !ReferenceEquals(logic, _localPrePlayerLogic) || !ReferenceEquals(GameMain.data, _localPrePlayerWorld)
            || !ReferenceEquals(manager, _localPrePlayerManager)
            || !NativeTaskObserverOrderGuard.HasNativeBeforeObserver(manager.OnTaskLogic, logic, typeof(GameLogic), _localPrePlayerHandler))
            return "remote_resume_loader_pre_player_binding_unproved";
        // Begin/InitLogic completed, but no Native601 has run in this callback.
        // Do not set Available, publish an idle owner, release leases or resave.
        _sessionTracker.UpdateOnMainThread();
        GameplayJournalManager.UpdateOnMainThread();
        return _sessionTracker.PreflightRemoteResumeBeforeFirstPlayerOnMainThread();
    }

    private bool ProveStoppedSpaceObserver()
    {
        if(!_gameEndHooked || System.Threading.Thread.CurrentThread.ManagedThreadId!=_unityThreadId)return false;
        RefreshVoyagerLocalPrePlayerBinding();
        var logic=GameMain.logic;var manager=logic?.threadController?.threadManager;
        return logic is not null && manager is not null && _localPrePlayerHandler is not null
            && ReferenceEquals(logic,_localPrePlayerLogic) && ReferenceEquals(GameMain.data,_localPrePlayerWorld)
            && ReferenceEquals(manager,_localPrePlayerManager)
            && NativeTaskObserverOrderGuard.HasNativeBeforeObserver(manager.OnTaskLogic,logic,typeof(GameLogic),_localPrePlayerHandler);
    }

    private void RefreshVoyagerLocalPrePlayerBinding()
    {
        var logic = GameMain.isRunning ? GameMain.logic : null;
        var manager = logic?.threadController?.threadManager;
        var world = GameMain.data;
        if (ReferenceEquals(logic, _localPrePlayerLogic) && ReferenceEquals(manager, _localPrePlayerManager)
            && ReferenceEquals(world, _localPrePlayerWorld) && logic is not null && manager is not null && _localPrePlayerHandler is not null)
        {
            if (NativeTaskObserverOrderGuard.HasNativeBeforeObserver(manager.OnTaskLogic, logic, typeof(GameLogic), _localPrePlayerHandler)) return;
            StopVoyagerLocalPrePlayerControl();
            return; // Lost/reordered Native authority is an interruption, never a fast-path success.
        }
        StopVoyagerLocalPrePlayerControl();
        // GameLogic.Init publishes its Native delegate first. Append only our
        // observer; never replace the Native callback or another subscriber.
        if (logic is null || manager is null || world is null || !ReferenceEquals(logic.data, world)
            || !NativeTaskObserverOrderGuard.HasUniqueNative(manager.OnTaskLogic, logic, typeof(GameLogic))) return;
        var source = logic; var sourceManager = manager; var sourceWorld = world;
        ThreadManager.TaskFunc? sourceObserver = null;
        sourceObserver = (task, ordinal, count) => OnVoyagerLocalPrePlayerTask(source, sourceManager, sourceWorld, sourceObserver!, task, ordinal);
        _localPrePlayerHandler = sourceObserver;
        _localPrePlayerLogic = source; _localPrePlayerManager = sourceManager; _localPrePlayerWorld = sourceWorld;
        manager.OnTaskLogic += _localPrePlayerHandler;
        if (!NativeTaskObserverOrderGuard.HasNativeBeforeObserver(manager.OnTaskLogic, source, typeof(GameLogic), _localPrePlayerHandler))
            StopVoyagerLocalPrePlayerControl();
    }

    private void OnVoyagerLocalPrePlayerTask(GameLogic logic, ThreadManager manager, GameData world,
        ThreadManager.TaskFunc sourceObserver, int task, int ordinal)
    {
        if ((task != (int)EGameLogicTask.UniverseSimulator && task != (int)EGameLogicTask.Physics
            && task != (int)EGameLogicTask.FactoryConstructionSystem && task!=601) || ordinal != -1) return;
        if (!ReferenceEquals(sourceObserver, _localPrePlayerHandler)) return; // A retired observer cannot borrow a newer binding's proof.
        if (System.Threading.Thread.CurrentThread.ManagedThreadId != _unityThreadId)
        { NormalActionCoordinator.VoyagerLocalPrePlayerTickAvailable = false; return; }
        // Native task501 Physics has returned. Ascending synchronized tasks put
        // the next601 Player after this observer, once per actual game tick,
        // including several logic ticks in a single rendered frame.
        try
        {
            if (!ReferenceEquals(GameMain.logic, logic) || !ReferenceEquals(GameMain.data, world)
                || !ReferenceEquals(logic.data, world) || !ReferenceEquals(logic.threadController?.threadManager, manager)
                || !ReferenceEquals(_localPrePlayerManager, manager) || _localPrePlayerHandler is null
                || !NativeTaskObserverOrderGuard.HasNativeBeforeObserver(manager.OnTaskLogic, logic, typeof(GameLogic), _localPrePlayerHandler))
            { StopVoyagerLocalPrePlayerControl(); return; }
            if(task==601)
            {
                NormalActionCoordinator.ObserveStoppedSpaceReturnPlayerTickOnMainThread();
                return;
            }
            if (task == (int)EGameLogicTask.UniverseSimulator)
            {
                // Native151 returned; this is not a501 observation or permission
                // to publish an owner/resave. FailurePause still pays this601.
                _sessionTracker.ObserveRemoteResumeUniverseOnMainThread();
                return;
            }
            if (task == (int)EGameLogicTask.FactoryConstructionSystem)
            {
                NormalActionCoordinator.ObserveStructuredConstructionNativeFactoryPassOnMainThread(world);
                return;
            }
            NormalActionCoordinator.VoyagerLocalPrePlayerTickAvailable = true;
            NormalActionCoordinator.VoyagerLocalPrePlayerObservedAtUtc = DateTimeOffset.UtcNow;
            _sessionTracker.GuardReturnOnlyTaskOnMainThread(DateTimeOffset.UtcNow);
            if (_sessionTracker.HasPendingRemoteResumeAdoption)
            {
                // Only this exact Native501 return may acknowledge the new idle
                // owner. Ordinary Update/poll cannot release its held evidence.
                _sessionTracker.UpdateOnMainThread();
                GameplayJournalManager.UpdateOnMainThread();
                if (!_sessionTracker.TryAdmitRemoteResumeOnMainThread()) return;
            }
            NormalActionCoordinator.UpdateStructuredConstructionPrePlayerTickOnMainThread();
            NormalActionCoordinator.UpdateVoyagerLocalPrePlayerTickOnMainThread();
            NormalActionCoordinator.UpdateStoppedSpaceReturnPrePlayerTickOnMainThread();
        }
        catch (Exception exception)
        {
            // Our observer must never interrupt Native's remaining tasks.
            try { StopVoyagerLocalPrePlayerControl(); } catch (Exception) { }
            LogVoyagerStopFailure(exception);
        }
    }

    private void StopVoyagerLocalPrePlayerControl()
    {
        NormalActionCoordinator.PauseStoppedSpaceReturnsOnObserverLoss();
        NormalActionCoordinator.VoyagerLocalPrePlayerTickAvailable = false;
        _sessionTracker.StopPendingRemoteFirstFrameOnMainThread();
        try
        {
            NormalActionCoordinator.StopStructuredConstructionForHostShutdownOnMainThread();
            NormalActionCoordinator.StopVoyagerLocalForHostShutdownOnMainThread();
        }
        catch (Exception exception) { LogVoyagerStopFailure(exception); }
        finally
        {
            if (_localPrePlayerManager is not null && _localPrePlayerHandler is not null)
                _localPrePlayerManager.OnTaskLogic -= _localPrePlayerHandler;
            _localPrePlayerLogic = null; _localPrePlayerManager = null; _localPrePlayerWorld = null; _localPrePlayerHandler = null;
        }
    }

    private void StopVoyagerNativeControl()
    {
        _voyagerStopping = true;
        // Original session/player/controller bindings must still exist when owned
        // commands are released. A command release is not proof of native exit.
        try
        {
            NormalActionCoordinator.StopStructuredConstructionForHostShutdownOnMainThread();
            NormalActionCoordinator.StopVoyagerForHostShutdownOnMainThread();
        }
        catch (Exception exception) { LogVoyagerStopFailure(exception); }
        finally
        {
            if (_voyagerTickLogic is not null && _voyagerTickHandler is not null)
                _voyagerTickLogic.onFactoryFrameBegin -= _voyagerTickHandler;
            _voyagerTickLogic = null;
            _voyagerTickHandler = null;
        }
    }

    private void LogVoyagerStopFailure(Exception exception)
    {
        try { _logger.LogError("Voyager control stopped after " + exception.GetType().Name + "; preserve the original action and checkpoint."); }
        catch (Exception) { /* A logging failure must not escape a native event subscriber. */ }
    }
}
