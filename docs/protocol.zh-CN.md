<a id="bridge-protocol"></a>
# Bridge 协议

[English](protocol.md) | [简体中文](protocol.zh-CN.md)

支持试跑的开发构建通过已认证的 `spherewright_get_status` 返回 `gameVersionStatus`（`supported`、`blocked` 或 `trial`）和可选的 `compatibilityNotice`。旧版插件可能不含这两个字段。未批准时游戏请求在分派前返回 `UNSUPPORTED_GAME_VERSION`，缺少必要接口可返回 `BRIDGE_NOT_READY`。状态查询只读。符合试跑条件时，`trialPrompt` 要求 Agent 主动询问并等待用户明确同意。`spherewright_decide_game_version_trial` 使用 `gameVersion`、`decision`（`approve` 或 `revoke`）、`trialDecisionToken`、`userConfirmedInConversation=true`。[批准和撤销](release-installation.zh-CN.md#手动批准新版-dsp-试跑)即时生效。一次性令牌绑定当前插件进程、精确版本和决定方向，十分钟后失效（`trialDecisionExpiresAtUtc`）。用户拒绝或未回答就停止。试跑批准不代表重新授权同意；精确过期主档 `29151→29659` 还需 fresh prepare 和之后针对 digest 的明确确认。

在受支持的 `0.10.35.29151` 或已批准且具备所需接口的精确试跑版本中，进入自有世界后，`get_session_state.performance` 于主线程复制游戏平滑后的当前和平均帧率、更新率、配置的 FPS 目标及垂直同步设置。接口不可用时可返回 `performanceWarning` 并停发可用于写入的配置哈希。其他版本、非自有世界、菜单会话或尚无正有限速率时返回 `null`；其他不可用速率也为 `null`。启用垂直同步时，配置的 FPS 目标不一定实际生效。这些计数在暂停时可能滞后，不代表完整选址帧耗或实际产量，也不会改变游戏设置或时间；游戏 tick 和墙钟应另行比较。

可逆的 `enable-session-vsync` 和 `disable-session-vsync` 配置模式绑定新鲜的 `performance.configurationStateHash`、当前自有会话和本地星球。设 `entityId=0`、`recipeId=0`，其他模式参数保持默认；核对准确的 `plannedSessionVSyncEnabled` 回显，再只提交一次令牌。这两种模式只更改当前游戏进程的原生控制器标志，不写入保存的玩家选项、配置 FPS 目标或模拟时间。原生控制器在后续帧应用设置；须读取原动作终态与新鲜性能状态，再分别测量帧率和实际 tick 吞吐。读取其他存档前应恢复原先观察到的标志；重新启动游戏会重新应用玩家持久选项。

受管采集指令在既有原生缺能宽限期后停止时，原动作返回 `failureKind=mecha_power_starved`。原终态仍为失败，并可能保留部分库存增量；该原因只供新鲜独立核销，不授权重放或推断成功。旧回执可以没有该原因。此源码变更不代表实机验收。

恢复进度扣账与恢复时窗授权均绑定准确、不可变的Journey。同一已加载会话后续正常新开的旅程使用自身的已耗、截止时间和总额，不能借用旧恢复的额外tick或时钟。原恢复旅程的受保护进度仍只守恒计入一次；进入返航专用任务后由任务时钟优先，进度扣账不被清除。同ID但限额被改动、账目倒退或owned世界/会话绑定破坏仍属未证明。落地补能预算失败现在通过`nativeFirstFailure`保留当次采样的首个失败谓词，仅供诊断，不构成动作准入或physical idle证明。

站内货物新增显式 `station-storage-to-player` 转移子集：当地已建2103/2104站、唯一现物且零增产点槽位、所选槽无在途订单、精确数量1..100、空手、普通建造交互范围及已证背包容量。原生 `StationComponent.TakeItem` 与 `StorageComponent.AddItemStacked` 在同一tick核对数量/增产点守恒；其余槽配置、站状态及背包物料必须不变。此手动UI操作不要求站点供电。prepare必须有 `stationCargoWithdrawal`，终态须有 `stationCargoWithdrawalReadback`；缺少同源回执不暴露token。后续正常机甲自动补给可能移动刚收到的燃料：保留即时原回执，再分别读背包/燃料舱，不重放转移。

新出航预览可显式提供 `maximumRoundTripWallSeconds`600..86400，作为与原游戏tick、物品、能源和返航储备独立的有限墙钟预算。未计划现场工作时不传则保留旧tick换算时钟；计划现场工作时按合计时长推导不超过24小时的有限时钟。返航继承原始/有效时钟。该值进入哈希及同源回显，并在新保护Journey记录中保持不可变；旧记录保留原序列化字节形状和两小时上限。现有确认式远端恢复方案已支持最多24小时有限窗；须在真实所有者授权内选择足够有限时间，经新鲜Native方案/摘要确认，不改旧时钟、不退还消耗。使用航线参数前应核对已安装构建的支持情况。

Lab 从原始启动请求计时，直到首笔真实游戏操作。2026-11-16 核定的 Ascension 恢复时限为 600 秒，优化目标为 120 秒。Lab 其他范围的默认上限为 300 秒。单次动作和充能另按各自限额执行。[Lab 时限依据](https://github.com/Arcueid77/Spherewright-Lab/blob/main/operations/standing-authority.md#proportionate-restrictions-2026-11-15--限制应当合理)

新出航预览还可选填 `plannedSurfaceWorkGameTicks`，范围为 0 至 5184000。它加入受保护旅程总时长，原去程及返程飞行上限不变；该值绑定航线哈希并在旅程记录中保持不可变，返航不能追加。未显式设置墙钟时，按现场工作量推导不超过 24 小时的有限时钟。填 0 保留旧航线哈希及存档记录形状；这只是时间预算，不会推进游戏，也不提供能源、物品或施工。 非零现场时长写入活动旅程后，需要匹配或更新的运行版本；只支持 108000 tick 的旧版本可能拒绝该记录，因此旅程关闭前保留匹配运行文件及完整备份。


0.7 开发线在 DSP `0.10.35.29151` 上使用 Bridge 协议 `1`。MCP 服务注册 78 个工具和 1 份 Markdown 指南资源。已发布的 0.6.0 说明保留该版本的发行记录。 [0.6.0 发行说明](release-notes/v0.6.0.zh-CN.md) · [安全模型](safety-model.zh-CN.md) · [Agent 指南](agent-playbook.zh-CN.md)

晋升 1.0.0 前，从最后一个通过验收的 0.7.x 归档和拟晋升的 1.0.0 归档分别采集 MCP 初始化、完整工具和资源目录及各资源内容，并比较两边的公共 Contracts 程序集。比较器先核对两端的源码戳、预期版本和证据 SHA-256，再对产品版本字段作归一化。其余初始化字段、工具和资源信息、公共契约类型及常量须零差异。行为兼容、存档与迁移另行验证。 [公共接口比较器](../scripts/compare-public-interface.ps1)

<a id="framing-and-authentication"></a>
## 帧与认证

`prepare_resume_owned_game` 的 `recoveryMode=authorize_remote_primary_recovery` 接受可选 `additionalVoyagerGameTicks`（默认0、最大5184000），请求在不可变原行程上限之上另行确认新增额度。准备响应回显 `additionalVoyagerGameTicks`、`originalJourneyMaximumGameTicks` 和 `effectiveJourneyMaximumGameTicks`；准确新增额度绑定既有披露/digest及持久授权。它不跨提案累加，原已耗时间和返航储备继续计费；其他请求模式拒绝非零新增额度。执行核验见 [Agent 指南](agent-playbook.zh-CN.md)。

每条 Pipe 消息由四字节小端有符号长度加 UTF-8 JSON 组成。负长度及超过 1 MiB 的负载在分配内存前拒绝；零长度帧进入 JSON 校验后拒绝。

每次连接先进行认证 `handshake`，携带当前用户保护的运行描述文件中的有效 `bridgeInstanceId` 与启动 token。凭据错误或认证前请求会关闭连接。Pipe 与描述文件凭据属于受保护传输细节，不是公共证据。

请求包含 `protocolVersion`、`messageType=request`、UUID `requestId`、可选 `sessionId`、`method` 与 `payload`。响应回显请求身份，带 `success` 和 `result` 或结构化 `error`。传输成功不等于原生校验通过、commit 接受或操作完成。须保留明确错误码、可重试性和失败阶段。

<a id="current-public-mcp-surface"></a>
## 当前公共 MCP 接口

显式 `prepare_resume_owned_game(recoveryMode=resume_return_only_task)` 将既有只返航任务绑定到准确当前固定 LastExit、受保护进度边界、主档、Journal 及仅作历史证明的原检查点。提供 `expectedRecoveryGameTick` 和 `recoveryScope=recover_and_return_only`；可选 `recoveryDeadlineUtc` 提出另获用户授权的最多3600秒窗口，省略则保留原有效窗口。不授 tick/资源、不充能、不回滚、不接受旧终态声明。Prepare 的 `returnOnlyContinuation` 回显原/剩余 tick 及原/有效期限，`newTicksGranted=false`、`newChargingProhibited=true`。Commit 仍须 fresh digest 确认、单次消费、完整 Native 控制接管、普通 Save 和健康新凭据。稳定暂停保全回执只证明准确存档进度，不授 Load 或 Resume。见[手册](agent-playbook.zh-CN.md#从当前存档续接既有只返航任务)。 已有明确授权覆盖同一范围时无需再次对话审批，准确 digest 和全部 Native 接管检查仍必需。MCP 对有期限与省略期限两条路径均核对专用只返航回显，并保留同次返回的首个不匹配事实。

显式 `prepare_resume_owned_game(recoveryMode=authorize_remote_primary_recovery)` 接受用户新授予的精确远端主档有限恢复窗口，不依赖旧自动操作凭据继续有效。证据版本2回显 `remotePrimaryRecoveryAuthorizationUsed` 及准确新期限/范围/充能上限、候选、本次舍弃 tick 数和 `conservedObservedProgressDebitGameTicks`。受保护的仅读档凭据将此前观察时间保留到正常退出后，不改变物理存档 minimum，也不授执行许可；历史观察未知则拒绝自动恢复，健康普通 Save 后不重复扣费。仍须独立 digest 确认、原 Journey/Journal/成功去程证明、持久消费及完整 Native 健康接管。舍弃进度不返还旅程时间，不改变普通 `open_saved_primary` 或宣称旧动作结果。见[手册](agent-playbook.zh-CN.md#远端主档的新有限恢复授权)。

指定可选地表目标时，具备原生启动及成功出航证明、无进度损失的远端保存是独立于已完成保存落地准入的来源。该来源要求`surfaceRecoveryExpectedSourceGameTick`与准确候选文件tick相等，并回显`successfulOutboundSurfaceSourceUsed=true`；两种来源不能同时声明。预期tick来自调用方观察，文件检查不能原生认证此前现场。准备与提交将其绑定到digest，保留原unknown结果，仍需既有Native151/501地表、能源、储备及接地闲置门。它不保存现场，也不授权回退。

仅该成功出航地表来源可显式使用 `restoreRenamedLastExitIdentity=true` 及 `expectedRenamedLastExitContentHash` 选择正常另存名后的固定 LastExit，不接受任意路径。计划披露前绑定完整文件哈希、调用方观察的准确 tick、原主档及原生创建/星系字段、Journey 和 Journal，并回显 `renamedLastExitIdentityRestorationPlanned` 与来源哈希。准确原生加载器回调核对加载的来源名称和 tick 后，在接管前于内存恢复原受管名称；单独的用户命名存档不受修改。本操作不修改或认证原 Move 结果。

公共 MCP 的 `prepare_resume_owned_game` 参数现默认 `open_saved_primary`。显式使用旧 `default` 模式的既有 wire 请求保留原行为；普通 MCP 读档请求不会被推断为继续旧任务。

同一请求的既有字段支持 `resume_home_primary_after_discard`。用于用户明确舍弃一个已停止、处于隔离的母星会话未存区间，并要求继续的情况。传 `acceptUnstoredProgressLoss=true`、已观察进度下限及受保护主档的精确 tick。完整同 Native 主档不能早于同世界的 LastExit。提交重新核实已结束的旅程、准确确认摘要并持久消费原凭据，随后验证原 Journal、普通重存和新归属会话。保留实际观察时间及历史动作结果。

普通读档使用 `prepare_resume_owned_game(recoveryMode=open_saved_primary)`：即使旧自动操作许可已过期，也核验精确完整的同 Native 主档、受保护归属双副本及原 Journal；原生加载完成后停在准确存档 tick，不续跑旧任务，不自动保存/充能/飞行。Prepare 回显 `opensSavedWorldOnly`、`previousAutomationRemainsStopped`、`newChargingProhibited`、`discardedUnstoredProgressGameTicks`。默认无损路径保持既有仅读档语义：不会把先前保留的 observed-progress floor 重算为本次新损失，也不授予执行权。设 `acceptUnstoredProgressLoss=true` 时，本次选择的受保护下限包括 ticket 最低 tick、保留的 `ObservedProgressGameTickFloor` 和匹配的固定 LastExit tick。`minimumRecoveryGameTick` 可等于该下限或披露更高的 owner 报告观察值，不能更低；Native 不独立认证该外部报告。`expectedRecoveryGameTick` 必须精确指向获准主档；有效下限和准确舍弃 tick 数会绑定到 prepared plan/digest，供所有者确认，并在 commit 时连同同一 ticket、主档与 Journal 证据重新核验；保留的floor继续用于之后的 Journey 计时。保留 fresh prepare/digest/确认、持久单次消费、完整文件租约及禁止回退来源；新签发的仅读档凭据可供以后再次打开存档，不能充当自动操作许可。成功且带精确损失确认的主档打开还可有条件地用 `continueAfterOpenedHome=true` 做一次普通 Save：仅当 ticket 持有与原 prepare/确认尝试、实际打开主档、准确 floor、未变化的同 Native LastExit 和 Journal 交叉绑定的持久 marker 才开放此路径。仍须 paused母星、原打开动作已终态、唯一 saved-open 隔离、无待处理 Native 工作及无活动/未知 Voyage 预算；Prepare 与 commit 都重新核验。Save 必须完整读回当前主档和原 paused tick，同时 LastExit 完全不变；新健康票继续保留损失历史。此前 `open_saved_primary` ticket 只有在原 Native 打开动作已持久记录成功终态（终态 tick 精确等于该票最低 tick）且原主档完整文件与内容指纹仍匹配时，才能进入此 marker 路径；回到空闲菜单后，须在同一主档上 fresh 重开并准确披露 floor/tick。终态或来源证明缺失时 fail-closed。此前 exact `open_saved_last_exit` ticket 的主档损失重开不包含在本轮 marker 升级内；初始非 saved-world-only 的隔离票仍使用既有精确损失授权规则。不会从 `ObservedProgressGameTickFloor` 推断 marker。此单次handoff不增tick/充能、不续旧任务也不重放动作。见[手册](agent-playbook.zh-CN.md#打开存档并保持旧自动任务停止)。

已完成成功返航后，所有者可仅在 `recoveryMode=open_saved_last_exit` 下显式传 `continueCompletedHomeSave=true`，并为最新固定 LastExit 提供完全相等的 `minimumRecoveryGameTick` / `expectedRecoveryGameTick`。计划必须回显 `completedHomeSaveContinuationUsed`、`completedHomeSaveJourneyId`、`completedHomeSaveCheckpointId`，以及三个不同的动作 ID：`completedHomeSaveOriginalFailedActionId`、`completedHomeSaveNativeContinuationActionId` 和 `completedHomeSaveReturnActionId`（成功的母星返航）。还须回显 `completedHomeSaveCheckpointGameTick`、`completedHomeSaveNativeHealthVerifiedGameTick`、`completedHomeSaveLastAttemptStartedGameTick`、`completedHomeSaveSuccessfulFlightGameTick`、`completedHomeSaveLastLandedGameTick`、`completedHomeSaveSourceFileFingerprint`、`completedHomeSaveSourceContentFingerprint`、准确 `candidateGameTick` 和 `confirmationDigest`。tick 顺序必须为 Native 健康验证 <= 返航尝试开始 <= 成功飞行 == 已落地。Native 接管及 Journal 核验后，此分支仅允许一次普通母星保存并按正常流程从 `home_awaiting_save` 闭合为 `completed`；不增加 tick，也不重放旧返航或其他历史动作。Prepare 仍须等待用户确认；提交须使用本次新计划 token、`userConfirmedInConversation=true` 和完全匹配的 `confirmationDigest`。

对于成功母星保存已持久闭环的 Journey，`continueClosedHomeSave=true` 是独立的单次保存续接。它只适用于 `recoveryMode=open_saved_last_exit`，与 `continueCompletedHomeSave` 互斥，并要求最新固定 LastExit 的 `minimumRecoveryGameTick` / `expectedRecoveryGameTick` 完全相等。普通 `open_saved_primary` 和未带标志的 `open_saved_last_exit` 仍只读打开存档：停止旧自动任务，不授权保存、飞行或充能。闭环续接绑定准确的已完成 Journey 和 Save、此前打开动作、返航 checkpoint、原健康票 minimum tick、连续 Journal、当前主档与固定 LastExit。tick 顺序必须为 checkpoint <= 已落地 <= 已完成 Save <= 原票 minimum <= 当前主档 <= LastExit；不会续发旧票，也不增加 tick 或充能。响应须同时回显 `completedHomeSaveContinuationUsed=true`（成功返航的谱系证明）和 `closedHomeSaveContinuationUsed=true`；响应标志不改变两个请求标志互斥的规则。Prepare 仍须等待确认并回显准确证明与 digest。Commit 须使用 fresh 单次计划 token、`userConfirmedInConversation=true` 和完全匹配的 `confirmationDigest`；证明缺失或不匹配时拒绝，不回退或重放。成功后只执行一次普通 Native 母星 Save，以刷新当前存档和健康重启凭据。Journey 仍保持 `completed`；历史 Save、checkpoint 和返航证据不改写。清除本次 saved-open 隔离，并只释放插件添加的暂停。

`prepare_resume_owned_game` 新增显式 `continue_completed_remote_last_exit` 和可选 `priorActionKnownTerminalCompleted`，要求独立当前上下文域及立即前驱消费双副本，继承不变的授权窗口/起点，禁止新充能，拒绝新期限/上限参数。成功终态是调用方声明，不是Native认证，不得替换失败/未知结果；须核独立prepare回显并确认准确digest。见[手册](agent-playbook.zh-CN.md#在原窗口内续接已成功的远端接管)。

Owned Save 准备支持可选 `preserveQuarantinedProgress`，默认 false。序列化请求要求匹配的 `preservesQuarantine`/`preservationGameTick` 回显及 fresh 暂停 owned 世界证明，不限定原隔离动作；普通 commit/幂等和其他阻塞均保留，不清隔离，不授予 Resume/Load。可选的 `BridgeError.nativeFirstFailure` 和动作结果 `nativeFirstFailure` 是有界、独立复制的首次判断证据，不是安全认证；未知值保留 null/unknown，未执行检查为 `not_reached`。见[手册](agent-playbook.zh-CN.md#隔离期间的暂停进度保全)。

```text
spherewright_get_status
spherewright_get_session_state
spherewright_get_player_state
spherewright_get_progression_state
spherewright_get_gameplay_journal
spherewright_get_local_star_system
spherewright_get_dyson_state
spherewright_get_voyager_star_catalog
spherewright_preview_voyager_route
spherewright_preview_same_session_surface_recovery
spherewright_get_recipe_catalog
spherewright_get_build_catalog
spherewright_get_foundry_plan
spherewright_get_governor_plan
spherewright_inspect_blueprint
spherewright_export_blueprint
spherewright_get_blueprint_builds
spherewright_prepare_blueprint_build
spherewright_commit_blueprint_build
spherewright_prepare_cancel_blueprint
spherewright_commit_cancel_blueprint
spherewright_get_power_summary
spherewright_get_overseer_diagnostic_bundle
spherewright_get_overseer_production
spherewright_get_overseer_summary
spherewright_get_action_result
spherewright_list_resource_nodes
spherewright_inspect_resource_node
spherewright_list_factory_entities
spherewright_inspect_factory_entity
spherewright_inspect_factory_component
spherewright_list_assemblers
spherewright_inspect_assembler
spherewright_prepare_new_game
spherewright_commit_new_game
spherewright_prepare_save_import
spherewright_commit_save_import
spherewright_prepare_move
spherewright_commit_move
spherewright_prepare_interplanetary_flight
spherewright_commit_interplanetary_flight
spherewright_prepare_voyager_flight
spherewright_commit_voyager_flight
spherewright_prepare_cancel_voyager_flight
spherewright_commit_cancel_voyager_flight
spherewright_prepare_harvest
spherewright_commit_harvest
spherewright_prepare_handcraft
spherewright_commit_handcraft
spherewright_prepare_select_research
spherewright_commit_select_research
spherewright_prepare_build
spherewright_commit_build
spherewright_prepare_dismantle
spherewright_commit_dismantle
spherewright_prepare_upgrade
spherewright_commit_upgrade
spherewright_prepare_configure_building
spherewright_commit_configure_building
spherewright_prepare_transfer
spherewright_commit_transfer
spherewright_prepare_logistics_station_fleet_transfer
spherewright_commit_logistics_station_fleet_transfer
spherewright_prepare_refuel
spherewright_commit_refuel
spherewright_prepare_supply_mecha_warpers
spherewright_commit_supply_mecha_warpers
spherewright_prepare_save
spherewright_commit_save
spherewright_prepare_return_to_main_menu
spherewright_commit_return_to_main_menu
spherewright_prepare_quarantine_reconciliation
spherewright_commit_quarantine_reconciliation
spherewright_prepare_resume_owned_game
spherewright_commit_resume_owned_game
spherewright_prepare_reload_flight_checkpoint
spherewright_commit_reload_flight_checkpoint
```

无需活动 Bridge 即可读取文本资源 `spherewright://agent/playbooks/opening-movement-v1`，游戏操作前必须阅读。逻辑内嵌名保持 `Spherewright.Mcp.agent-playbook.md`。发现工具不授予执行权限；历史沙盒基础产线方法不注册。

<a id="request-rules"></a>
## 可选本地观察与操作

已有工具保持默认行为。DSP 手动试跑仅解除精确版本门槛。固定槽位恢复仍持有只读文件租约，检查原生前缀、身份和全文件内容。超过 256 MiB 先拒绝。每个文件在 64 MiB 以内的校验预算为 2 秒，此后线性增加，到 256 MiB 为 4 秒。格式未知或校验超时仍会拦截。

- 实体与资源列表可同时传入有限的本地坐标 `centerX`、`centerY`、`centerZ` 和 `radius`。按直线距离计算，单位米，范围 `0 < radius <= 1000`。区域和 `warningsOnly` 参与游标绑定。告警包括非零 `warningSign` 或 `uncoveredConsumer=true`。`compact=true` 在插件端跳过完整哈希计算并只发送精简行，游标绑定返回模式。资源 `kind=vein-group` 返回 `veinGroups`、原生单位方向和 64 位余量，支持 `resourceType` 与常规分页。矿组编号不能用于矿点操作。
- 玩家 `includeNativePhysics` 默认开启。`groundItemRadius` 大于 0 且不超过 100 米时，返回本星球最多 64 堆已落地物品及截断标记，零表示不查询。`nativeNavigationTask` 说明原生导航状态。 读档时不自动中止。
- `spherewright_get_player_state` 可用 `includeNativePhysics=false` 跳过物理报告，或用 `groundItemRadius=30` 查看 30 米内已落地的物品。`ground-to-player` 一次拾取距离小于 50 米的一整堆。把 `pickupSelector` 作为 `storageEntityId`，把 `pickupHash` 作为 `expectedStorageStateHash`。编号会复用，请在 60 秒内使用最近一次查询。缺少拾取哈希、背包空间不足、沙土或被原生过滤器屏蔽时无法拾取。
- 仅在确实希望丢下物品时使用 `spherewright_prepare_transfer(direction=player-to-ground)`。设 `storageEntityId=0`，指定单个物品 ID 和同一背包格内的 1–100 件，不能超过一堆的上限，沙土除外。两个预期哈希都用同一次完整玩家 `stateHash`。核对 `handTransfer` 与 `handTransferReadback.pileCreated`。物品可能移动、过期或被拾走。需要取回时，等落地后重新调查。
- 设置或取消单个已建分流器的优先级时，先检查完整堆叠。调用 `spherewright_prepare_configure_building(mode=splitter-priority, recipeId=0)`，指定 `entityId`，用 `stack.stateHash` 作为 `expectedFactoryStateHash`。同时传入 `splitterInputSlot` 和 `splitterOutputSlot`，取 `nativeBeltIds` 的物理下标 0–3，传 -1 取消该侧优先级。用 `nativeInputBeltIds`、`nativeOutputBeltIds` 核对方向，两个列表顺序可能轮转。`filterItemId` 默认 0，正值须指定优先输出口。核对 `plannedSplitterPriority` 的传送带**对象 ID**。预设未消除、所选端口未连接或路径无法核实都会拦截。只提交一次，检查 `splitterPriorityReadback.cargoAndConnectionsPreserved`。
- 单格铺地基用 `spherewright_prepare_configure_building(mode=terrain-foundation, entityId=0, recipeId=0)`，给出本星球坐标 `terrainFoundationPosition`，用完整玩家 `stateHash` 作为 `expectedFactoryStateHash`。在影响范围外落地停稳。目标须在建造范围内，未涂装且空闲，备好一个已解锁的零增产点地基和足够沙土。默认遇矿拦截。确实需要埋矿才传 `buryVeins=true`，检查 `plannedTerrainFoundation` 的吸附格、带符号的耗沙量、影响半径和 `affectedVeins` 每一项。仅 `willBury=true` 的矿点会埋入地下，其他邻矿可能随地表升降。目标不符就停止。采矿机、植被、建筑、待建、未知原生接口或无法确认的预览均会拦截。只提交一次，核对 `terrainFoundationReadback` 中的扣料、`buriedVeinIds` 和 `veinAmountsPreserved`。埋藏的矿点不能直接采集。结果未知时禁止重放。
- 遇到 `nativeNavigationTask.matchesActiveAction=false`，先停止下达移动指令。若有 `cancelChallenge`，向玩家说明星球、目标和这可能是玩家自己的导航，主动询问是否停止这条路线。等玩家明确同意后，才可用同一会话、星球、观察到的 `stateHash` 和目标 X/Y/Z 调用 `spherewright_prepare_move`，将 `cancelChallenge` 填入 `cancelNavigationChallenge` 并设置 `userConfirmedInConversation=true`，省略其他移动选项。核对返回的确认码，仅提交一次 `spherewright_commit_move`，再读移动状态。重新查询或 90 秒过期后需重新确认。取消只调用游戏的 Abort，不强制下降。读档本身不授权取消。检查 `usesFlight` 和 `navigationStage`。若阶段、任务或输入变了须重新检查。成功取消后核对 `navigationCancellationReadback` 的原目标和 `nativeTaskCleared=true`，它不证明机甲已经落地。
- 在 `spherewright_prepare_transfer` 选 `tank-to-player` 或 `player-to-tank`，使用单个已建储液罐编号和完整 `stateHash`。每次 1 至 100 单位同种液体。取出时选偶数，取空最后一单位时可为奇数。放入时从一个背包格取料。关闭罐窗口、清空手持物、松开修饰键。液体双向转移和地面拾取都用完整玩家哈希，提交前核对 `handTransfer`，提交后检查 `handTransferReadback.conservationVerified`。目标变化、空间不足或无法验证堆叠时拦截。
- `spherewright_list_factory_entities` 可单独指定 `view`，不要混用精简模式或实体过滤。`production` 可附 `itemId`，返回原生 1、10、60 分钟产消计数、每分钟速率、窗口是否已满及背包数量。手搓可能只计入累计量。参考速率及仓库、物流站、传送带和其他设备的库存来自 `nativeUiCache`，可能过期或尚未初始化，即使为零也不能据此核算用料。 指定 `itemId` 可另读同一帧的 `selectedItemStock`，即使该物品尚无统计行也可用。分别统计仓库和储液罐、当地物流站槽位、传送带货物及玩家背包，排除在途货物、机器内部和分拣器持货。字段缺失或为空表示未知，原因见 `unavailableReasons`。每类最多 65,536 个槽位。传送带另限 64 条路径、32,768 格和 4,096 段，超出总量时仍可用 `view=belt-lines` 分页逐条检查。
- 指定 `itemId` 后，`selectedItemRateEstimate` 另按当前接网设备及配方估算每分钟产能和消耗，包含已使用的增产模式及已解锁的倍率。该值不扣除缺料、拥堵或电力不足的时间。实际吞吐看各时间窗口，统计界面参考值仍在 `nativeUiCache`。设备数据不足或实体池超过 65,536 个槽时，两项估算均为空，原因见 `unavailableReason`。
- 动作启动时若返回 `outcome_unknown`，保留原回执，禁止重放。查看 `failureKind` 和脱敏后的原因。升级失败还可看 `upgradeFailure.differences`。意外异常只公开安全的调用位置、异常类型和原因分类。
- `view=belt-lines` 分页查看本星球工厂，每页最多八条。每条 `line` 包含按运输顺序排列的传送带实体编号、路径长度、分类货物、输入输出路径及首尾外部连接。首次读取固定路径索引，货物按每条线路自己的观察时刻取样。缺少线路但返回 `unavailableReason` 表示状态未知。翻页保持相同视图和页大小。
- 用 `spherewright_prepare_build` 做只读选址时，传 `candidatePositions` 列表，含 1 至 16 个本地 `{x,y,z}` 坐标，选一种普通点建建筑或采矿机，可附朝向和模型。核对吸附位置、`nativeCondition`、碰撞、中心点供电覆盖和实际绑定的矿点。碰撞可能在原生检查前被拒绝。中心覆盖不保证最终接电。`placementPreview` 不返回令牌，选中后重新检查并单独准备精确建造。
- 要等本星球全部待建数量降到阈值，在 `spherewright_list_factory_entities` 传 `waitForPrebuildCountAtMost` 和 0 至 5000 的 `waitMilliseconds`。超时也要看 `prebuildCount` 和 `thresholdMet`，具体动作仍查原回执。
- 仅已审查的启动检查显示受限的阶段和原因。外部异常报告经过筛选的调用位置、类型及类别，省略原始路径、堆栈与外部错误正文。
- 普通建造、采集、补充机甲燃料、手搓、玩家与仓库间的转移可选 `workPlayerStateHash`，独立计算哈希，排除手搓进度、空闲无人机数量和待建待修数量。准备和提交仍绑定队列、库存、位置与建造能力。其他操作沿用原校验。
- 科研选择的 `removeQueued=true` 与置顶、暂停互斥。须证明只移除一项唯一的非队首科技，不连带移除依赖项，不改变队首。检查 `plannedRemovedTechId`、版本 1 队列回读、研究进度、材料与暂停状态。
- `product-to-player` 与 `player-to-lab-input` 需要完整玩家 `stateHash`、匹配的机器哈希、空手、旅程已结束、处于建造范围内且槽位唯一。仅这两个方向的 `expectedStorageStateHash` 可使用完整 `stateHash` 或本地详情的 `productionSlotStateHash`。后者只容许调用间的生产进度变化，仍绑定组件、模式、配方、运行状态、连接及所有缓冲数量与增产点。先在背包副本模拟。`productionSlot` 和 `productionSlotReadback` 分别用背包件数和槽位原始单位表示数量。一份科研矩阵为 3600 点，零头计入 100 件上限。原生取成品要求产物增产点为零。同帧验证数量、增产点、配方、进度与其他库存。
- 储液罐配置支持 `open-tank-input`、`close-tank-input`、`open-tank-output`、`close-tank-output`，使用 `recipeId=0` 和 `stack.stateHash`。计划绑定一个阀门与完整堆叠，`tankValveReadback` 证明同帧液量与增产点守恒。仅当原生身份、有限产物、全量回收空间均已验证，才允许拆除孤立 2306 水泵。
- `waitMilliseconds` 在首次读取后增加 0 至 5000 毫秒的 MCP 端轮询。超时不会改变动作状态。普通建造的 `builtEntities` 可带电网编号、供电比例和分拣器连接信息。用电设备电网编号为零表示未覆盖，缺失读数表示未知。`observedCoreEnergy` 与容量对应独立的观察时刻。启动失败用 `failureKind` 标明阶段，结果未知时仍隔离写入。

## 请求规则

受管存档、玩家、工厂读取要求活动 `sessionId`，绑定星球的请求还要求 `planetId`。普通地面操作限当前本地星球；飞行及停止飞行请求在太空过渡中保留各自约定的出发地绑定。实体检查额外允许明确选择当前受管恒星中已创建、身份验证的模拟驻留工厂，但从不创建或加载工厂。玩家读取仍使用当前 `localPlanetId`。

检查使用 `objectId`，正数为已建实体，负数为预建造。零、缺失及 `Int32.MinValue` 拒绝；其他工具的 `entityId` 或 `storageEntityId` 不能替代。未完成或过期分页不证明不存在。

修改 prepare 绑定当前会话、revision、`GameData`、操作、身份、参数、预算和要求的哈希域。Commit 使用短期 `planToken`、UUID `idempotencyKey` 及规定的会话、星球绑定。菜单创建与恢复有独立 schema。

`prepare_move.surfacePreview` 是请求最短表面弧最多64m的附加建议证据：最多65样本、最大1m间距及总计130次原生向下查询，沿用8704地面/16水面掩码。它不创建订单，不改玩家/能量字段或commit准入；超过64m为unavailable，partial、缺失或unavailable保持未知。即使采样完整，也不等于原生寻路、路线净空或Walk证明。

完整观察的岸线过水仍须无未知样本、精确已审目标，以及至少4m且至少`2*arrivalTolerance+1`米的末尾干地后缀；后缀每点要求有效地面/水面命中及有限 `groundBelowWaterMetres<=-0.1`。保持 `arrivalTolerance=1.5`、原有限预算及原action/key，不扩大失败目标容差重放。要求真实终态/Walk/低速/能量读回，并保留飞行岸线落地原有的连续600 tick地面低速门。水中间点、浅水终点或失败操作不是落地证明；失败停止该候选族，不另开路线或本地飞行。

| 证据 | 范围 |
| --- | --- |
| 玩家操作 `stateHash` | 新的正常操作玩家证据；可选 Move 漂移有独立限制 |
| 工厂 `stateHash` | 完整可变状态；storage-capacity 绑定此值 |
| `endpointStateHash` | 建造、升级、导出的身份、姿态、静态配置与连接；普通货物和进度可以变化 |
| 根 `configurationStateHash` | Sorter-filter 配置、拓扑及手持货物，不是通用静态拓扑 |
| 嵌套物流站配置哈希 | 仅用于规定的物流站模式 |
| `selectionStateHash` | 研究队列、当前科技、解锁、前置条件，排除自然上传进度 |
| 材料、评估、几何、提案哈希 | 各自声明的只读证据，不能替代状态哈希或令牌 |

`STALE_SESSION`、`SESSION_NOT_OWNED`、`STALE_STATE` 区分过期会话、所有权和状态。请求或哈希域错误可为 `INVALID_REQUEST`。模式证据缺失或战斗模式阻止游戏 commit；沙盒、资源设置保持显式，但不扩大能力。

列表使用有界不可变分页及不透明、绑定会话、星球、过滤器、分页大小的 cursor。保留采集 tick，读完一个快照；独立调用不是事务。禁止发布能力字段、原始请求、描述文件或私有路径。

`spherewright_get_player_state.constructionDrones` 保留既有计数（含 `total`），并新增五项可空观察：`nativeSpeedMetersPerSecond`（m/s）、`nativeEnergyPerMeterJoules`（J/m）、`nativeEjectEnergyJoules`（J）、`nativeRepairEnergyPerTickJoules`（J/Native tick）及 `nativePendingJumpTicks`（Native tick）。速度来自 `history.constructionDroneSpeed`，无人机能量设置来自 `Configs.freeMode`，修复项来自 `repairHpPerTick * repairEnergyCostPerHP`，待跳跃计数来自 `controller.actionWalk.jumpDelayTick`。单位沿 DSP29151 每游戏秒60个 Native tick 的体系；修复项是每 Native tick 能量，不是瓦。缺失、不可用、非有限或负值为 null，不是0；旧0.4载荷可缺少这些字段。这些条件观察只支持原地初估施工停止尾部必要预算，不是执行授权或完整 Native 几何证据；fresh prepare/commit、原返程/core/reserve、单 writer 及较新 primary 回滚保护均不变，不新增工具或放松执行守卫。

## 原生玩家物理只读观察

0.5 开发版的 `spherewright_get_player_state` 新增可空 `nativePhysics`，在游戏主线程复制当前 Unity 版本、物理步长、Rigidbody 设置及有界玩家碰撞体/材质参数。单位为秒、米、米/秒、两个重力向量的米/秒²及千克。`gravity` 是 Unity 重力，`nativeGravity` 另行记录控制器实际的 universal gravity（universal 坐标）；刚体及碰撞体事实使用当前已加载的本地 Unity 场景，比较向量方向前须显式变换坐标。碰撞体尺寸保留局部坐标系，并附复制的世界变换及缩放。结合读回的 `unityVersion` 解释 `simulationMode` 和各速度设置；设置值不证明模拟后的实际速度。`state=unavailable`、缺失字段或缺失材质均表示未知，旧载荷可以不含此快照。`safetyCertified` 始终为 false：观察到设置不等于证明接触后的总速度、连续干地区域或安全停止距离。此观察不推进物理模拟、不改变玩家、不替代 fresh prepare/commit、不进入现有玩家哈希域，也不自行授权有限能耗移动分支；适用的移动、飞行及储备门继续生效。

详细读取可另返回 `nativePhysics.autoSyncTransforms`、`groundContact`、`resumeGroundContactPreSync` 与 `resumeGroundContactPostSync`。地面接触观察保留 `state`/`reasonCode`、采集 tick/阶段、规定的 layer mask15873、trigger 策略、`checkSphereHit`、是否尝试/命中 sphere cast 及 `groundDistance`。缓存 Walk 着地/距离值明确标记 `cachedValuesAreObservationOnly=true`，不作为当前接触证明。 Native downcast 未命中后的缓存地距20只是20m搜索上界哨兵，不是实测地距；新 query 在实际 sphere hit 时返回 `groundDistance=0`、cast hit 时返回真实有限距离，cast miss 时距离为 null 并保留 `sphereCastHit=false`。未观测或异常仍为未知，不填 false 或零。命中碰撞体只披露类型/layer/trigger/enabled/active/default-scene 事实，不含名称、路径或 instance ID。同步前后观察仅属于同一次接管/session，失配即清空；缺失/unavailable 保持未知，每份接触快照均为 `safetyCertified=false`。此玩家读取只做 query，绝不调用 SyncTransforms、不积分物理或改变玩家状态，也不进入既有 v1 哈希。

详细本地地形生命周期观察可另返回 `nativePhysics.terrain`、`resumeTerrainPreFirstFrame`、`resumeTerrainPostUniverse` 及 `resumeGroundContactPostUniverse`。须保留真实阶段/session/接管归属和 unavailable；计划阶段不是已采集 Native 轮次。这些字段与保留的旧同步诊断不运行首帧、不授权重试、不改变 v1 哈希，也不确定此前地面检查失败的原因。新首帧路径不调用 SyncTransforms；现有 query/缓存值及安全证书的区分不变。

可选的 `nativePhysics.resumeNearSupportPreFirstFrame`、`resumeNearSupportPostUniverse` 及 `resumeNearSupportLatest` 是脱离原生引用的只读观察，描述精确当前 Native near-collider Vein/Vegetable 池支撑。保留采集阶段、查询完整性及未知值；`safetyCertified=false` 不变。cast 命中或足部 overlap 为0均不证明 Native sphere 接地或严格物理空闲；这些诊断不授执行权限，也不改变 v1 哈希。

每份近支撑快照还可含可空 `identity` 诊断；其中 `queriedHit` 单独描述实际 query 命中，与保留的支撑物区分。`sameManagedReference`、`sameUnityObject` 和 `sameNativeInstance` 是不同观察；最后一项只比较非零实例 ID 是否相等，不输出其值。几何相同不证明身份相同。保留 record/collider/pool cell/object pool/chain 的比较、`planetColliderDirty` 和 `observationReasonCode` 可在外层 `state=unavailable` 时保留。缺失观察仍为未知，明确 false 仍为 false；即使全部为 true，也不自行证明归属、接地、重建或失败原因，不授权重新绑定、重试或准入。`safetyCertified=false`、全部既有守卫及 v1 哈希保持；这些诊断不新增物理查询。

可空地形诊断 `rootHasParent`、`rootLocalPosition`、`rootLocalRotation`、`rootLocalScale` 与 `rootLocalToWorldMatrix` 复制当前根变换事实；矩阵为16个 float，按 row-major 排列。缺失/未知仍为未知。保留精确单位 `lossyScale` 旧路径；新增场景分支仅接受无父节点的根、精确本地/world 零位置/identity 旋转、通过 Native `Vector3` 近似单位比较的正均匀缩放 `S<1`、精确等于 `S` 的 world `lossyScale`，以及有限且精确为 `diag(S,S,S,1)` 的矩阵。绑定期间精确重核 `S`，变化即拒绝。足部/半径/场景/对象引用、能量、13tick及返程门仍全部必需；收缩不是距离或能量证明。这些只读诊断不进入 v1 哈希。

可空 `voyagerFlightReadback.firstLandingHandoff` 保留第一次同 tick 采集：`capturedAtGameTick`、`proved`、首个 `blockerCode`、`captureStage`/`captureExceptionType`、`terrain`/`groundContact`，以及可空 `coreEnergyJoules`/`loadedEnergyJoules`/`perNativeTickEnergyJoules`（P）。晚到读取不得覆盖首次采集。不可用观察仍为未知，复制的地形/接触快照保持 `safetyCertified=false`。这些诊断不进入 v1 哈希，不新增工具、不改变确认/恢复门，也不证明物理空闲或路线成功。

地形快照可保留原同次有界 overlap 查询的 `footHits`（至多257条）及可空 `footHitDetailsComplete`。未匹配当前 simulator 的 mesh 仍未分类，不能据此证明 foreign、ocean 或另一星球归属。深拷贝的精确引用及 Unity 相等计数只是观察，不能互换作归属证明；`uniqueSurfaceIndex` 仅在唯一精确当前 surface 匹配时从0开始。可另以有界 `registeredSimulatorCount`、`registeredTerrainOwnersComplete`、`registeredTerrainOwners`、`footCurrentSurfaceHitCount`、`footRegisteredSurfaceHitCount` 及 `footOverlapsCurrentOrRegisteredSurfaceOnly` 描述已注册 Native 地形，不暴露 Native ID 或资源。未知、重复、歧义、未就绪、错 world/star/slot 或截断证据仍拒绝。诊断列表完整或 Unity 相等不等于准入，已知 ocean/sphere 归属本身也不通过 terrain 足部门。原查询 `15873 | (1 << 31)` mask、trigger 策略及257结果上限保持；观察仍为深拷贝、`safetyCertified=false` 且不进入 v1 哈希，普通 layer9 观察不新增该 overlap 查询。旧 payload 可缺少这些观察，缺失仍为未知。

同一 `spherewright_get_player_state` 可返回可空 `nativeLocalControlEnergy`，无新 opt-in。`perNativeTickEnergyUpperJoules` 是每 Native tick 的条件能量上界 P（焦耳），须保留 `basis`、`costInputsProved`、`independentDebitsExcluded`、`independentDebitsBudgeted` 及 `blockers`。旧 `independentDebitsExcluded` 保持原零独立扣费排除含义及 v1 basis；有界 v2 basis `conditional_native_walk_drift_tick_upper_v2` 可改为报告 `independentDebitsBudgeted=true`：P 已包含 `independentEnergyPerNativeTickUpperJoules`，并分别披露 `shieldRechargeEnergyPerNativeTickUpperJoules` 与 `laserRechargeEnergyPerNativeTickUpperJoules` 贡献。不得再把这些含项加到 P；它们是条件数学上界，不是实际已支付量。`executionPremisesProved` 始终 false：此读取不证明执行权限，暂停世界仍明确带 blocker。缺失/未证保持未知，不能当零；该脱离原生引用的观察不进入既有 v1 哈希。生成下界 g 仍来自航线预览 `coreGenerationLowerBoundWatts`（瓦），比较净值前须显式统一单位。P/g 未知或净值非正均不保证进度；即使估算为正，也仅可披露 fresh 守卫下的有限尝试，不保证充能或飞行完成。

<a id="voyager-visibility-and-route-previews"></a>
## Voyager 可见信息与航线预览

原生补给方法 `spherewright_prepare_supply_mecha_warpers` / `spherewright_commit_supply_mecha_warpers` 映射到 `prepare_supply_mecha_warpers` / `commit_supply_mecha_warpers`。Prepare 使用 `PrepareSupplyMechaWarpersRequest`：当前受管 `sessionId` / `planetId`、完整玩家快照的新鲜 `expectedPlayerStateHash`、`count`（默认20）和 `stateHashVersion=1`。Count 必须等于 `min(20, fresh 包内 item1210 数量)>0`。受管玩家须存活、着地且空闲；原生舱须为单个空 `Filtered` 格，filter1210 / stack20，count/inc 为零且无禁用格。Prepare 绑定精确玩家/背包/舱身份、count/inc 与当前自动设置，不移动库存。

补给 commit 复用 `CommitNormalActionRequest` 与既有协调器，使用精确 `planToken` 和 UUID `idempotencyKey`；没有公开通用 `commit_normal_action`。它只调用一次 `Mecha.AutoReplenishWarper`，保持 `autoReplenishWarper`，不调用 `UseWarper`。查询原 action 的 `mechaWarperSupplyReadback`：背包/舱 count/inc、自动设置、可空 after 字段 / `actualStored` / `nativeReturnedSuccess`、`readbackComplete` 和 `conservationVerified`。这是后续正常消耗前的原生同步调用边界；缺失证明保持未知，已接受、超时或结果未知的调用不得换键重做。

`0.5` 只读工具 `spherewright_get_voyager_star_catalog` 和 `spherewright_preview_voyager_route` 分别映射 Bridge 方法 `get_voyager_star_catalog`、`preview_voyager_route`，均要求当前受管 session 和出发行星。它们观察原生探索可见性并计算有限航线预览；对许可视图，目录可沿正常星图路径请求 `StarData.RunScanningThread` / `PlanetData.RunScanThread`，可能生成合法可见扫描缓存，扫描未就绪仍保持未知。它不调用任意生成器，不创建远端工厂。这些读取不起飞、进入曲速、消耗燃料/翘曲器、保存、创建 checkpoint、读档或创建游戏 action。预览无 token，保持 `executable=false`；预算通过不代表飞行 commit 或实机验收。

目录输入为 `sessionId`、`planetId`、可选 `limit`（1–32 颗恒星，默认 16）及 `stateHashVersion`（1）。航线额外要求 `destinationPlanetId`、`expectedPlayerStateHash` 和 `expectedCatalogStateHash`；默认 `maximumFlightGameTicks=36000`、`returnReserveGameTicks=18000`、`minimumCoreEnergyRatio=0.8`、`extraWarperReserve=1`。飞行窗口为 7200–108000 游戏 tick，可另加计划现场工作时长，返程窗从飞行窗口中预留，去返程各须至少 3600 tick。核心比例须为 0.8–1.0 的有限值；额外翘曲器为 0–18 枚，在原生往返两枚之外预留。能量字段使用焦耳，功率使用瓦，距离明确分别给出米和光年；这些是保守预算边界，不是实测航时或消耗。

合法可见恒星标记可使用 `destinationPlanetId=0` 和明确 `destinationStarId`，其行星/资源仍保持未知。`maximumWarpGameTicksPerLeg` 默认1800，至少180且不能超过任一单程预留窗口；`maximumArrivalOffsetMeters` 须为100000–3000000有限值，默认3000000。仅恒星距离预算包含该偏移，明确可见行星使用实际已知距离。`budgetBasis=finite_native_warp_duration_and_explicit_return_recharge_v2` 将有限曲速时长与总飞行窗口分开预算。`requiresReturnCoreRecharge=true` 要求返程出发前 fresh 读回核心达到 `returnCoreEnergyMinimumJoules`，同时保留已装燃料/翘曲器储备；单程缓冲不证明之后能充电或落地。

预览可选非空 `journeyId` 选择精确受保护航程的回家单腿，并返回 `isReturnLeg=true`；目的地必须朝向原出发地。从原储备校核剩余单腿，包括一次原生进入曲速及 `extraWarperReserve`，不得要求再预留一轮母星至远端的新往返。不传 `journeyId` 则请求去程的往返预算；返程 prepare 同样须指定原 `journeyId`。

两结果均保持 `prepared=false`、`executable=false`、`commitAllowedNow=false`，不含 `planToken`；MCP 拒绝声称执行权限的响应。`resourceVisibility=unknown`、null `resources` 或 null `planets` 不能转成已观察空集合/零；`resourceSummaryComplete` 和 `scanReady` 限定证据范围，显式观察到零仍保留零。`budgetComputed=false` 表示数值预算不可用，不是零成本航线；`budgetBasis` 标明保守计算依据，`budgetSufficient` 与执行权限分开。须保留独立能量/科技/可见性/翘曲器检查及结构化 `blockers`。

已观察恒星/行星汇总声明 `resourceSummaryScope=remaining_veins_and_native_gas_oceans`，范围包括剩余矿脉及合法可见的原生气体/海洋来源。某矿脉行归零不能证明该物品在整个星系缺失；须检查所有相关行星的完整可见汇总及全部原生来源类型，该星系覆盖未知、不完整或截断都不能证明全系缺失。无关恒星目录条目被截断，不使已完整呈现的目标星系证据失效。`expectedPlayerStateHash` 绑定完整玩家快照的 `stateHash`，不是更窄的玩家 action 哈希域。

资源可见性及预算字段的未知必须保留。隐藏或未观察资源不等于缺失，主题潜在资源不是已勘探矿脉；“出发星系缺失资源”须有合法完整探索证据。使用 fresh 目录/玩家绑定及当前原生科技、单位、距离、核心/燃料、翘曲器消耗和去返程储备。不可用证据应报阻塞或未知，不能作为零消耗或剩余容量；航线预览不能证明目的地可以安全落地。

既有 flight/checkpoint 安全规则继续适用：取消、超时或断线后核销原 action，结果未知不得换键重放。飞行 checkpoint 只属于精确且符合条件的中断航程，成功到达或 primary 覆盖进度即退役，不得回滚较新主档已覆盖的进度。这些读取不授予恢复权限，也不执行跨星 commit；有限执行使用下述独立原生方法及 fresh prepare/commit/readback 门。

飞行 checkpoint ticket v2 复用受保护 `OwnedSaveRecoveryLease`，记录 `CheckpointFileFingerprint`，绑定完整文件及精确内嵌 owned 身份、原生版本、和平模式和保存 tick。Prepare 与 commit 均 fresh 重验，tick/mtime 相同不足以放行。Commit 持只读 lease 贯穿原生异步认领，最多五分钟，成功、失败、取消或 dispose 均释放。缺少此强证据的旧 v1 flight 票据拒绝使用，不会提升为新恢复权限；protected-primary 的确认/迁移门不变，也不声明已通过原生失败飞行验收。

原生 dispatch 前先登记原 action/key，并持久记录 `ReloadPending` / `ReloadActionId`。进入原生加载后抛异常时，保留原 accepted action 为 `outcome_unknown` 及其 source lease/expectation，只核销原 action，不得换键。持久 pending 阻止新 reload 和普通写入。成功须证明精确 checkpoint 已在不同于 dispatch 来源的新 session 中认领，旧 checkpoint 标志不足以证明完成。核销后票据标记 `recovered` 并保留原完成结果；再次 reload 须有新一次绑定航程失败。

<a id="bounded-voyager-execution-and-stop"></a>
## 有限 Voyager 执行与停止

开发方法 `prepare_voyager_flight` / `commit_voyager_flight` 复用既有行星间飞行协调器/checkpoint。Prepare 通过 `PrepareVoyagerFlightRequest`（`planetId`、`expectedRouteStateHash`、完整玩家快照的新鲜 `expectedPlayerStateHash`、`stateHashVersion=1`、可选 `journeyId`）绑定当前已审阅的一条航线及原生储备检查。空 `journeyId` 开始有限去程，返程必须指定同一受保护航程。Commit 使用 `CommitNormalActionRequest` 并明确要求 Voyager 模式；普通行星间 commit 明确要求普通模式且保留同星系守卫，两路由不能使用对方计划。

prepare/commit 时原生控制钩子必须在过去两秒内观察到 tick。以短于 30 秒控制租约的间隔查询原飞行 action；只有绑定原 action 的读取才续此租约。租约到期或原生 tick 中断会锁定停止请求。原生退出曲速与普通制动须在原定 1,800 tick／30 秒清理上限内收敛，暂停不延长墙钟期限，停止未获证明仍是未知。同进程检查点恢复计入加载前捕获的 source tick 之前的实际耗时；真实进程退出后若 source tick 未知，精确恢复会保守核销原航程全部剩余时间、标明保守计账，并禁止据此再开返程。原绝对期限与物料底线不变。

查询原 action 的 `voyagerFlightReadback`：`journeyId`、`phase`、起终点、可空所选/实际行星及实际恒星、原生曲速状态/命令、`entryAttempted`、`nativeExitObserved`、舱内/包内/已消耗翘曲器、焦耳储备、`flightDeadlineGameTick` 和 `journeyDeadlineUtc`。根 action 的 `planetId` 始终保留出发地，包括无本地行星时。到达可见恒星范围不证明落地；单程成功不等于完整往返/资源/物流/故障验收。跨 action/session 保留持久返程储备与绝对航程期限；Host 中断不使它们重置。

`prepare_cancel_voyager_flight` 使用 `PrepareCancelVoyagerFlightRequest`，绑定原飞行出发地 `planetId`、精确 `actionId` 和 `stateHashVersion=1`；`commit_cancel_voyager_flight` 使用同一提交合约。它在原航程锁存 `stopRequested`，不创建第二个移动 writer。查询原飞行，核原生退出曲速、刹停及真实终态；停止回执本身不证明飞行稳定或恢复完成。未知结果保留原 key/action；checkpoint reload 为独立受保护操作，不得回滚较新主档。

<a id="voyager-local-work-and-durable-structured-construction"></a>
去程报告 `flight_succeeded` 前，须通过与 `remote_landed` 闲置交接共用的完整严格谓词，仅有落地计数不足。除下述有界的核心单项落地补能等待外，任一条件未证时保留原 action 的失败/unknown 路径，并在 `voyagerFlightReadback.failureReason` 保留精确 predicate code，不以笼统到达结果覆盖细因。该要求约束新结果，不追改已记录的历史成功。`GameMain.Pause` 既不证明物理空闲或恢复完成，也不授予重载权限；checkpoint 恢复仍须独立受保护的 prepare/commit 及其适用确认门。

既有飞行仅在核心停止储备是唯一尚不足的准入项、所有独立前提与完整预算均已证明时，才可在落地交接前有限等待 Native 自然补能。600 tick 最低稳定门及原 7200 tick 接触上限保持，等待不重置任何一个时钟。每个真实 501 重核已核足的 2P 储备、精确场景/地面/成本/工作事实、原 journey/返程预算及 30 秒原 action 租约。只允许 Native GenerateEnergy 自然补能，不写能量、不承诺净增为正。飞行成功及 checkpoint 成功须经当前完整原 13P 闲置准入。其它变化、前提失败或原剩余时间不足均走原 action 停止/恢复路径，不换键或重放。`firstLandingHandoff` 仍保留首次尝试，可保持 `proved=false`；最终成功必须取得 fresh 当前完整验证。仅凭首次诊断为 false 不能认定最终失败，等待状态不授施工准入。

## Voyager 本地作业与持久结构化施工

原航程处于 `remote_landed` 时，本地例外绑定精确 owned 存档、Native 版本、session、world/player/controller/mecha 及实际已加载本地工厂。Fresh 站点配置、包/仓储或机队转移、补燃料及 Save 保留原生范围；Move/Harvest 与独立结构化施工路径还须在原返程窗口之前预留有限工作和停止时间，保留 loaded 返程能量底线及原生 `1+extraWarperReserve`。这些动作不重置航程期限，也不允许在母星写远端。返程核心充能是 fresh 起飞门，不要求每个本地动作始终满核心。

Move/Harvest 复用既有普通 RTS 动作并保留无水快路。有限能耗分支允许运行中有界 Walk/Drift，要求 fresh Native pre-player 钩子及精确 owned world/player/controller/mecha/本地工厂绑定；排队订单、手动输入/惯性、待跳跃、导航、快速旅行、曲速和 Fly 仍不支持。原生水平、推力及后台成本须覆盖有限工作窗与13个付费 Native 游戏停止 tick，含采矿与 RTS 减速同 tick 发生，且不侵入原核心/loaded 返程底线、原生翘曲器或返程时间。停止窗口以这 13 个付费游戏 tick 和开始停止时锁定的墙钟截止中先到者为准。Harvest 和旧 Move 路径使用 1 秒。通过地面接触间隙准入的 Move 要求原生物理步长为有限正数且不超过 0.25 秒。步长不超过 `1/60 + 0.000001` 秒时使用 1 秒，较大且合格的步长使用 `min(5, 1 + ceil(13 * fixedDeltaTime))` 秒。原 UTC 预算须在返航储备之外覆盖整段等待时间。随后读取的步长不重置墙钟截止。墙钟只限制这 13 个付费游戏 tick 的等待时间，原 action 和 journey 截止继续生效。本地 UTC/tick 期限及30秒原 action 租约的范围保持不变。此分支仅在有限能耗资格通过时替代原整球海洋排除门，不授予路线净空或连续干地区域证书。正常成功仍须实际干地 Walk 与真实 Native 零速度读回；RTS 归零、abort 订单或游戏暂停均不足。

成功远端落地后，同一原 journey 继续守护闲置能耗与原返程时钟，直至已预算的本地动作、受控施工或真实返航接管。失去闲置 Walk、成本或原返程时钟证据时，走精确 owned 绑定的 Pause/quarantine 分支；已成功的飞行或 Move 仍保留成功，后续闲置保护不改写其原结果。 Host 卸载或默认 Save 重载若丢失内存中的 landed-controller 绑定，不得静默重建资格；除非独立确认的精确票据绑定的 LastExit 续接证明新的独立 idle owner，否则只对同一 owned 世界 Pause/quarantine 并拒绝本地/结构化施工。保留 checkpoint 与确认门；普通路径支持同一 Host 内出航、本地作业和正常返航；物流保存恢复续运安排在回母星且 journey 闭合后，远端在途冷恢复尚未验证。

守卫失败、停止/尾返上限到期或调用者/Host 观察丢失时，有限能耗的失败保护仅在原 owned 绑定仍精确匹配时调用正常 GameMain.Pause。当前 LogicFrame 仍可能跑完 player 与无人机的一整个 tick，因此必须支付并保留该整 tick 的储备；只有后续 Native 游戏能耗/派发 tick 冻结。Pause 不证明物理空闲或尾返成功。保留未核销的 outcome_unknown、quarantine 及精确原 action/build/checkpoint，不自动恢复、Load 或重放；绝不暂停替换后的另一世界。Host 真正卸载时先暂停精确 owned 的受保护世界，再拆除钩子；普通 MCP 断线不卸载 DSP 内常驻 Plugin，租约检查继续。暂停不续原墙钟期限。新源码仍须完整 Plugin/回归、准确 SHA CI、Lab 锁/采用、冷部署及实机检查后才计运行信用；不新增公开工具或协议版本。

本地控制保留旧零独立扣费子集（护盾容量0或补能原已关闭，且激光未启用），并仅为护盾/激光补能费用提供已证明有界的替代路径。两条路径均仍要求旧弹仓为空、有效空选择且整个弹药仓 item/count/inc/filter0、真实 ROF/费用0，以及地面/太空 `fleetCount=0`：即**零配置机队槽位**，不是零活动船只。默认空弹药槽1可以通过；不会为符合条件而修改武器、补能或机队设置。Native 默认值、和平模式或当前满盾/满激光缓冲不证明零费用。复制器/科研队列须空闲，并以无输入及稳定性证据覆盖整个已预算包络内的生成与补能速度参数；未用完的原生科研物品 buffer 不必清空。

有界路径以全部已加载物品原型元数据的 fresh 安全超集、当前燃料选择、两张 Native inc 表的0..10索引及无原型回退值证明武器功率上界，防止正常换燃料逃出上界。未知、非有限、不稳定或不安全的转换/溢出算术均拒绝。每 tick 补能总上界 B 同时覆盖护盾与激光，不因缓冲当前已满或和平模式而减免；它在移动/工作消耗系数结算后相加，B 本身不乘 `energyConsumptionCoef`。这不证明本次子世界的实际费用，也不扩展到任意战斗支持。

既有有限原生施工适配器仅在后台预算已包含同一组捕获事实下的 B 时，才可显式采用相同有界补能证明；它核验预算覆盖关系，不重复计入 B。旧排除门仍为默认。生成/补能速度稳定性须覆盖完整已预算工作与无人机尾部加2tick；固定 Walk/锚点、实际抬高姿态距离、已证明的26m目标/28m无人机包络、原几何、核心/loaded/返程底线及未知/尾返门仍然适用。分拣器核算两个原生姿态，不另设固定16m地面跨度。

新的普通非叠层施工窗口按实际抬高目标距离核算，而不是一律按 28m 无人机包络计费。内部目标上界为实测距离向上取到 0.1m 后加 0.25m，最高 26m；无人机上界至少 10m，且比目标上界多 2m。原窗口内的 copied Native 每步使用同一上界，并将所选方案记录并纳入哈希。旧窗口保留原固定方案，叠层和单站证明继续使用各自方案。26m / 28m 是产品证明范围，并非游戏通用建造距离。源码测试、安装和实机建造分别核验。


既有 `prepare_build`/`commit_build` 可在原航程内绑定一个原生已验批次，包含同物品对象：2001传送带最多12个NEW对象，其余2301、2103、2104、2201、2202、2203、2205、2011或普通工厂主体2302、2303、2304、2305、2309、2101、2106、2211、2311、2312仍为1..8个。产品能力不增加调用方已批准材料额度，实际材料预算增量须有独立授权。保留原生矿机节点、姿态、科技、碰撞和连接校验。首版拒绝高架路径及带覆盖复用，要求固定 anchor 及实际抬高姿态距离、标准26m目标/28m无人机包络，或独立证明的单站包络；通用蓝图语法不增加矿机布局格式。原 action 只创建一次，持久保留写前记录、精确预建造至实体/组件/拓扑证据及一次全批实测材料扣除。各对象回执共享这次扣除，不能逐对象重复求和。

已付费现场恢复可识别准确行星站组件及有界正常本地物流机数量，不修改物流机或存储状态；原星际站恢复谓词不变。此源码合同本身不证明实机恢复或货物到达。

读取原 action/build 的 `constructionControl`：`executionKind=structured_native`、phase、禁发/物理空闲/绑定/anchor/储备证据、观察租约、有限尾部 tick/能量与停止原因。正常施工仍要求固定 hold anchor 处的 Walk；Drift 或锚损失立即停止新派发并走精确绑定的 Pause/unknown 分支，不证明无人机已尾返。fresh resume 保持原最多3600 tick/60秒工作窗，原 action 查询只续30秒 working 观察租约。已知的有限取消保留第一次清理时钟：安全空闲仍须关闭后跨过精确工厂真实 Native 施工轮次、原预发缓存清空及全部 owned 无人机真实空闲读回。守卫/租约/尾期失败使用上述失败保护，dispatchDisabled 或 Pause 均不能提供 physicalIdleVerified。

只有精确 pending 对象可通过既有 `prepare_blueprint_build`，以 `resumeBuildId` 和新进度/玩家哈希续接。不能替换批次或再次原生创建；原工作窗过期不得刷新。未知结果只核原 action/build，不启用无人机、不编造尾返/储备证明。已知完成仅在精确 owned hold 仍存在且用户未暂停/接管时，才能恢复原本启用的无人机设置。Host 退出记录 pending/interrupted，不虚构空闲或重载权限。

<a id="detail-only-belt-cargo-observation-04-development-slice"></a>
<a id="factory-cargo-material-and-fuel-observations"></a>
## 工厂、货物、材料与燃料观察

矩阵配方使用研究站，`list_assemblers` 不查询全部生产者。仅详情的 `sorterEndpoints` 给出最多 16 个原生槽位，或四个带虚拟朝向（`slot=-1`，占用未知）。已建连接、时序证据与计划放置几何是不同证明。

`beltCargo` 仅在详情出现，独立于 `buffers` 与既有操作哈希。`state=observed` 报告该 tick 接触所选段的唯一货物栈。相邻段可能重复同一栈，不能求和作为路径库存。读取最多验证 512 格及两侧各九格保护区，失败不返回部分总数。空段不证明整路空或零流量。

`spherewright_inspect_factory_component` 是当前本地星球上一个精确正数实体的独立只读详情，不改变 `spherewright_inspect_factory_entity` 及其哈希/序列化。本版支持精确物品 2030 流速监测器和 2401 原生地标标记，其他实体返回 `state=unsupported`。对监测器，组件 ID 与公开传送带对象 ID 分开。只有监测器池/实体归属准确、`targetBeltId` 与 `GetBeltConnectedToMonitor` 一致，再核对传送带池 ID、传送带实体 ID 及目标实体 `beltId` 后，才返回连接状态。原始正目标但任一引用损坏时为 `unavailable`，不是未连接。仅原生目标为零且原生回读也为零时才观察为未连接。`cargoFlowRaw`、`cargoSpeedRaw`（`GetCargoSpeed`）与 `totalCargoBytesRaw` 没有在此声明物理单位；单次读数不代表持续吞吐。物品 2401 是原生 `ItemProto.kMarkerId`。对该物品，`state=observed` 表示 `EntityData.markerId` 解析到星球工厂本地标记组件，其 `gid` 又解析到 `GalacticDigitalSystem.markerPool` 中的同一记录，且组件 ID、全局 ID、实体和 astro ID 一致。详情报告原生标记位置、图标、原始可见性/详情等级值、离线状态、电力、半径和高度，不返回用户填写的标记文字，也不推断实际可见或有效果。两类详情都是只读。正常建造 2030 时，原生附加组件回调可选择附近兼容传送带，但建造请求不会指定目标；应使用新鲜详情核验实际关联。本接口不执行放置或连接。

可选 `rearPickup` 观察开放路径尾部一个对齐包。`no_aligned_packet` 不等于空；`not_applicable` 表示闭路或非尾段。按物品排序的总量不是队列顺序。物流站不能跳过不需要的输入对齐包；输入 `storageIndex` 记录最后接收槽，不是固定过滤器。

`materialInventoryObjectIds` 在同一 tick、一个工厂中选择最多 256 个正数已建对象：带、仓储、储液罐、分拣器、制造台、采矿机、物流站及有燃料证据的普通火力或微型核聚变电站。上限为 64 路、总 32768 格、4096 路径成员；每路仍限 8192 格、512 带。每路只出现一次，包括选择范围外成员。订单、机队货物、已加载热量和电力缓冲不是物品库存。不支持研究站、电力节点或其他发电机。缺失或 unavailable 是未知，不是零。

`tankFluidCount` 是原生总液体物品数，包含显式零。Null 是未知，空 `buffers` 不是零；正数量液体缓冲标识同一库存，不是额外物资。

`fuelPowerState` 将缓冲物品、增产点和已加载燃料能量分开，二者物品 ID 可不同，零缓冲也可有余热。电力发电量单位为 J/t，绝非燃料库存；`isWorking=false` 不足以证明发电机停止。可选读取不改操作哈希，也不调用会修改能量的原生方法。

配方元数据增加热值、类型和可空 `acceptedAsMechaFuel`，要求原型与原生燃料表同时有证据。`fuelPowerProfile` 只提供有效普通 `2204/2211` 基础额定值，包括发电、耗燃料 J/t 与掩码，不表示实发电、燃料库存或持续供应。缺失是未知；未建或未供燃料的发电机不获建造电力信用。

<a id="research-and-journal"></a>
## 研究与 Journal

`autoManageResearchItems` 与 `mechaResearchItemBuffer` 用原生 3600 点等价值描述库存，与背包栈分开。正常研究管理可能保留矩阵或退回整件；余点永远不能向上取整。

`completionItemRewards` 是完整有序原型元数据（最多 32 条），不是交付证明。Null 为未知，`[]` 为观察到无奖励。保留重复条目，对账实际解锁 tick、背包和增产点、缓冲及容量。奖励不是制造或生产里程碑。

研究 prepare 使用 `expectedSelectionStateHash`。默认入队查原生前置条件。`prioritizeQueued=true` 仅通过 `SortTechQueue` 重排一个合格的非队首科技，保留其他槽位、进度、库存并返回即时 `researchQueueReadback`。终态表示重排，不是研究完成。

可选 `researchPaused=true` 通过原生 `PauseTechQueue` 暂停队列，`false` 通过 `ResumeTechQueue` 恢复。`techId` 绑定现有队首，使用新鲜 `expectedSelectionStateHash`。暂停控制与 `prioritizeQueued` 互斥，须核对可空 `plannedResearchPaused` 的准确方向及 `researchQueueReadbackVersion=1`。即时回读证明完整队列、科技进度及玩家材料保持一致，包括科研缓冲中的分数点。暂停控制计划的物品预算为空。原入队 hash 域保持，暂停控制使用 `CanonicalStateHash.Combine("research-pause-control-v1", sessionId, planetId, selectionStateHash, techId, researchPaused)`。[原生科研暂停](research/game-api-research-pause.zh-CN.md)

普通入队的 prepared 计划现在声明 `researchQueueReadbackVersion=1`；只有在同一游戏 tick 证明精确队尾追加/当前队首、科技进度、背包数量/inc/格占用、手持及燃料物品和原生机甲科研缓冲均保全后，才返回即时 `researchQueueReadback`。保全证明失败沿既有 unknown/隔离路径处理。能力标记缺失或为零表示旧版/未证明，要求此证据的调用方必须在 commit 前拒绝。动作 `expectedStateHash` 为 `CanonicalStateHash.Combine("select-research", sessionId, planetId, selectionStateHash, techId, false)`，不等于选择状态 hash。`itemBudget` 的 `research-consumption` 表示该等级原生总需求，不是入队扣料或剩余需求；`int.MaxValue` 可能是截断投影。入队后仍由正常游戏规则消耗材料和时间。commit 要求 UUID 幂等键，调用方自加的字符串前缀不构成 UUID。

远端旅程落地后，准备和提交还会检查拟形成的完整队列，活动队列只允许经核验的纯工厂配方科研或单个有界原生戴森纬度效果；不得有完成物品奖励，机甲缓冲及背包不得含队列输入。暂停队列在保持暂停时可保留缓冲点与奖励元数据。返航能源、翘曲器和有限时间检查保留，远端空闲期间继续复核同一工作条件。此路径不授权其他科研效果或机甲科研。

受管 Journal 分别报告首次手动、产线产出、科技与升级选择、跟踪边界、持久序号及持久化状态，不暴露原存档身份或路径。`attached_existing_save` 保留历史覆盖不完整；起始、有效版本与转换分开呈现。

<a id="overseer"></a>
## Overseer

生产读取接收 1–64 个唯一运行时物品及 1–16 分页大小，采集已创建受管工厂，使用自动原生 level-0 `total[0]/total[7]` 滚动 600 tick 计数，排除玩家与机甲累计输出。理论速率来自有界原生组件，不用 UI 缓存。

诊断保留直接生产者覆盖、总数、截断和有界真实上游追踪。短窗零产出一般要求完整周期。停止且有电的 `output_blocked` 例外使用下一批准入阈值，不是物理仓储容量：熔炼 `101-q`（`q≤100`）、制造 `9*q+1`、其他 `19*q+1`。速率、电力、容量未知时不合格，无诊断也不证明持续供给。

汇总区分发电、容量、需求、外送，并限制电力、物流、研究扫描：512 工厂、4096 电网、65536 发电机引用、4096 站槽、每站 64 存储槽、12000 科技。不创建或加载远端工厂，超限失败，不静默截断。

诊断包在一个主线程任务中采集生产和汇总，仅合并精确工厂、星球、标志、tick；schema `1`、`public_allowlist_v1` 不含凭据、存档身份或路径。专用不可变分页保留 60 秒。

`inspect_factory_entity.ownedRemoteLogisticsStation=true` 只选择一个已知正数物流站实体，要求精确、已存在、归属受管世界且驻留模拟的工厂，可位于另一恒星。读取不创建或加载工厂，不赋予远端写入范围；远端几何/材料选择、负数/预建造 ID 均拒绝。默认 false 保留现有读取范围，prepare/commit 仍要求玩家实际当前本地星球。

仅详情的 `logisticsStation.activeVessels` 最多复制32条原生 `workShipDatas`，带 `coverage=native_active_work_ship_data`、`complete`、`truncated`、可空原生工作船计数及明确的 `observed`/`partial`/`unavailable`/`not_applicable` 状态。缺失/不可用是未知，完整观察到零须单独区分。`shipIndex` 是真实船字段，不是会压缩的活动数组索引；`ownerGId/shipIndex/gene` 仅区分有限窗口的派遣观察，可能复用或回绕，不能作为跨保存的永久航次身份。`direction` 表示离开/返回归属站，不等于供货/取货；`t` 是阶段参数，不是全程进度或 ETA。白名单仅有货物/增产点、阶段/方向/t/速度/曲速/翘曲器标量，无运输船坐标或私有 `StateToken`。船移动、指纹变化、货物归零或一次到达均不证明原生交付、完整周期或持续开采供应；须结合精确端点、双边库存变化、真实采矿及消费，观察多个完整周期。这些观察不进入 action/configuration/fleet 哈希。

<a id="stocked-logistics-causal-boundary-04-development-slice"></a>
`stocked_logistics_boundary` 表示 `configured_route_supply_total` 范围有库存，不是所示源未预留库存或发货证明。真实物品路径、needs、订单和运载器进度仍必需。疑似物流阻塞要求连续 600 tick 无进展；变化、回滚、拓扑漂移或超过 3600 tick 缺口使基线失效。时间证据持久化成功后才能返回公共诊断。

<a id="foundry-material-draft-and-machine-site-preview"></a>
<a id="foundry-material-and-site-plans"></a>
## Foundry 材料与选址计划

Foundry 接收目标、速率、可选外部供给和显式配方、建筑选择，聚合需求为依赖阶段、机器成本、工作功率和副产物，基于满电且无增产。上限 64 阶段、16 层、256 机器。`material_plan` 始终 `executable=false`；机器成本不含物流、电力设施，确定性 `planHash` 不是状态哈希或令牌。

可选单个显式网格最多 32 机器、1–8 列、4–32 m 间距，原点距表面 10 m 内，放置在 64 m 切平面范围。原生吸附、保守碰撞两两间隙 0.5 m、原生放置和完整背包预算均适用。首先阻止的条件不是全部缺陷。评估哈希绑定计划、会话、revision、玩家、姿态、原生条件、预算，单独 tick 不参与。清晰网格不证明完整物流、持续供给或吞吐；电力针对返回吸附位置。

显式 `blueprint`、自由 `boundaryPorts` 则绑定精确阶段数量、有向物品流、全部显式成本与依赖。组合支持单输出 `2302–2305` 阶段、默认未禁格 `2101` 与非混合通道。不支持的副产物、仓储、混输布局拒绝或阻塞。读取保持不可执行。

<a id="foundry-native-transport-budget"></a>
### Foundry 原生运输预算

`transportBudget` 对每条内部及边界通道采用满电、单物品、无背压的额定带容量与基础 `2011/2012` 分拣器时序、跨度容量。未知额定值或堆叠 `2013` 阻止组合，不缩小普通蓝图数据支持。分配流可能低于需求，必须看 `internalFlowsRouted`、`canPrepare` 和 blockers。`transportCapacityVerified=false`，额定值不证明实交付或公平分流。

独立选址电力采集最多 256 计划对象、512 节点、256 电网、8192 消费者、2048 未分配消费者，预算既有 max(work,idle,current)、充电、外送、新覆盖消费者和计划负载；新增发电只计风机。歧义、边界几何或已有未完成预建造阻止可用性。未知不是零需求；当前满基础负载充足不证明持续燃料，也不是令牌。

<a id="governor-proposal-04-development-slice"></a>
<a id="governor-proposal"></a>
## Governor 提案

`governor_proposal` 为 `executable=false`、`balanced=false`。选择 1–32 本地精确对象，附端点、配方证据、目标速率、`0<tolerance≤0.5` 和 36000–216000 验证 tick。原生速率是星球计数，归属要求完整相关直接生产者。

`governor-source-v2` 绑定静态身份、姿态、拓扑、配方、加速、过滤、设置、电网，排除活货物、进度和供电比例。最多八个序列各保留三个独立非零窗口。周期为默认 600 或 3600；长周期读取已验证、六 tick 对齐的原生 level-1 环，排除不完整桶。源、会话、物品范围、周期变化或回滚、缺口使历史无效。`governor-measurement-binding-v3` 排除仅规划目标速率：不变来源重新定价保留历史，但新提案仍须写入前核对锁定。

需求、实产实耗、本地余量、缺口和所选缓冲变化分别保留。饥饿消耗是下限，产减耗不是库存变化。备选明确完整设备、仅机器、所选模块或全部显式对象成本；额定增益不是实测增益。

<a id="governor-explicit-parallel-construction-comparison"></a>
### Governor 显式并行建造比较

`parallelExpansionBlueprint` 在就绪稳定非零基线下，以目标减基线使用同一显式 Foundry 布局，绑定同采集会话、星球、tick、revision、代码、选址、玩家、意图、建造哈希和电力。`bounded_construction_ready_at_capture` 仅表示可新 prepare，绝不表示 executable 或 balanced。外部源与汇设施不计入，相同意图、哈希使用既有有限执行器。

<a id="governor-pre-execution-throughput-declaration"></a>
### Governor 执行前吞吐声明

`validationBaselineProposalHash` 在任何接受写入或源变化前、同 revision、3600 tick 内锁定服务端采集的就绪、健康、可归属提案。基线、目标、容差、时长、周期、配方规模变为不可变。每受管身份最多八个锁，受保护归档最多 64 KiB，发布要求刷盘原子持久化与 `declarationDurable=true`。不接受编辑归档或客户自填历史。

健康计划重启只有在覆盖锁时刻、相同受管身份、版本、Journal 连续，且已消耗 ticket 下限覆盖锁时才能恢复声明。隔离、检查点或锁前恢复不能制造资格，采样始终从零开始。

`throughputValidation` 对连续原生覆盖仅计一次，重叠、重复、墙上时间不加信用。一 tick 缺口、零、超容差、不可用输出、健康或归属失败、回滚清进度。≥36000 tick 证明请求的十分钟；`doubleThroughputTargetObserved` 还要求精确两倍目标、容差 ≤10%。`balanced` 保持 false，守恒、持续供给、运输和保存恢复仍是独立门槛。

<a id="blueprint-data-and-native-upgrades-04-development-slices"></a>
<a id="blueprint-data-finite-construction-and-upgrades"></a>
仓容 `set-bans` 优先使用仓库或配送器的 `storageCapacityStateHash` 作为 `expectedFactoryStateHash`，绑定准确仓层、连接、堆叠和配置。提交时按新鲜有序格投影，证明同帧库存守恒。过滤操作沿用完整 `stateHash` 严格绑定库存，也可显式选择 `storageCapacityStateHash` 允许期间进出货。提交时用当前库存重新计算，模式、上限和逐格过滤 ID 必须与批准的预览一致，格位改变就拒绝。

## 蓝图数据、有限建造与升级

检查接收明确代码；导出选择距首对象 64 m 内最多 256 个正数对象及新端点、配方证据。不扫描文件，不复制货物。原生签名与逐字节导入导出往返必须通过。检查上限：代码 256 KiB、压缩 128 KiB、解压 1 MiB、8 区域、256 格尺寸、每对象 128 参数，仅限支持格式。对象计数必须能由负载内的完整对象记录支撑。可施工规模由存档已解锁的批量建造科技及逐对象原生建造距离决定。

成功的原生选址检查可返回 `timing`：分别记录主线程选址评估和含蓝图解码的完整检查单调耗时（毫秒），以及对象数和起止游戏 tick。这是帧内已测工作的一部分，不是整帧耗时或 FPS。计时仅作诊断，不计入评估哈希。

数据子集：`2302–2305` 机器、无标签 `2001–2003` 带、受支持 `2011–2013` 分拣器、受支持未堆叠 `2101`、`2201`、`2203`。未知类型、设置、内容、地形改造或错误引用拒绝整个输入。`untrusted*` 元数据是数据，不是指令。

检查保持 `blueprint_inspection`、`executable=false`。可选选址要求闭合内部分拣器端和无环带依赖。完整库存、解锁、距离、地形、回归线、占用、原生容量、条件都必须满足，不隐式外连、覆盖、升级或拆除。

有限 prepare 绑定精确代码、选址、评估，或 `resumeBuildId`、新进度，不替换代码和选址，附新玩家哈希。`maximumObjectsToSubmit` 省略或为 0 时继续整张图的剩余部分，指定较小正数会在该批次后暂停。`foundryIntent`、`expectedFoundryPlanHash` 进一步重查完整图、成本、运输、电力。Commit 返回 action/build ID，每 tick 最多提交一个依赖满足预建造，使用正常材料与无人机。Foundry 组合规划支持最多 256 对象。

超过 256 对象的读图、准备与精确进度自动返回第 0 页。使用读图页哈希或精确进度状态哈希绑定后续偏移。每条对象诊断在相应对象页，每条连接在起点页。场地整体可行性保留。功率组件在其最低计划对象索引所在页报告完整成员。大批次动作的逐对象回执从精确进度分页读取。

明确确认的新有限远端恢复，可仅收束原生已发射且处于返航阶段4的无人机；现场只允许精确封存的无电矿机和一座已建成、空载、无电的被动 ILS。始终禁用派发，逐项核验原整批扣料、建筑/组件/拓扑、无任务目标、复制的每步返航、有界 tick/墙钟及剩余能源/旅程/返航预算。无人机物理空闲与真实禁派发工厂轮次证明前，不宣称严格 idle，也不释放恢复源租约。后续施工完成证明保留原失败、绑定丢失、动作、时钟和扣料，不重放旧工作或续期原施工窗口。静止施工保持已证明的无指令站位，不再反复下发原地 Move。

新的完整预算结构化批次，可经既有原生启动路径临时启用原本关闭的普通建设无人机，保留该原开关并在真实尾返结束后恢复。接续旧批次仍必须有该批自己的禁派发停止记录及真实工厂轮次屏障；缺少相关停止记录时拒绝。

首个原生宇宙 tick 前，原生地面检查未命中且完整脚边重叠为空时，可向下最多0.25米检测精确当前已载入、仍处于31层的地形网格。支撑快照记录实际 `castLayerMask`、`ownerType=current_terrain` 和仍为 false 的原生地面结果；沿原生正常31→9换层，重查同一网格、数组、位置、变换链及物理场景，不修改碰撞层或玩家状态。成功仍须通过既有8tick/2秒接触控制、能源/返航预算、真实151/501检查与严格物理空闲门；异属/混合命中、网格或位置变化及更大间隙均拒绝。

实际命中当前植被碰撞体时，若向下检测距离在 1 米内，且支撑面、原生活体及碰撞链均已观察，可允许一段有界的自然下落。真实地面和空闲检查通过前仍视为未接地；最多观察 32 个原生 tick 并使用相应墙钟时限。支撑变化、不支持的运动或原返航储备耗尽仍会结束本次尝试；不写入位置或速度。

仅对已封闭证明的原矿机、被动ILS及返航无人机现场，暂停注册已稳定而支撑仍不可查询时，可用精确当前已载入地形及原生修改后高度、与不变玩家半径相差最多0.5米的条件证明，允许恰好一个已预算的地形初始化帧。这不是物理支撑证明，该值仍为false。151后须有真实地面，或新绑定、真实命中精确当前9层地形的原生射线；后者仅允许既有接触控制器的已初始化地形子集，最多32原生tick/2秒、射线/下落最多0.5米、速度最多8米/秒，切向位移、输入、能源及返航门不变。501处真实原生地面与自有足部几何成立前，绝不发布idle；失败按已预算整tick余量暂停。玩家落地期间无人机始终禁派发、仅允许阶段4返航；三个真实工厂轮次站位稳定后，才在计算的返航量不超原剩余尾部预算时绑定该站位。不重置原施工锚点、工作时钟或tick/资源预算。

远端主档恢复准入失败后，仅精确owned、已完整载入且Journal已接续、稳定暂停、原失败及隔离仍匹配的世界，才可为正常原生退出保全释放源档/主档/Journal/证据文件租约。准入、写隔离、普通Save许可和原结果不变；仍在读档、未暂停、世界替换或动作不匹配时保留全部租约。正常退出后仍必须检查完整保存覆盖。仅在明确批准进度损失时，才可选择比主档新的精确当前LastExit，披露另行接受的未保存进度底线并完整计入消耗，绝不从无损请求推定回退授权。

这份明确接受的LastExit可以低于凭据所记录的更新进度minimum，但精确候选、声明底线及正数损失必须与绑定证据/摘要完全一致。不改写minimum，无损选择规则不变；保留最新完整退出档，不静默选择更旧主档。

无损 `authorize_remote_primary_recovery` 可用相等、非负的 `minimumRecoveryGameTick` 与 `expectedRecoveryGameTick` 明确披露更新的当前LastExit。仅当完整同owned/版本退出档精确匹配该截点、保存头时间与文件写入时间都晚于紧前消费、主档不更新、成对尝试/消费及Journal证据完整时，已消费的普通执行身份才可派生该截点的仅读档身份。不传截点仍沿用原精确minimum规则；不匹配、旧档、其他截点或不完整证据均拒绝。原记录/结果不变，仍须新的有限计划/摘要及原生准入，新tick和既耗全部计账。

逐对象状态：`not_submitted`、`submitting`、`pending_construction`、`completed`、`blocked`、`outcome_unknown`。批次成功暂停不等于全完成。受保护进度最多 4096 计划、64 MiB，创建前刷盘预写，之后持久化精确成本、身份、拓扑。汇总不提供新哈希；精确 build 读取先对账持久化新增完成才暴露。重启恢复回执而非令牌，只继续未提交工作。进行中的普通蓝图可用 `prepare_cancel_blueprint(pauseOnly=true)` 主动暂停，须核对 `plannedBlueprintPause=true`；默认取消也只停未来提交。两者均保留已有工作，待建无人机可继续完成；未知隔离写入。

升级通过 `DoUpgradeObject` 支持制造台更高档、仅在实时 Native ItemProto 证据确认时支持精确的 `2309→2317` 化工厂配对，以及 `2011→2012`。化工厂配对绝不从配方推断：Native 必须证明 `canUpgrade`、双方 `Upgrades` 相同、`IsUpgradeOf`、精确 `GetGradeItem`、目标档位更高、两端均为 assembler prefab 且都报告原生 `Chemical` recipe type，并且目标已解锁。fresh prepare 与 commit 都会重做这些检查；缺少或不匹配的 Native 证据就拒绝该配对。分拣器还要求两端真实连接、跨度、姿态、新配置和玩家状态。消耗完整新设备、返还旧设备，证明即时货物、增产点、拓扑、时序。制造台重置原生加工进度；基础分拣器按周期比例缩放。`upgradeReadback` 是即时证据，不是吞吐验收。未知升级在原动作结果中提供首个失败的 `upgradeFailure.stage`，以及最多八组有界字段差异（`field`、`expected`、`actual`）。原动作的派发和写入隔离规则继续适用。升级核销要求原进程内同帧派发和前后观测，并复核当前实体、货物、拓扑和背包。确证升级时完成原回执，确证未变更时记为 `action_failed`，证据不全时保留写入隔离。

普通移动将 `ordinaryMoveStateHash` 作为 `expectedPlayerStateHash`，升级使用 `upgradePlayerStateHash`。两者绑定动作所需玩家状态，手搓进度和背包变化不改变该绑定。动作绑定仍匹配时，两秒内也可使用最近一次公开观察的原玩家哈希。升级重新检查目标设备库存和退件空间，并串行处理冲突动作。被动漂移、步行预览及原生导航继续使用各自原有绑定。

<a id="new-belt-centre-occupancy-containment-04-development-slice"></a>
<a id="native-belt-routing-mode-04-development-slice"></a>
<a id="native-belts-and-endpoints"></a>
## 原生传送带与端点

保留完整原生点、占用和端点绑定。NEW 点不能静默覆盖已有对象。`belt_path_existing_overlap` 是拒绝，不允许省 ID。声明覆盖分别证明不移除、零成本锚点，保留在原生检查与创建中。

自由地面路线支持 `native_grid` 或显式 `native_geodesic`。Geodesic 允许自由 `2001–2003` 端点或精确 `2001` 双覆盖子集，不是自动寻路。要求所选路由、完整路径回显；路径不证明两个分拣器连接。

地面 `2001` 开路拼接绑定精确端点身份、哈希、不同完整空开路及终点空输入。源 `whole_path_native_rotation_v1`、终点 `empty_open_path_native_geometry_v1`、至少两个 NEW 和精确成本必须匹配。唯一带供源子集单独证明一个无电、无缓冲 `2301` 钛矿机及唯一双向输出；泛化的有电、有货、侧馈、预建造供给拒绝。完成保留旧几何、成员和边，仅声明接头例外。

物流站输出只有一条窄路线：从同一份新鲜的详细站点读取中提供 `sourcePortIndex` 与其 `NativePortStateHash`，并绑定一条现有 `2001` 传送带的 `expectedDestinationStateHash` 和 `destinationPortIndex=1`。读取会报告站点槽号、精确世界吸附姿态、Native 方向/连接、筛选器，以及 `prefabDesc.portPoses` 索引能否通过 `ReadObjectConn` 双向映射；映射不完整时标为 `unavailable`，绝不当成空闲。Prepare 和 commit 会固定并重新核对同一空闲端口、周边站点拓扑、站点/仓储配置、传送带输入和精确端点身份。完整 Native 路径、碰撞、占用及材料检查仍然必需。建造前源筛选器必须是 `storageIndex=0`，终态读回应保持为 0 且 `counter=0`，确保新带不会在动作之间排出默认或错误物品。只有终态回执成功后，才可通过单独的普通 `logistics-station-belt` 配置选择目标物品；配置仍要求输出端已连接且计数器为零。其他站点或端点分支不获得此例外。

<a id="explicit-free-to-free-elevated-grid-span-04-development-slice"></a>
### 显式自由端高架网格跨度

`native_elevated_grid`：普通 `2001`、显式 0–3 层且至少一端升高、每层 1.3333333 m、吸附端点三维直线距离 1.5–30 m、4–64 完整点、两端平坦点对、坡度 ≤0.5。30 m 不是折线长。其他模式带高度字段拒绝，缺省不等于显式零。

唯一绑定子集为精确空独立高架 `2001` 尾、新源 ID、哈希、起点、自由终点及完整旧路证明。保留精确不移除覆盖，3–63 NEW 仍查成本、占用。不允许终点复用、有供给或带货源、任意拼接、垂直抬升、删点或旧组件拍平回退。后续段使用实际终态读回 ID。

<a id="native-bounded-belt-inserter-attachments-04-development-slice"></a>
<a id="initial-sorter-filter-during-normal-construction-04-development-slice"></a>
### 分拣器连接

候选筛选先于原生放置：双设备朝向误差 <14°，触带 <11°。带与设备包括 5.5 m、3.499 网格单位上限；带与带为 5 m、3.2。最小跨度、碰撞、地形、距离、材料仍适用。公布的有界单带、双带插值保留 quarter-turn、折叠 <40° 种子门槛，不保证连接。

`nativeChecks` 是真实放置调用数，不同于候选检查。分开保留 `lastNativeRejection` 和 `lastPreNativeRejection`。零次表示放置未知。初始过滤要求受支持建造与回显，已有过滤使用配置。

<a id="explicit-local-geometry-cut-and-complete-read-only-route-04-development-slice"></a>
<a id="geometry-cuts-and-read-only-routes"></a>
### 几何切片与只读路线

显式几何最多 256 带符号 ID、64 地形点、1024 碰撞体，绑定完整 `factoryGeometryHash`。已建带要求 `native_runtime_belt_collider_world_bounds`，缺失为未知。须纳入扩展分拣器边界、预建造和走廊风险，不能只看中心。

`geometry.nativeBeltSegments` 读取最多 16 显式自由跨度，每段最多 64 点、总 1024、1.5–30 m、支持的显式层。要求完整有序 `read_only_native_belt_segment_points_v1` 回显及 `nativeConditionsChecked=false`、`executable=false`。失败无部分点，不检查占用或放置，不提供估算回退。

`beltEndpointPreview` 资格检查一个自由 NEW `2001` 跨度、最多两真实端点及普通 `2011/2012` 分拣器、过滤、quarter-turn。`beltRoutePreview` 绑定两真实端点、冻结几何、最多 12 显式段、弦长总 240 m、192 个不同 NEW 点，要求完整路径 stage 1 及全部带与两个分拣器联合检查。不隐式寻路、覆盖、裁剪或使用旧参数。

二者要求 `prepared=false`、`commitAllowedNow=false`、`executable=false`、精确请求、点、绑定、哈希、预算回显且无令牌。成功响应也可有 guard 或原生 blocker；未检查不是通过，检查失败是拒绝。MCP 不放行替换普通令牌或不完整旧组件回显。通过也仅证明捕获时有界几何、材料、原生条件，不证明未来 ID、建造、电力、持续供给或许可。

<a id="warehouse-capacity-and-reservation-configuration-04-development-slice"></a>
<a id="configuration-transfer-and-dismantle"></a>
## 配置、转移与拆除

`reverse-belt-path`通过准确带完整哈希绑定独立空基础带路径、无持货普通分拣器和1座集装机，范围上限64带/4096格。MCP核对`beltPathReversal`后暴露token。提交调用原生`UIBeltWindow.OnReverseButtonClick`，证明既有带实体、反向拓扑、其他集装机层及完整背包守恒，原同tick回读为`beltPathReversalReadback`。

Storage-capacity 在所选普通 `2101`/`2102` 层或通过其配送器选择的父层绑定完整状态，使用 `set-bans`、`lock-occupied`、`filter-empty-or-matching`、`clear-filters`。尾部禁格不冻结取出或 `TakeItem`。须证明投影过滤、数量、增产点、拓扑；紧凑缓冲不是原生格号。

Sorter-filter 绑定根配置及手持货物，支持无货 Returning 或普通 `2011/2012` Inserting。只改过滤、标记，已持货仍去相同目的地。已确认 inserter 的 null 读回表示无过滤，请求 `filterItemId=0` 清过滤；这不是清堵。

物流站 storage 通过 `SetStationStorage` 配置无未完成订单的槽位；已配置槽的数量和增产点均为零时可更换物品，同物品设置保留库存。belt 可选择或更换已连接且没有待处理端口货物的输出，带上原有货物保留；charge 采用精确原生范围、3 MW 步进。机队转移保留全部其他状态。转移移动真实库存，补燃料用 `AutoReplenishFuel` 和数量、增产点守恒，保存用内部主身份、`SaveCurrentGame`。

`player-to-assembler-input` 绑定准确本地制造台、当前配方输入及随身 1–100 个物品，以字节安全分批通过原生 `PlanetFactory.InsertInto` 转入。`expectedStorageStateHash` 优先使用设备实读的 `configurationStateHash`。原有完整 `stateHash` 在准备时仍匹配即可使用。提交重新核对方案中的配方、连接及缓冲等配置，允许原生加工进度继续推进。同 tick 回执核对背包扣减与输入增加等量、增产点及其他背包和设备物料保全。后续加工和自动运输另行观察。

`player-to-distributor-couriers` 接受物品 5003，数量是施工可达范围内一台已附着 2107 的准确原生补入量。`storageEntityId` 指配送器实体，`expectedStorageStateHash` 使用完整 `stack.stateHash`。版本 1 的 `distributorCourierSupply` 方案绑定堆叠、空闲与运行数量、容量和扣减量。提交调用一次原生 `PlanetFactory.EntityAutoReplenishIfNeeded`，并恢复原自动补充设置。`beforeTargetAmount` 和 `afterTargetAmount` 为前后空闲运输机数量，`itemDeltas` 记录等量背包扣减。提交同 tick 保全仓库存货、运行中的运输机和货物。

`logistics-distributor-storage-supply`、`logistics-distributor-storage-demand` 和 `logistics-distributor-storage-off` 绑定可达配送器的堆叠、原生仓间模式和准确筛选物品。供需模式要求已解锁的正数 `filterItemId`，关闭模式使用零。每次配置前，先用 `spherewright_inspect_factory_entity(objectId=entityId)` 检查目标 2107 本体；确认 `stack.selectedObjectId == entityId`、`stack.complete=true` 和 `stack.state=observed`，再使用同一次检查返回的 `stack.stateHash` 作为 `expectedFactoryStateHash`。即使配送器附着在宿主仓库上，也不得复用宿主仓库被选中时的堆叠哈希。使用 `recipeId=0`，其他参数保持默认。版本 1 的 `plannedDistributorStorageMode` 含 `playerModeBefore` 和 `playerModeAfter`。开通原生默认配送器时先切玩家模式到 `None`。筛选已预填时，只允许用相同物品开通仓间供应，并要求原仓只存该项、运输机为零、自动补机关闭且仓间角色为空。存在受影响的未结订单或配送器暂存货物时拒绝准备。此目标/哈希绑定说明不会放宽原有 Native 身份、新鲜 prepare、受影响订单或同 tick 保全门禁。同 tick 的 `beforeTargetAmount` 和 `afterTargetAmount` 为原生仓间模式，货物、库存和运输机保全。

现有机队转移支持无人机5001、运输船5002和原生站点翘曲器1210，数量1–100。翘曲器要求普通 ILS、原生运输船曲速科技、真实 `warperCount`/`warperCapacity`、存入零增产点物品及精确玩家/机队哈希；采集站、PLS、未知或已满容量均拒绝。同一原 action 证明背包/计数器双边变化及其他机队/存储/能量保留；不扩大远端写范围、不创造翘曲器，未知转移不得换键重放。

拆除支持公布的已建采矿机、普通 `2011/2012` 分拣器、孤立空默认 `2101`、空 `2001` 链头及单座 `2203` 风力涡轮机。仓储要求全部 30 格为空、默认、无堆叠、连接、缓存引用及完整有界扫描；带要求 ≤16 带、512 格、空开独立双向路、无外部、预建造、缓存引用，中段、相连尾、有货、高档拒绝。一次 `DoDismantleObject` 后必须证明消失、精确返还与增产点、幸存对象和拓扑保留。不提供任意删除、瞬拆、自动重建或直接修连接。

空仓扫描按原生实体、预建造、仓库、配送器及分拣器各池的游标检查，每池最多 16,384 槽。池结构不完整或游标越界时在受理前拒绝并列出实际游标。

<a id="protected-resume-and-import"></a>
风机回收绑定检查所得端点/玩家哈希和完整原生电网拓扑。`prepare_dismantle(previewOnly=true)` 返回仅供观察的 `windTurbineDismantle`，含发电容量损失、预计连通分量、受影响/断开供电连接的消费者实体及未满足条件。执行准备再次绑定完整拓扑。提交调用一次普通原生拆除，返回 `windTurbineDismantleReadback`，证明建筑物品精确回收、库存增产点、实体/预建造保全、预计电网成员及其他电网保全。有界范围为8192电力节点/消费者、1024电网槽、65536有向连接及131072实体/预建造槽，同时遵守原生拆网与电线重排容量。重建使用另外准备的普通建造操作。

## 受保护恢复与导入

远端 LastExit 续接的 Prepared 可选字段 `successfulFlightWitnessRetiredAtGameTick` 披露被主档进度覆盖后退役的成功出航 checkpoint。此字段只作历史来源证明：原成功 action/checkpoint/Journey/Journal 仍精确绑定，矛盾的失败/重载/退役事实即拒绝，完整固定 LastExit 仍须覆盖当前主档及票据最低 tick。退役记录包含在 fresh 证据承诺及确认 digest 中；不恢复 checkpoint 加载能力、不续授权或预算。

导入 prepare 绑定受限当前会话、revision 而不披露内容。只有之后明确回复才允许确认、边界声明与正常保存副本、接管；原始存档不能通过请求寻址。

恢复使用当前受保护 token。菜单 `gameLoaded=false` 正常，新 prepare 检查原生预加载、菜单、无 loader、精确源及 Journal，不加载。可用性本身不证明有效期或最终就绪。

既有远端隔离续接及其有界 V1–V3 来源开口仍使用 `recoveryMode=default`，普通 healthy/default 行为不变。下述独立命名的远端失败 LastExit 再授权不扩展这些来源代际。Fresh prepare 必须返回 `userConfirmationRequired=true`、精确票据绑定的 LastExit 的真实 `candidateGameTick`、`exactEmbeddedIdentityVerified=true` 及 `confirmationDigest`。执行方须有适用的明确所有者授权，并在 commit 前核本次 fresh 披露；commit 仍使用 `userConfirmedInConversation` 与匹配 digest。同类恢复的既有明确授权可以适用，无需重复相同询问；不能由此推导迁移、另一世界、原主档回滚或扩大范围的许可。

既有 `default` 窄提案可追加四个可选扁平参数：`recoveryDeadlineUtc`、固定 `recoveryScope=continue_original_finite_task`、`maximumChargeGameTicks`、`maximumChargeWallSeconds`。充能上限须为正且有界，最多18000 tick/300墙钟秒。Prepared 单列 `originalJourneyDeadlineUtc` 与 `effectiveRecoveryDeadlineUtc`，回显 scope/上限，并声明 `nativeChargeFeasibilityRequiresFreshCapture`，不承诺充能进度。所提有效 UTC 窗口不得超过原声明 UTC 跨度；凭据消费前绑定单一不可变提案、证据及适用明确授权下对本次新预览的确认；该授权须涵盖披露的期限与充能尝试。不得靠重键、更换 Host 或重建续期；原有效期、tick 最大值/已花值、返程预留及能量/翘曲器底线不变，普通 healthy/default 行为不变。

独立的 `recoveryMode=reauthorize_failed_remote_last_exit` 要求对本次披露的当前远端上下文有 fresh 明确所有者授权。`expectedRemoteRecoveryContextFingerprint` 须匹配下述八个独立提供值重新计算的期望承诺；Prepared 必须回显 `failedRemoteLastExitReauthorizationUsed=true` 及匹配的 `remoteRecoveryContextFingerprint`，否则 MCP 不发令牌。这不是 V4 来源开口或旧 grant 续期，必须保持 `priorFailedResumeProvenanceUsed=false`、`priorFailedResumeV2ProvenanceUsed=false` 及 `priorFailedResumeV3ProvenanceUsed=false`。原 action 已知终态失败仍是控制方核实后的事实断言，不是消费记录提供的 Native 持久结果。只接受 active 且未消耗的双凭据及直接两份固定记录，不追溯祖先。精确票据绑定 LastExit 的源 tick 须等于当前票据下界且严格晚于最近落地 tick，既包含原加1边界，也允许其后的有限本地 elapsed；已核销 tick 与成功 checkpoint tick 仍均等于该落地 tick。每个源减落地 tick 都须计入原预算；这不核销旧 unknown action，也不证明整个 journey 零推进。完整 checkpoint/primary/Journal 证据持只读租约，禁止较新主档回滚检查保持；成功 checkpoint 仅作证据，不作加载源。该模式复用相同四个扁平窗口参数及固定 scope；两项充能上限仍不超过18000 tick/300秒且不得超过直接前次提案。既有 UTC 跨度上限保持，披露的有效恢复 UTC 不修改原旅程 deadline，也不重置最大/已耗/返程 tick 或能量/翘曲器底线。适用明确授权及本次 fresh 披露/digest 仍必需。不新增工具，原 bootstrap、足部、自然首帧、strict13 及独立 fresh 返航核心门全部保持；仅源码实现不代表地面修复或重试许可。

可在离线调用公开 `VoyagerFailedRemoteReauthorizationPolicy.ContextFingerprint` 计算所有者独立提供的期望承诺，domain 为 `voyager-zero-progress-remote-context-v1`。八个参数顺序固定如下：

1. `journeyJson`：精确 Native journey 记录 JSON。
2. `checkpointJson`：精确 Native checkpoint 记录 JSON。
3. `checkpointNativeFingerprint`：完整 checkpoint Native 存档指纹。
4. `primaryFingerprint`：完整受保护 primary 指纹。
5. `sourceTick`：经验证的源 Native 存档 tick。
6. `primaryTick`：经验证的受保护 primary Native 存档 tick。
7. `journalCheckpointJson`：票据 Journal checkpoint 的精确 Native JSON。
8. `validatedJournalHash`：完整连续性验证 Journal 文本的 `HashToken`，即其 UTF-8 文本的 SHA-256，表示为64个小写十六进制字符，不带 `sha256:` 前缀。

这些值须来自所有者在预览前独立保护的基线。记录 JSON 字符串须保留已安装 Native `PluginJson.Serialize` 的原输出及数值词元；不得在桌面解析/重渲染、归一化浮点数，或以只有 header/metadata 的证据替代任一完整文件指纹。Journal 须保留 Native 识别 BOM 后读取的全部已验证文本及空白/行尾，不得解析后重新序列化再哈希。公开 Core 函数返回带 `sha256:` 前缀的承诺，不依赖 Lab helper；它只计算确定性数据绑定，不验证或签发所有者身份、授权或 Native 失败证书。租约、身份/版本及实机门仍由 coordinator 独立验证。本次预览的 Plugin 计算回显本身不能充当所有者独立 expected 基线；独立证据缺失仍为未知并阻止该模式。

接地起步的活动 Move 可在接触缺口期间保留原订单，原工作时段、移动进度检查和动作期限继续生效。每个 Native tick 核对非接地条件，并为当前 tick 与既有停止尾部预留能源。新鲜 sphere 命中且实际/帧均为 Walk 时清除缺口；Drift 不代表空闲或到达。订单停止时仍执行原物理停稳检查。此行为不延长旅程或返程储备。

独立的旧本地 Move 未知结果兼容输入仅用于 `recoveryMode=default` 及旧源码组件组 `12e6dfcaaae923c844cc3ae0c2b66c185537b93a`。`legacyLocalMoveUnknownEvidenceJson` 与 `expectedLegacyLocalMoveUnknownEvidenceHash` 须同时提供或同时省略。哈希为精确不可变、严格 UTF-8 编码 JSON 字节的 SHA-256，以无前缀64位小写 hex 表示；整个 carrier 最多64KiB，不接受文件路径。外层对象精确八字段：`sourceProductSha`（该兼容组件组）、`captureAttested`（true）、`actionResponseJson`、`sessionResponseJson`、`ticketSha256`、`journeySha256`、`checkpointSha256`、`journalSha256`。两个响应字符串保留受保护原公开 `success=true`/`result` 响应文本，不用 readback 投影；必要字段核类型，正常 DTO 附加字段仍可保留，重复 JSON 属性拒绝。四项哈希绑定完整原文件字节；票据双副本须字节相同，Journal 哈希包含原文件全部 BOM、空白及行尾。

旧源码版本、动作种类与失败原因由调用方根据原采集作事实断言：仅终态 `move`、`outcome_unknown` 且 `voyager_local_native_tail_unproved` 可用。哈希或附带原响应都不认证历史 Native 动作结果或已安装版本。Prepared 须回显 `legacyLocalMoveUnknownProvenanceUsed=true`、精确 `legacyLocalMoveUnknownEvidenceHash`、`legacyLocalMoveUnknownKindCallerAttested=true`、`nativeOriginalOutcomeProved=false`，并明确披露这一信任边界。此前失败来源/终态失败及远端再授权回显仍为 false；本输入不得与这些来源输入、verified-newer 或 autosave 模式混用。MCP 不向不支持或不匹配的预览发令牌。Commit 复用原不可变 Native plan token 及匹配 confirmation digest；适用明确授权须涵盖当前披露。

Native 独立核当前精确隔离 action/票据、源 session、同 owned 身份/版本、完整 fresh 票据绑定 LastExit、当前 primary、成功去程 checkpoint/journey 及连续 Journal，并持只读租约；源进程须已正常结束，加载前先持久消费凭据。Commit 重新打开并核全绑定及 carrier 哈希。原 Move 仍为 unknown，不伪造 known-failed/settled 结果、不重放、不改 journey 活动 action、不加载成功 checkpoint。任何有限恢复窗口提案仍保原 tick/已花/返程/能量/翘曲器上限及单独披露的有效 UTC，不续已关闭调用方窗口。既有首帧/接触/scene/2P/strict13 门仍全部必需；此来源输入不保证地面准入或恢复成功。

单次旧来源兼容开口可同时提供 `priorConsumedResumeToken`、`priorSourceFingerprint` 及可空 `priorActionKnownTerminalFailed`，或三者全不提供；仅适用于此 `default` 窄分支与当前隔离。`true` 表示控制方已核精确原公开恢复 action 为终态失败且非未知；消费记录不是 Native 持久动作终态，未知绝不能作此断言。两份固定消费/授权副本须在只读租约下相符、每份不超过64KiB，具完整原版本授权、匹配的 journey/checkpoint/Journal/当前主档来源与同一 source tick，并保留全部禁止较新主档回滚检查。旧不可变提案与 prior 指纹只用于打开旧 v1 证据指纹，不执行旧提案/action，也不复用其预算。Fresh Prepared 须回显 `priorFailedResumeProvenanceUsed=true` 和 `priorActionTerminalFailureAttested=true`，原确认/digest 门保持；回显缺失或被忽略则阻止兼容。新提案须有当前适用授权；新授权记录标记本次 hop；原三参数路径仍拒绝已标记前驱。原最大/已花/返程 tick 与能量/翘曲器储备不重置，直接路径及普通 v1 路径不变。token/指纹实际值与记录 JSON 留在保护区。

显式 V2 前驱开口还要求非空 `priorLegacySourceFingerprint` 与原三个字段齐备。`priorSourceFingerprint` 指向直接前驱源，新字段指向它更旧的 legacy 祖先。四份固定有界记录均持租约：直接前驱一对与旧祖先一对，各对内字节相同、每份不超过64KiB，旧祖先不得有兼容标记。当前隔离须匹配公开已知终态失败的前驱 action 及控制方断言；两层来源均须在同一 source tick 打开精确 route/checkpoint/Journal/完整源/当前主档证据，并保留禁止较新主档回滚及全部原预算检查。Prepared 除原来源/终态断言回显外，还须返回 `priorFailedResumeV2ProvenanceUsed=true`；必需回显缺失或 false 时，MCP 不发令牌。新指纹域绑定全部证据，不改变 v1 玩家哈希。后继不能再作 V2 前驱，因为其祖先已带标记；此有限开口不是任意链、旧动作重放、推进 tick 或续预算。不提供新字段时，原三参数行为不变。

显式 V3 零进度来源开口还要求非空 `priorIntermediateSourceFingerprint`、全部原 prior 字段及已知终态失败断言。`priorSourceFingerprint` 是最新前驱源，`priorIntermediateSourceFingerprint` 是中间源，`priorLegacySourceFingerprint` 是最旧 legacy 源。六份固定有界记录持租约，组成三对字节相同副本及三个精确证据开口，最旧祖先未带标记。当前隔离须匹配精确失败前驱 action；三层 route/checkpoint/Journal/完整源/当前主档 witness、零进度/source-tick、禁止较新主档回滚检查及原预算均须成立。Prepared 必须返回 `priorFailedResumeV3ProvenanceUsed=true`，原来源、V2 及终态断言回显也均须 true；V3 acknowledgement 缺失/false 时 MCP 不发令牌。新域绑定全部三层 witness；后继不能再作 V3 前驱，第四代拒绝。新输入为空时保留 v1/V2 行为。证据开口本身不推进 tick，获准自然首帧须另受守卫并计费；不授予旧动作重放、未知断言、任意链、重开已耗时/上限或额外授权。

受限的已注册 Native 地形分支保留精确当前 surface 的正接触及全部原 bootstrap 前提。只有鲜活精确 world/star/注册 slot/ready 绑定、唯一精确引用归属与已证 sphere-disabled 原生分支前提齐备，才可计入本地星的其他 simulator；上限16个 simulator、各256个 surface，原257结果查询仍有界。正常 Native 注册可能早于真实 Universe(151) 的定位/层生命周期，这种可能性本身不为已采集 hit 定归属。真实151完成后，须 fresh 证明已注册非当前 surface 及其存在的 ocean 已禁用、sphere 已启用并完成预期 Native 定位，且无残留非当前足部占用；同时核当前 layer9、仅当前接触与 fresh ground。随后才可经真实501继续原 strict13，当前601余部仍须足额资金覆盖。复用既有首帧证据，不直接调用 SetLayers、UniverseTick、Simulate 或 gameplay 姿态/能量 setter。未知或生命周期后置条件未满足时，只对精确 owned 世界拒绝/Pause/隔离。已退役的 all-current-query 尝试仍退役，本源码适配不授额外盲 Load；既有六项可选恢复输入、fresh 模式回显及固定八字段上下文承诺不变。

加载完成后，初始化最多等待 8 次 host pump / 2 秒墙钟时间；准确 owned 世界保持 Native 暂停，source tick、actor、物料/能量及证据租约均保持不变。集合为空或明确仍待碰撞体刷新时，等待普通 Native Update/LateUpdate 稳定后才首次绑定支撑。就绪要求集合非空且明确无待刷新；刷新状态未知即拒绝。fresh resume 时若再次待刷新也拒绝，后续观察或重新绑定不能消除此拒绝。不手工调用 Update/Init/LateUpdate、不替换保留引用，也不把 pending 当作 idle。可空 `registeredColliderCount` 只是有限范围只读计数，不证明归属或接地；未观测仍为 null。fresh 初始化证明后至多一次 NativeResume，再走既有 151 到 501 / 至多 8 个实际 601 / 2 秒 / 14P 接触尝试；不预设实际计数或恢复成功。

既有首帧失败 code 保持不变。Core 内部 `FailureDetail` 随首次失败锁存固定标签的首个失效前提；既有 action `Message` 保留 `[原 code]` 并附 `First failed premise: ...`。细因来自同次真实 151/501 对保留 player 精确不变、scene/terrain、support 及阶段顺序的实际判断，不放松任何检查。缺失或尚未到达的观察仍未证明，不能推断为 false 测量或已通过。不新增 DTO、工具或 schema；既有公开 bool API 保持兼容，细因不改变 canonical hash 或授权，也不授自动重试。使用 Native 替身、链接生产谓词的回归不证明 Native 实机健康、已安装或恢复成功。

Native Import 可将 double 宇宙坐标逆投影为 float 本地位置；普通 LateUpdate 以 `relativePos + Maths.QRotateLF(relativeRot, p.position)` 回算，因此不保证与存档 double 逐位相等。仅精确加载的首帧路径在 Arm 时冻结同一 Native frame 及其精确投影端点。首次真实 151 只接受保留原值或该端点；其余本地姿态/刚体/input/能量/world/scene 及 source+1 门不变。同一次 151 完整判断通过后才锁定实际观察到的选中值，首次 501 必须精确匹配该锁定值。禁止 151 后换 frame、引入容差、任意重绑状态或写 Native 位置；普通 strict 检查及 paused hold 仍为原精确检查。接地、严格 idle、原能量/返程及正常 Save 门仍必需；此源码改动不新增公开工具、DTO 或授权，也不证明实机恢复成功。

精确恢复加载后，可在原预算内作一次有界接触尝试：至多8个实际 Native 601 tick（包含失败 Pause 当帧）及2秒墙钟时间。每步先经当 tick 真实151核验，再由同 tick 真实501消费；普通 Update 不消费步数。在该501 fresh 核同一 world/scene/当前支撑、全部非接地前提与成本、14P储备（当前 tick 加原13 tick停止尾部），以及原 elapsed/spent/max、返程/能量/翘曲器及 UTC 限制。只有实际 Native sphere 接地并且严格物理空闲，才可接入既有补能/Save链；守卫失败或尝试耗尽则 NativePause 并隔离。不写 gameplay 姿态、速度或缓存接地状态，不重放旧 Move 或失败 Load，不新增工具或参数。原已注册地形、确认及较新主档保护保持；源码实现不代表实机验收。

仅精确 owned、精确票据绑定的 LastExit 接管，在真实足下探测命中精确 owned 地形碰撞体 layer31，且其余模式/scene/输入/命令/UI/身份/原源文件前提全过时，才可有条件放行一次自然调度的首帧。已核足原2P储备的 bootstrap 及全部已耗时/充能/loaded返程/tick/UTC/翘曲器预算须已成立。此路径不调用 SyncTransforms、不手动调用 Native Update/GameTick，不写 gameplay 变换/速度/能量。须观察真实 Native post-Universe(151) 地形/接触结果，再经真实 pre-player(501) 检查；预检不冒充已观察任务轮次或 idle 准入。即使已请求 Pause，当前 Native 帧仍可能跑完 player(601) 余部，其费用仍须有足额储备并计入 Native 实际读回。接触及 bootstrap 前提成立后，仅原有有界、逐 tick 守护的充能可继续，直到真实501证明 strict13；独立 fresh 返航核心门不变。仍有未证前提就保持精确 owned 拒绝/Pause/quarantine。一次首帧不重开已耗时/上限，也不证明地面已修复、物理空闲或恢复成功。

原生加载前绑定固定源与当前主档的完整文件证据、精确同版本 owned/和平身份、原 Journal 及已成功 checkpoint/journey 来源；任何不可变恢复窗口授权须先持久化，再持久消费受保护凭据。成功 checkpoint 只作证据，绝不是加载源，也不伪造旧 `ActionRecord`。精确新 Native GameLoader 在 frame10 已完成且禁用的 `onLoadComplete` 同步回调，须在 Begin/InitLogic 后、首个 player(601) tick 前绑定新 Native logic，证明 owned 身份、原 Journal 与闭合 bootstrap 包络。在实时证明的运行前提下，bootstrap 要求核心至少2P、loaded 能量至少为受保护返程底线加2P；队列及可能无人机派发须闭合，独立护盾/激光扣费须被排除或由同一已证明的 P 覆盖。充能只使用新加载世界中自然运行的 Native GenerateEnergy，绝不 Resume 原隔离世界。该预检不伪称 Native tick 可用，也不发布 idle owner；证明未决禁止自动主档重存及本地/结构化写入。真实 Native pre-player(501) 须逐 tick 守护 bootstrap，只有某次证明原完整 strict13（核心至少13P、loaded 至少为原受保护返程底线加13P，以及原 tick/墙钟/翘曲器门）后，才可准入 idle owner、释放租约并允许重存，紧邻重存前仍须再核严格条件。原返航核心最低值仍是独立 fresh 返航起飞门，不追加为恢复接管条件。可行性须依 P/g 及 fresh 预算判定，不保证自然充能、后续 Move、任务或返程完成，也不降门或续预算。事后 Update 或轮询不能补首 tick 证明。充能在声明的 tick/墙钟任一上限先到时停止，且仍受原五分钟总接管上限约束；进入充能或更换 Host 均不重开。失败只暂停精确 owned 世界并隔离，不证明物理空闲，也不授予自动 Resume、Load 或重放。保留原 UTC 原件、最大/已花/返程预留 tick 及核心/loaded/翘曲器底线；原剩余储备不足则拒绝。

恢复模式、证据 1–6、精确候选、下限、确认、租约、消耗、迁移见[安全模型](safety-model.zh-CN.md#protected-recovery-and-version-changes)。有效迁移只允许 `29104→29131`/5 或 `29131→29145`/6，过期主模式只允许已研究有向链，包括 `29145→29151`、经过证明的直达 `29088→29151` 及精确试跑 `29151→29659`。Journal 最多六次持久转换；第六次仅属于精确过期主档试跑对。它只记录真实接管并保留全部旧链，默认仍限同版本。不增加选择器、回退、ticket 编辑或消耗后自动重放。

飞行 commit 先验证独立内部检查点。只恢复匹配失败或中断飞行，稳定到达或覆盖主进度会使能力退役。过渡时 `NO_LOCAL_PLANET` 不允许再飞行或加载。

<a id="action-semantics"></a>
## 操作语义

修改为新 prepare → 精确校验 → 幂等 commit → 同 action 终态 → 双向、材料读回。写关闭时 prepare 仍只读，只读评估绝不是 commit 计划。

操作可能执行、等待、完成、失败、要求恢复、未知。检查 `terminal`、`succeeded`、身份、delta，而不是工具级成功。`ACTION_OUTCOME_UNKNOWN` 需要原 key 与结果对账，新 key 不能猜重放。单飞、隔离跨 Pipe 重连保留。

另授的只返航任务空闲时，`prepare_cancel_voyager_flight` 也接受已披露的 `returnOnlyRecovery.taskId`，并绑定准确会话与当前星球。commit仅正常Pause并锁存首个停止事实，不授自动Resume或新预算。正在飞行时仍须使用飞行自身actionId，由原生退出/刹车控制器收尾。

Move 地表预览是观察，不是寻路，180/600 tick 失败指导禁止重复目标。被动漂移保留独立可信检查、时间、位移限制。之后就绪失败不撤销成功，revision 不是接受操作计数。

返航异常中断后，只有用户另行批准舍弃其后全部未存进度并新授有限只返航任务，才可在检查点prepare提供可选 `returnOnlyTask`，再以 `userConfirmedInConversation=true` commit。提案绑定 `expectedJourneyId`、`expectedFlightActionId`、`expectedCheckpointId`、可空的 `expectedCheckpointGameTick` 及 `expectedCheckpointFileFingerprint`，并要求 `acceptUnstoredProgressLoss=true`、`deadlineUtc` 和 `maximumGameTicks`。只能从空闲主菜单使用精确合格、已arm的返航检查点；新上限至多1200墙钟秒/54000游戏tick。prepare不加载、不自行开始计时。冷源最终tick未知时仍保守作废原旅程剩余量；新任务仅持久签发一次，单独保留原条款和原账快照，绑定准确reload动作及接管会话，不续发、不跨会话、不重放原飞行、不补资源。

`SessionState.returnOnlyRecovery` 分别披露新任务剩余tick与原spent/maximum/deadline。范围blocker拒绝其他写入，仅鲜活核验的原母星Voyager返航、其取消和普通Save可移除该精确blocker，其余门全部保留。路线预览及起飞自恢复检查点tick扣时，并在新总量内预留1800停机tick、已进入的601尾部及30墙钟秒。真实501观察者逐逻辑tick检查总上限，覆盖单渲染帧多tick；普通会话刷新提供墙钟后备。耗尽时仅正常暂停精确owned世界，不伪造物理idle或授自动Resume；其他健康门通过时仍可正常Save保全进度。首错事实在Pause前锁存，之后不补采覆盖。确认缺失、文件/账目改变、较新主档、未决/已消费重载、归属错误、未知时钟或已授另一任务均闭合拒绝。离线能力不证明Unity恢复或真实返航。

只返航重载在 `returnOnlyRecovery.nativeHandoffState=pending` 时保持非终态。准确检查点接管先阻止普通写入与重存；既有 Native501 保护必须证明当前运行引用、严格物理 idle、能源及本次独立返航预算，才能成功完成。原已耗尽 spent、UTC 与返程储备保持不变。接管失败时正常暂停同一 owned 世界并报告首个同次复制证据；已接管检查点不因此获得再次加载权限。

`continueOriginalReturn` 是独立于 `returnOnlyTask` 的检查点重载模式。空闲主菜单的fresh prepare须提供 `continueOriginalReturn=true`、未来的绝对UTC `returnContinuationDeadlineUtc`（不超过3600秒），以及显式的 `expectedJourneyId`、`expectedFlightActionId`、`expectedCheckpointId`、可空的 `expectedCheckpointGameTick` 和 `expectedCheckpointFileFingerprint`。原期限必须已过。仅接受准确恢复为 `remote_landed`、`ReturnLeg=true` 的旅程，且不能已有只返航任务；原返航动作必须以 `outcome_unknown` 终结并带 `recoveryRequired=true`。当前owned saved-world-open凭据、Native resume ticket、Journal、checkpoint和journey绑定必须完全一致。checkpoint只提供证明；prepare提案必须回显实际加载的当前文件来源 `loadSourceKind="fixed_last_exit"`、`loadSourceGameTick` 和 `loadSourceFileFingerprint`。提案保持原spent/maximum tick、期限及返程储备，并报告 `additionalGameTicks=0`。

commit保留常规plan/session/idempotency绑定，并且还须提供 `userConfirmedInConversation=true` 与准确的prepare回显 `confirmationDigest`。加载前重新核验当前源文件指纹/tick、ticket、checkpoint、journey、Journal、action及UTC期限；不回退到更旧LastExit或checkpoint。任一绑定/证明缺失、变化、过期或Native接管失败时保留原失败与隔离，不重放未知返航。短UTC续接窗口不增发游戏tick，也不替换或返还原额度。Native501证明idle与能源后，只放行原母星返航、正常停止和普通Save；原路直达固体行星时仅使用已付费的Native Sail控制，并继续消耗原旅程时限。

检查点接管已结束或失败后，可用 `prepare_save(preserveQuarantinedProgress=true)` 绑定稳定暂停状态的保全保存，无需健康 idle 证明。它核验 owned 会话、世界、工厂及其余阻塞，并完整读回原生文件、身份、版本、和平模式及准确 tick。保存保留隔离、范围、旧结果与预算，不签发恢复凭据；只返航续接回执另行要求匹配其精确任务所有者。


源码依据：[Contracts](../src/Spherewright.Contracts)、[MCP 工具](../src/Spherewright.Mcp/Tools)、[Core](../src/Spherewright.Bridge.Core)、[原生适配器](../src/Spherewright.Plugin/Game)。早期细节：[已验收协议](https://github.com/Arcueid77/Spherewright/blob/2a7a98d1932c404e3a7abc2c11233d9c0b8780d9/docs/protocol.md)、[Lab 固定参考](https://github.com/Arcueid77/Spherewright-Lab/tree/14478a03c64c550e644c559405c8496b647552e7)。离线契约不证明已安装或实机验收。

## Voyager 暂停闲置的原地复核

现有隔离复核的请求和提交 schema 不变。除保留的未知建造外，接口还接受由 Voyager 闲置守卫记录的精确同进程隔离。Prepared 的 `completionCondition` 披露原地恢复操作。Prepare 与 commit 都重新核验原会话、动作、原因、原生引用、严格闲置和原储备；证明变化或其他阻塞均拒绝。成功提交恢复当前世界运行，同时保留原动作结果及账目字节。不引入新的恢复模式、凭据、Load、Save、tick 授予或墙钟续期。见[手册](agent-playbook.zh-CN.md#同会话暂停闲置的原地复核)。

## 同会话暂停水面来源只读预览

`spherewright_preview_same_session_surface_recovery` 接受当前会话、星球、准确的原 unknown Move ID、revision、新鲜玩家 `stateHash` 和一个有限目标。它在同一暂停 owned 世界中核对原动作、连续两帧姿态、原旅程、成功出航文件及静默日志，并使用原生场景、移动模式及成本检查；两帧须在两秒内完成。`awaiting_second_frame` 不是完成证明；`source_bound` 是只读来源证据，不证明路径无障碍或实际落地。回显须包含证据版本、准确会话、星球、revision、玩家状态哈希、原动作、目标、600游戏tick/20秒范围及只读/不可执行/未恢复/原结果未改变标记，缺失或不一致时 MCP 拒绝。

已保存的地表恢复可在绑定的原生 Drift 模式下越过水面，不要求立即接地或目标周围整片干燥。行动继续受逐 tick 旅程与能源检查及 600 tick / 20 秒工作时限约束，不使用固定 16 米目标距离。实际到达有支撑的 Walk 地面时停止，并仅在真正接地及运动尾部归零后报告完成；原 unknown 动作保持不变。

未提出新时窗时，原墙钟储备不足返回 `same_session_surface_original_wall_reserve_unproved`。可选的 `proposedRecoveryDeadlineUtc` 对一个更晚的有限UTC截止时间进行假设核算，核对原签发/截止、当前有效截止、已耗tick、返航储备、能源及翘曲器。版本2回显这三个原有时间、准确提议、零新增游戏tick及 `proposedWindowApplied=false`。提议只是假设：预览不提供计划令牌，不应用或授权新时窗，不提交移动、不解除隔离、不恢复模拟、不保存或读档。另行实现和验收的执行入口才可在新鲜原生门及适用授权下考虑有限恢复。

## 受保护地返回主界面

`prepare_return_to_main_menu` 复用 `prepare_save` 的星球、revision、hash version 及可选暂停隔离保全参数，签发独立的 `return-to-main-menu` 计划；`commit_return_to_main_menu` 使用普通提交信封和单个 UUID。MCP 对应同名 `spherewright_*` 工具。运行中的 owned 世界要求角色落地无指令、真实施工无人机闲置；已绑定的暂停保全退出则要求世界保持暂停。两者均要求无其他活动动作或 loader；原写入、Journey、隔离及单动作安全检查保留。

提交先执行一次普通 owned Save，核验完整文件的精确身份、版本、当前 tick 和和平模式，再沿原生 Esc 菜单路径设置 `backToMainMenu=true` 并调用 `DSPGame.EndGame`。沙盒模式本身不阻止此流程。原生 EndGame 还可能写 LastExit；不退出进程、不读档。查询原动作的 `mainMenuReturnReadback`，分别取得保存成功/tick、完整文件、End 发出、真实闲置菜单及首个失败谓词。接受或发出 End 不等于成功，菜单观察限十秒；世界结束后仍能查询原幂等及终态记录。失败/unknown 原件保留、不重放。读档另走受保护预检、确认和提交。

### 原生背包科研自动供料开关

`prepare_configure_building` 支持 `disable-mecha-research-auto-supply` 和 `enable-mecha-research-auto-supply`：实体/配方为0，使用新鲜玩家 stateHash，其余参数为默认值。可空的 `plannedMechaResearchAutoSupplyEnabled` 必须精确对应方向；null 表示不支持，false 是有效的关闭计划。原生协调器在准备和提交执行时要求旅程已闭合、玩家接地停稳、机甲科研点缓冲为空。它采用与 `UIMechaLab.SwitchAutoManageLabItems` 相同的历史设置复选框赋值，不调用缓冲回收、不更改科技、不推进模拟。工厂实验室继续正常工作。此能力在正常搬运矩阵时阻止自动吸收，同时避免丢弃零散科研点。


### 原生机甲翘曲器自动补给复选框

以 `mode=enable-mecha-warper-auto-supply`、实体/配方0、新鲜玩家 `stateHash` 作为 `expectedFactoryStateHash`，其余参数保持默认值，调用 `prepare_configure_building`。必须获得可空回显 `plannedMechaWarperAutoSupplyEnabled=true`；缺失或false拒绝该组合。受管玩家须接地严格停稳、无手工制造或忙碌施工无人机、旅程已闭合，原生舱为精确的单格filtered1210/stack20。空舱、部分舱和满舱均可，因为此操作只把关闭的复选框打开，不调用 `AutoReplenishWarper` 或 `UseWarper`，不写库存或改变旅程储备。原动作的 `mechaWarperAutoSupplyReadback` 必须证明false→true，以及即时完整背包/舱count、inc守恒；读回不完整时可空after仍为未知。不得重放accepted或unknown写入。随后必须新鲜预览路线并重新prepare出航：只有经证明的原生自动设置才允许计入背包翘曲器，原额外/返航储备不变。

此设置路径已按DSP0.10.35.29151核对：`UIMechaWindow.OnAutoReplenishButtonClick` 的case4切换原生标志；普通航行先尝试使用舱内物品，失败后才走自动空舱补给。该标志由正常原生导出/导入保存。源码/构建测试不代表实装或实机验收。

### 原生能量枢纽模式

读取当前行星的能量枢纽 `2209`，使用 `powerExchanger.modeStateHash` 作为 `expectedFactoryStateHash`。详情报告准确组件、电网、蓄电器数量与增产点、储能、当前原生模式及带符号的每 tick 焦耳。`power-exchanger-charge`、`power-exchanger-idle`、`power-exchanger-discharge` 请求均使用 `recipeId=0`，其余配置参数保留默认值。提交前核对 `plannedPowerExchangerMode`。同 tick `powerExchangerModeReadback` 绑定原目标和新目标并核验其余原生状态。工厂在正常 tick 中转入充电 `1`、待机 `0` 或放电 `-1`。实际耗用或充放电以随后原生缓冲、传送带或电网观测为准。

## 原生轨道采集器放置

物品 `2105` 可经 `spherewright_prepare_build` 准备一次普通建造，绑定当前已载入气巨星的一处明确行星本地赤道坐标及新鲜玩家状态哈希。角色需已在当地大气内以原生 `Fly` 模式悬停，核心能量至少达到原生全推力阈值 120 MJ。预备沿原生网格吸附光标并应用 Click 工具的 2.5% 行星半径偏移。准备和提交将同一光标提供给原生 `CheckBuildConditions` 检查气体能耗、距离、间距和赤道位置。普通建造回执、无人机和原生对象记录保留扣料及建成证据。

在同一恒星系的实机单程中恰有一个端点为气巨星时，在 `spherewright_prepare_interplanetary_flight` 设置 `useGasAtmosphere=true`。接近气巨星核对 `plannedGasAtmosphereFlight=arrival`，返航核对 `plannedGasAtmosphereFlight=departure`。接近要求原生 `Fly` 在约 20 m 高度连续稳定 600 个游戏 tick，并核对返航储备。气巨星返航的 `minimumCoreEnergyRatio` 可设为 0.5 至 1.0，同时要求至少 120 MJ 核心能量和完整的独立航行能量预算。接近终态按气巨星返航的最低准入电量核验，实际返航再根据新鲜原生读数选择比例。返航从已载入的气巨星大气开始，按既有固态行星流程着陆。两程均使用普通航行检查点。放置采集器前还须读取玩家的当前位置及核心能量。

## 原生垂直叠放

配送器2107沿用显式选择器，在旅程关闭后通过13→0原生Addon接点新增挂件，普通仓库顶层须无已有挂件。计划绑定原仓层ID和顶层，终态回读同一仓链及唯一新增配送器的准确模型/双向宿主连接。喷涂机`deviceState.nativeBeltSlots`只读复制至多16个原生挂件中心线世界位置、前向/上向及区域半尺寸，帮助选择供料高度和朝向，可空观察本身不授予放置权限。

`player-to-belt-cargo`转移子集接受背包中的1件inc0物品，完整独立空路径上限4096格/64带。新增可选`beltCargoInsertion`以原生`CargoTraffic.PutItemOnBelt`绑定准确路径、所选带、物品和单件数量，MCP核对该回显后暴露token。提交重新核对原生实例、拓扑、空货物及完整背包，再证明同tick背包扣除与路径增加准确守恒。原生拒绝后，先证明货物仍为空且未变化，再允许正常退回物品并核对完整背包守恒。

现有transfer入口新增`belt-cargo-to-player`及item/count0形态，可选`beltCargoPickup`绑定完整独立路径、成员带、关联普通分拣器货物及全部返回物品。MCP仅在准确原生操作和完整预算回显一致时暴露token。活动外星旅程与其他即时本地转移一样核对落地会话和返航储备，再由同tick背包/货物/成员证明核销原生回收。

目录记录`buildMode`、可空`maximumLayers`、`heightLimitKind`和`maximumConstructionHeightMetres`。原生自动集装机走Click放置，喷涂机走Addon放置，其`native_reach`上限仍须通过原生全局建造高度/可达范围检查。新计划绑定`buildToolKind`及`heightLimitKind`，省略的默认值保留原Click/technology计划哈希和持久记录。

非空`existingAttachmentObjectIds`把保留仓储挂件绑定到叠放计划身份。`stack.attachments`回显双向父层、实体/模型/姿态及有界配送器配置/配送机/货物状态。缺省挂件列表保留原计划哈希，自动抬升由普通原生创建负责，并在同tick核对原挂件材料和能源。

现有建造调用新增可选`stackOnObjectId`、`expectedStackStateHash`、`preferredModelIndex`。叠放请求绑定当前完整已建成链和准确原生上层模型，与其他放置模式互斥。混装保护要求`plannedStackConstruction`及指定模型回显，合格后才暴露token。原生叠放沿用15→14槽、模型接点偏移、异型号朝向转换及当前原生高度条件。

详细检查新增可空`modelIndex`/`stack`，建造目录新增可空`stacking`。旧工厂哈希继续使用原字段，新叠放/模型哈希域绑定批准施工及持久待建/完成记录，旧缺省字段哈希保持原形。终态`stackConstructionReadback`保留原观察切面。创建待建体的同tick核对既有层物品及工作内容，后续正常生产另记证据。

## 步行诊断与只读路线模式

`prepare_move`新增可选`previewWalkingRoute=false`。新模式返回`walkingRoutePreview`、空planToken、commitAllowedNow=false和executable=false。内部有界地表读取使用`expectedWalkingGeometryHash`及1..64个`walkingPreviewPoints`，仍为只读。MCP先核对版本/上下文/目标回显，再进行规划，并拦截旧插件替代返回的移动token。三次绑定观察分别覆盖几何、候选地表及拟定路线地表。普通移动请求沿用原目标/指令路径。

可空`movementDiagnostics`在首次记录失败建议时捕获，提供已观察的位置/目标/半径/容差及最多32个物理阻挡候选，并明确几何不完整和查询上限。完整切面要求原生碰撞池归属、实际模型形状、地形归属引用和碰撞层核验。路线是有界观察建议，实际执行须逐段新鲜准备并核对终点。

## Ascension结构与接收器观察

`spherewright_get_dyson_state` 可用正数 `observedStarId` 读取同一自有世界的既有原生戴森球。请求的 `planetId` 仍绑定角色实际所在的行星。所选恒星须有已创建且身份绑定通过的工厂。球层、飞行火箭、接收站和分页均使用所选恒星 ID，继续分页时保留同一个 `observedStarId`。显式恒星选择为无令牌观察，需要当前恒星的设计预检时使用 `observedStarId=0`。

对当前owned本地恒星使用 `spherewright_get_dyson_state(sessionId, planetId, layerId=0)`，正层ID1..10可缩小结构范围。使用汇总值前先核对 `structureCoverageComplete`、`receiverCoverageComplete` 和 `coverageIssues`。覆盖不完整时汇总保持可空、完整设计hash为空，池扫描与返回拓扑均有明确上限。

节点贡献已交付 `structurePoints`，框架两端合计一次，壳层已交付 `cellPoints`各计一次。`orderedStructurePoints`记录在途订单。`designStateHash`绑定会话/恒星/所选范围及静态拓扑，施工进度与发电采样值随正常运行更新。

已建成射线接收器可通过工厂详情 `rayReceiver`或恒星接收器列表检查。最近实际电能取 `generatedEnergyPerTick`，按每秒60个tick换算瓦特。容量 `capacityEnergyPerTick`、光子产品、预热和透镜缓冲分别记账，光子模式电力发电量为0。持续验收须先声明游戏tick区间，并在全程保持接收器身份、电网成员及采样覆盖。

观察无令牌，`executable=false`、`commitAllowedNow=false`。原生结构写入通过各自新鲜准备的正常动作执行。原生依据见[观察研究](https://github.com/Arcueid77/Spherewright/blob/main/docs/research/game-api-dyson-state.zh-CN.md)。

## Ascension设计动作

可选 `swarmOrbits` 观察覆盖现有普通原生轨道池、保留轨道30、半径边界及太阳帆数量；为null表示无法证明完整绑定。`prepare_configure_building(mode=dyson-swarm-orbit, entityId=0, recipeId=0)` 绑定其 `stateHash` 和一个类型化 `dysonSwarmOrbit` 请求。方案披露原生调整后的准确半径、旋转、向上向量及下一个槽位；`previewOnly` 无令牌。一次普通提交调用 `DysonSwarm.NewOrbit` 并记录 `dysonSwarmOrbitReadback`，含调用边界及 `exactNewOrbitVerified`、`existingOrbitsAndSailCountsPreserved` 和 `inventoryPreserved`。此操作不编辑/删除已有轨道、不创建太阳帆，也不证明发射或发电。

既有移动动作族支持显式 `useNativeNavigation=true`，要求arrivalTolerance3..5、owned当前星球及已关闭旅程，起点可为接地停稳角色或具有新鲜有界观察的低速Drift/Fly角色。可选参数 `nativeNavigationMaximumGameTicks` 仅在启用原生导航时接受1800或3600，省略时保持3600默认值。1800模式仍保留900tick落地储备，最多执行900tick导航工作，但计划仍要求完整1800tick能耗。选定上限、完整能耗和储备都绑定在`nativeSurfaceNavigation`及其计划哈希中，抵达和释放回读也按同一上限核对。不支持的值或混合参数会在调用Plugin准备前拒绝。两个窗口之间不会自动降档。`nativeSurfaceNavigationReadback`核对实际Fly、地表投影抵达及原任务释放，并分别报告Walk/Drift/Fly及接地观察。1800tick模式已有合成策略测试，但尚无实机Native试跑证明。提交前参阅[普通导航流程](agent-playbook.zh-CN.md#原生行星导航)。

只有原生导航的 `hasTask`、`navigating`、`useFly` 全部清除，回读才会确认 `nativeNavigationReleased`。抵达地表投影位置时角色可能仍在下降或漂移。若会话、世界、角色、星球、控制器、机甲或路线归属改变，结果未知时不会终止替换后的路线。

可选 `get_dyson_state.designPreview`绑定所选单层hash及至多64个有序步骤，使用请求内负数ID，返回独立原生几何/成本计算、可空火箭/太阳帆总需求、当前应力就绪值且无token。`prepare_configure_building(mode=dyson-structure, entityId=0, recipeId=0)`接受单个类型化 `dysonStructure`，通过 `expectedFactoryStateHash`绑定该层 `designStateHash`。节点、框架及3..32节点壳面请求具有互斥参数。可选 `previewOnly`请求返回单项已检查成本且无token。可执行请求须有 `plannedDysonStructure`、请求绑定hash及新鲜原生几何/科技/原型/分配证明。普通 `commit_configure_building`执行单次原操作，`dysonStructureReadback`保留方案/对象身份、调用边界、容量增量、已有进度和背包证明。后续对象使用新鲜prepare及前序实际回读。详见[设计流程](agent-playbook.zh-CN.md#ascension设计与建造)。

## 手工制造完成读回

`prepare_handcraft` 声明 `handcraftReadbackVersion=1`。可空的终态 `handcraftReadback` 记录保留原任务的准确配方、请求/初始/剩余执行次数、队列归属、交付缓冲量和同tick背包产物观察。版本1完成判定采用原生原任务生命周期，背包差量和自动科研消耗保留各自观察范围。未完成或取消的任务保留失败状态，未证明的任务绑定隔离后续写入。旧版空读回继续为空。
