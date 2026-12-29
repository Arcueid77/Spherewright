<a id="spherewright-agent-playbook-opening-and-core-operation"></a>
# Spherewright Agent 指南：开局与核心操作

[English](https://github.com/Arcueid77/Spherewright/blob/main/docs/agent-playbook.md) | [简体中文](agent-playbook.zh-CN.md)
每次连接先调用 `spherewright_get_status`。启动时若版本为 `unknown`，等 DSP 完成初始化再查。看到 `trialPrompt` 就主动用用户的语言询问，说明完整版本、崩溃和坏档风险、只用隔离的新档或副本、可以随时撤销。等用户明确同意这个版本，才能带本次状态中的版本和令牌调用 `spherewright_decide_game_version_trial`。泛泛的开玩指令不算同意。拒绝或未回答就停止，令牌过期或版本变更要重新询问。返回 `trial` 后重新读取会话，仍按原写入与恢复规则操作。用户要求撤销时用新状态提交 `revoke` 并停止操作。不要向用户展示令牌。精确过期主档试跑 `29151→29659` 还要单独通过 `reauthorize_expired_primary`：fresh prepare 披露准确来源、版本对和 digest 后，必须再取得针对该重新授权的明确确认。不得从试跑批准推断，也不得在 prepare 后自动确认。


站内货物新增显式 `station-storage-to-player` 转移子集：当地已建2103/2104站、唯一现物且零增产点槽位、所选槽无在途订单、精确数量1..100、空手、普通建造交互范围及已证背包容量。原生 `StationComponent.TakeItem` 与 `StorageComponent.AddItemStacked` 在同一tick核对数量/增产点守恒；其余槽配置、站状态及背包物料必须不变。此手动UI操作不要求站点供电。prepare必须有 `stationCargoWithdrawal`，终态须有 `stationCargoWithdrawalReadback`；缺少同源回执不暴露token。后续正常机甲自动补给可能移动刚收到的燃料：保留即时原回执，再分别读背包/燃料舱，不重放转移。

新出航预览可显式提供 `maximumRoundTripWallSeconds`600..86400，作为与原游戏tick、物品、能源和返航储备独立的有限墙钟预算。未计划现场工作时不传则保留旧tick换算时钟；计划现场工作时按合计时长推导不超过24小时的有限时钟。返航继承原始/有效时钟。该值进入哈希及同源回显，并在新保护Journey记录中保持不可变；旧记录保留原序列化字节形状和两小时上限。现有确认式远端恢复方案已支持最多24小时有限窗；须在真实所有者授权内选择足够有限时间，经新鲜Native方案/摘要确认，不改旧时钟、不退还消耗。使用航线参数前应核对已安装构建的支持情况。

Lab 从原始启动请求计时，直到首笔真实游戏操作。2026-11-16 核定的 Ascension 恢复时限为 600 秒，优化目标为 120 秒。Lab 其他范围的默认上限为 300 秒。单次动作和充能另按各自限额执行。[Lab 时限依据](https://github.com/Arcueid77/Spherewright-Lab/blob/main/operations/standing-authority.md#proportionate-restrictions-2026-11-15--限制应当合理)

新出航预览还可选填 `plannedSurfaceWorkGameTicks`，范围为 0 至 5184000。它加入受保护旅程总时长，原去程及返程飞行上限不变；该值绑定航线哈希并在旅程记录中保持不可变，返航不能追加。未显式设置墙钟时，按现场工作量推导不超过 24 小时的有限时钟。填 0 保留旧航线哈希及存档记录形状；这只是时间预算，不会推进游戏，也不提供能源、物品或施工。 非零现场时长写入活动旅程后，需要匹配或更新的运行版本；只支持 108000 tick 的旧版本可能拒绝该记录，因此旅程关闭前保留匹配运行文件及完整备份。


每个会话首次游戏操作前必须阅读本指南。它也是内嵌 MCP 资源 `spherewright://agent/playbooks/opening-movement-v1`，不需要活动 Bridge 即可读取。

## 打开存档并保持旧自动任务停止

公共 MCP 准备方法省略 `recoveryMode` 时默认走此路径。继续旧任务必须显式选择执行/恢复模式；为兼容保留、名称为 `default` 的旧 wire 模式，在 MCP 中须明确选用。

普通重开游戏使用 `prepare_resume_owned_game` 的 `recoveryMode=open_saved_primary`。此路径核验精确完整主档及原持久 Journal，不受旧操作票据有效期、隔离或 Journey 期限影响。仅支持同 Native 版本，原生加载完成后停在存档 tick；不自动 Resume、充能、飞行、保存、重放动作或增加执行时间。旧动作结果、Journey 已花费用和期限保持不变。新自动操作须另有适用授权并重新核验 Native 条件，玩家仍可使用游戏自身操作。

核对 `opensSavedWorldOnly`、`previousAutomationRemainsStopped`、`newChargingProhibited`、证据版本1、精确候选 tick 和确认 digest。已有明确授权若覆盖本次准确披露的读档，无需反复询问；prepare 本身不接受确认。正常存档不因闲置而过期：打开后签发的新凭据仅支持以后再次读档，隔几周也可以；所有旧自动执行和恢复路径均拒绝将它当作执行许可。

默认主档须覆盖票据及同 owned 固定 LastExit 的已知进度。仅在用户明确接受舍弃准确未保存区间时，额外传 `acceptUnstoredProgressLoss=true`，`minimumRecoveryGameTick` 为准确已知进度下限，`expectedRecoveryGameTick` 为精确完整主档 tick；核对 `discardedUnstoredProgressGameTicks`。来源或下限变化须重新准备匹配计划，不回退检查点/自动档，不编辑票据。身份、Journal、同 Native、持久消费或原生完成证据缺失仍拒绝。只轮询本次唯一动作；completed 表示存档已打开且旧自动任务停止，不代表旧任务恢复或发生保存。离线加载器/Pause 替身不证明 Unity 实机执行。

### 用一次保存闭合已成功的母星返航

成功返航已完成后，仅可用 `prepare_resume_owned_game(recoveryMode=open_saved_last_exit, continueCompletedHomeSave=true)` 打开准确最新固定 LastExit 一次。传完全相等的准确 `minimumRecoveryGameTick` 与 `expectedRecoveryGameTick`。核对 prepare 回显 `completedHomeSaveContinuationUsed=true`、非空 `completedHomeSaveJourneyId` 和 `completedHomeSaveCheckpointId`，以及三个互不相同的动作 ID：`completedHomeSaveOriginalFailedActionId`、`completedHomeSaveNativeContinuationActionId` 和 `completedHomeSaveReturnActionId`（成功的母星返航）。要求 `completedHomeSaveCheckpointGameTick`、`completedHomeSaveNativeHealthVerifiedGameTick`、`completedHomeSaveLastAttemptStartedGameTick`、`completedHomeSaveSuccessfulFlightGameTick`、`completedHomeSaveLastLandedGameTick` 均为正值，且 Native 健康验证 <= 尝试开始 <= 成功飞行 == 已落地。还须核对非空 `completedHomeSaveSourceFileFingerprint` 和 `completedHomeSaveSourceContentFingerprint`、准确 `candidateGameTick`、旧自动任务停止/禁止充能状态和本次 `confirmationDigest`。Prepare 仍须等待用户确认。任一字段缺失或变化都不得暴露 token，须停止；commit 仅确认本次准确披露。Native 接管并核验 Journal 后，只允许一次普通母星保存及正常持久闭合。保留成功返航回执，绝不把历史动作重新轮询或重放为新操作。此模式不增加 tick 或其他执行权限。

### 从精确打开的母星 LastExit 继续

当前 session 已由成功的精确 `open_saved_last_exit` 打开时，只有 durable Native stores 能证明没有活动或未知的 Voyager 预算/检查点，才可不依赖闭合 Journey lineage 继续。成功的 `open_saved_primary` 仅在 saved-world-only ticket 带有由该次 Native 打开产生的持久损失确认 marker 时可走此handoff；marker 将已确认 floor 与准确打开 tick 绑定到原 prepare/confirmation attempt、实际主档、同 Native LastExit 和原 Journal。此前 `open_saved_primary` ticket 仅当原 Native 打开动作已持久记录成功终态（tick 精确等于票据最低 tick）且原主档完整文件与内容指纹仍匹配时，才能进入此 marker 路径；回到空闲菜单后，须在同一主档上 fresh 重开并准确披露 floor/tick。终态或来源证明缺失时 fail-closed。此前精确 `open_saved_last_exit` ticket 的主档损失重开不包含在本轮 marker 升级内；初始非 saved-world-only 隔离票仍使用既有精确损失授权规则。不会从 `ObservedProgressGameTickFloor` 推断用户已接受损失。使用 `continueAfterOpenedHome=true` 准备 `spherewright_prepare_save`。Plugin 从 Native `galaxy.birthPlanetId` 推导母星，并核对终态打开动作/session、未变化的暂停 tick、精确来源完整文件/内容指纹、accepted-primary路径下未变化的LastExit完整文件、匹配的持久 Journal、唯一 saved-open 隔离及无待处理 Native 工作。Journey 或 checkpoint 记录缺失/损坏、存在活动/未知 Voyage 预算、当前星球不符或来源变化均拒绝。存在精确证明时，仍优先使用现有 `continueCompletedHomeSave` / `continueClosedHomeSave` 专用路径。

Prepare 必须回显 `userConfirmationRequired=true` 和非空 `confirmationDigest`。查看本次准确披露后，只提交一次 `spherewright_commit_save`，并传 `userConfirmedInConversation=true` 及完全相同的 digest。普通 Native Save 必须完整读回当前母星主档与准确 tick；accepted-primary续接还要求原LastExit文件完全不变。Plugin 才能持久化一张同时绑定原打开动作和本次 Save 动作的新健康票据，并在存在时保留 accepted-loss marker。随后才能清除此 saved-open 隔离，并释放由 Plugin 自己施加的暂停。它不修改原打开动作终态或已完成 Journey 预算，不重放旧动作，也不增加 tick/充能。Save 本身可以成功，但后续 handoff 仍可能被阻止；核对 Save 终态回执中的 continuation 状态及当前 `writeHealth`。`running_observed` 仅表示 Native 报告当前未暂停。要确认科研真的继续，仍须之后核对 tick 和产量变化。

若用户明确要求舍弃已停止、处于隔离的母星会话未存进度并继续，使用 `resume_home_primary_after_discard`，传 `acceptUnstoredProgressLoss=true`、已观察进度下限及准确主档 tick。若存在同世界更新的 LastExit、未结束的旅程或检查点操作，该模式拒绝。准备结果报告明确舍弃的 tick 数和确认摘要，已匹配的用户授权可用于提交。正常加载器仅接纳完整同 Native 主档及原 Journal，随后普通保存并核验新健康凭据。同样保留已用时间及原未决动作。

本指南描述 DSP `0.10.35.29151` 的 0.7 开发接口，保留 0.4 协议接口。逐源码的离线及实机证据见[原生兼容验证](https://github.com/Arcueid77/Spherewright/blob/main/docs/validation/native-29151-preflight.zh-CN.md)。历史 29145 生产验收仍固定于 `2a7a98d1932c404e3a7abc2c11233d9c0b8780d9`。准确构建身份应读取已安装组件版本与包清单，正式版本见[发行](https://github.com/Arcueid77/Spherewright/releases)。修改本指南不会更新已安装 MCP 或冻结包。能力、当前授权、原生可执行性和最终验收是不同事实。本指南不授予游戏、加载、恢复、安装、部署或发布权限。

<a id="session-entry-and-ownership"></a>

## 远端主档的新有限恢复授权

只有用户另行授予新的有界自动恢复窗口时，才在空闲主菜单准备 `recoveryMode=authorize_remote_primary_recovery`，提供准确 `recoveryDeadlineUtc`、`recoveryScope=continue_original_finite_task` 和有限自然充能上限。此路径在披露并确认准确 digest 后建立新授权。普通读档、旧成功动作、消费记录或泛化的“继续”都不提供新的墙钟预算。它可使用已过期或仅读档的受保护归属来源；旧续接模式仍保留原限制。

未接受进度损失时，此入口使用完整当前主档；仅当主档落后于当前凭据时，才可使用完整归属和同版本证明、且 tick 准确等于该凭据最小边界的固定 LastExit。另一个进度分支上仅仅 tick 更大的 LastExit 仍拒绝。两份完整文件、原 Journal/成功飞行见证、累计消耗及返航储备持续绑定至确认和原生接管，披露会说明实际来源；不增加任意选档、旧动作重放或返还 tick 的能力。明确批准的主档回退仍沿独立的准确损失规则处理。

仅在此明确的新授权入口中，且不存在更新的活动代次时，准确匹配的不可变消费/尝试双副本可用于恢复存档文件身份，生成新的仅读档文件访问凭据；旧已消费 token、尝试、终态和窗口均不修改。必须重新证明当前固定 LastExit、完整主档、同 Native 版本及原 Journal；其他进度边界、缺失或改变的副本、未决恢复以及已派生代次重用均拒绝。这不是执行权限，新的窗口披露、digest 确认、累计预算及完整原生交接仍先于任何新读档；不重放已消费计划。

原 tick 额度耗尽时，同一模式接受另行明确批准的 `additionalVoyagerGameTicks`，范围0至5184000。确认 digest 前须核对准备响应的新增额度及 `originalJourneyMaximumGameTicks` / `effectiveJourneyMaximumGameTicks`。新增额度始终以不可变的原上限为基准，不与上次提案叠加。所有已观察耗时继续计费；原记录、返航 tick、能源及翘曲器预留保持受保护。获批的有效上限必须覆盖原生初始化、步行、建造和原母星返航；仅给新的墙钟期限不会增加 tick。

来源仅为同 Native 的精确完整 owned 主档，并持有原 Journal、仅作历史证明而禁止加载的成功去程检查点、当前 Journey 及同 owned 固定 LastExit。它不宣称旧动作成功或失败，不沿旧消费记录重放，不加载检查点。明确舍弃进度时沿用准确下限/主档 tick 双绑定。已观察后舍弃的时间继续计入原旅程：接管期间的预算包含该扣费，严格接管成功后仅一次持久记入保守 spent；原 maximum tick、issued/deadline 字段、返程能源/核心/翘曲器预留及旧动作终态保留。

核对 `remotePrimaryRecoveryAuthorizationUsed`、证据版本2、精确主档 tick、舍弃 tick 数、`conservedObservedProgressDebitGameTicks`、新期限/范围/充能上限和确认 digest。保守扣费包含此前舍弃且经仅读档、正常退出继续保留的已观察时间；`discardedUnstoredProgressGameTicks` 只描述本次加载。受保护的仅读档凭据保留这项观察，不授予自动操作，也不改变物理存档 minimum。旧仅读档凭据若缺少该观察，保持未知并拒绝自动恢复，普通文件访问仍可用。健康普通 Save 签发凭据时清除已持久扣费的观察，防止重复扣费。

插件须通过现有精确加载器、暂停初始化、Native151/501投影、接触、获准自然充能和严格 idle 检查，才能健康接管并普通 Save。缺失/变化的证明、未知观察、原预留耗尽或扣费落盘失败都会终止本次尝试；保留原动作及首错证据。离线 Store/coordinator/接触替身不证明 Unity 或真实 Save。本指南不授予执行窗口。

Load 前应对照启动日志 `Spherewright loaded module:` 中 Plugin、Core、Contracts 和 Native 的模块身份与候选/Native 元数据。日志仅从实际已加载 CLR 模块读取 MVID 和 informational version，不读取磁盘路径或游戏状态；磁盘安装一致不能代替加载身份，这些日志也不证明 Native 健康。

## 从当前存档续接既有只返航任务

`prepare_resume_owned_game(recoveryMode=resume_return_only_task)` 仅适用于已经授予的只返航任务。提供当前受保护 `resumeToken`、固定 LastExit 的准确 `expectedRecoveryGameTick` 和 `recoveryScope=recover_and_return_only`。完整来源必须等于凭据记录的当前进度边界；另一分支的更大 tick 仍拒绝。后续保全回执只有同时匹配当前主档完整指纹及同一任务/会话/动作时，才可证明准确的新边界。原检查点仅作历史证明，绝不加载。

省略 `recoveryDeadlineUtc` 则保留原有效窗口，窗口耗尽在 Load 前拒绝。提出最多3600秒的新绝对 UTC 窗口，必须另有适用的用户明确授权，并在 commit 确认披露的 digest。`returnOnlyContinuation` 披露原任务 ID、原 tick 上限、剩余 tick、原/有效期限及是否需要新增墙钟授权；必须核对 `newTicksGranted=false` 和 `newChargingProhibited=true`。不接受充能上限、回滚或旧动作终态声明；原 Journey UTC、已花时间、物品、能源和返程储备不变。 已有明确长期授权覆盖同一范围时，不再重复向用户确认；fresh digest 仍在 commit 精确匹配。安装、主菜单核验和完整存档备份完成后才开始有限窗口。省略期限时 MCP 仍核对专用的禁止充能返航回显；实机健康须等实际接管完成。

Commit 单次消费当前凭据，在同一原任务下记录有界续接。须完成 Native 暂停初始化、真实接触及严格 idle，再经普通 Save 和健康新凭据完成恢复。只允许回原母星、停止和正常保存。失败锁存同次首错并暂停，不换 key 重试、不自动续窗。精确稳定暂停保全 Save 可以保留进度及仅作证明的回执，不清隔离、不改失败结果、不签发 Load/Resume 凭据；已消费或未核销的授权仍拒绝。离线 Native 替身不证明实机健康或实际返航。

## 会话入口与所有权

1. 读取状态、本资源及新的会话、玩家快照。核对 `ownedBySpherewright`、精确会话、星球、revision、和平证据、`writeHealth`、持久 Journal、已接受和进行中的操作及已安装组件组合。明确指出失败字段，未知不能替换为零。
2. 在闲置菜单只使用授权且公布的受保护恢复，或正常新世界流程。不能猜测、枚举或传入存档名。新世界通过原生流程固定和平、1 倍、非沙盒。
3. 玩家加载世界是受限世界。导入要求精确会话 prepare、披露、之后明确用户回复，再正常保存独立受管副本。`attached_existing_save` 不声明接管前历史。
4. 写入关闭、非受管或不健康时保持只读，直到规定流程成功。原生支持或早期预览通过不等于授权。
5. Host 重启不是游戏重启，遵守[重连规则](#restart-and-interplanetary-flight)。新证据替换旧观察，不清零接受计数或未解决操作。

<a id="active-primary-after-a-researched-version-change"></a>
## 已研究版本变化后的有效主存档

`reauthorize_version_changed_primary` 仅支持未变化、有效、健康的 `29104→29131` 来源与证据 5，或 `29131→29145` 与证据 6。默认恢复要求同版本。Prepare 在闲置菜单使用当前受保护 token，确认 false，不覆盖 tick。要求精确版本对、嵌入身份、候选等于记录 tick、该版本对专用 prompt/digest、要求确认且禁止立即 commit。旧证据 5 的提示不能用于新版本对。

展示披露并获得之后明确回复后才 commit。Commit 在只读租约下重查副本、主存档、原 Journal、菜单 revision，加载前持久消耗，再证明接管及精确第三或第四次转换，之后正常重存、发新凭据。本有效凭据模式仍拒绝未知对、跳链、第五次转换、旧证据和重放。消耗后失败需要对账。

旧版本已完成蓝图历史只有在同身份、完整持久的 `29131→29145→29151` 连续版本记录得到证明（获批的 29659 试跑可延续至 `29151→29659`，从回执版本起逐段核对），且所有回执不晚于首次接管、并由加载 tick 覆盖时才能保留。读取不重写文件。下次正常进度更新保留记录并标记支持版本。部分、未知或未证明进度仍拒绝。不能清空进度或重建成功对象。

<a id="expired-planned-restart-credential"></a>
## 过期的计划重启凭据

`restartResumeAvailable` 表示来源存在，不表示未过期授权。不能改有效期、离线续期、换源或导入副本伪造连续性。`reauthorize_expired_primary` 只预览精确健康过期 ticket 绑定的主存档记录 tick 和原持久 Journal。Prepare 不携带确认、tick 覆盖，要求证据 2 及精确模式、身份、候选、源与目标、prompt/digest 回显。

展示候选与提示，等待之后明确回复，再以 `userConfirmedInConversation=true` 和该次新 `confirmationDigest` commit。Digest 是协议回显，不是让用户输入的验证码。`commitAllowedNow=false`、`USER_CONFIRMATION_REQUIRED` 不豁免其他 blocker。计划变化或过期必须重新披露，批准不能搬到变化证据上。

过期主存档仅支持已研究有向对，包括 `0.10.34.28529→0.10.35.29057`、`0.10.34.28529→0.10.35.29088`、`0.10.35.29088→0.10.35.29104`、`0.10.35.29104→0.10.35.29131`、`0.10.35.29131→0.10.35.29145`、`0.10.35.29145→0.10.35.29151`、直达路径 `0.10.35.29088→0.10.35.29151` 及精确试跑对 `0.10.35.29151→0.10.35.29659`。保留 Journal 起始版本、条目、旧转换，要求有效版本一致，最多六次连续持久转换。第六次转换仅支持精确的过期主档试跑对。有效主模式证据 5/6 的范围不变。消费票据前，必须有连续 Journal 检查点，并能在既有大小上限内写入准确转换。不允许未知对、降级或普通默认跨版本恢复。

仅在已批准的 `29151→29659` 试跑中，完整且有效的旧版本已完成 Voyager 记录可作为不可变历史读取，前提是原检查点见证与其旅程、检查点、动作、成功飞行 tick 和覆盖退役 tick 全部一致。见证必须仍为 `retired`、原生起飞已 armed、没有待重载，也没有 recovery-required tick。明确的新飞行需要替换 checkpoint 槽前，先把两份原件逐字节保存在受保护的 CreateNew 归档中，并最后写入有界哈希清单。归档或复读失败时，不替换原件或当前 ticket，并停止起飞。中断后，归档只证明旧的只读历史；当前已开始、待处理、未知或不匹配的 ticket 仍保留，并继续按原生命周期规则处理。新 Voyager 航程使用单独的 outbound 记录，绑定自己的未开始 checkpoint 和当前计划预算。普通同系统飞行 checkpoint 也可通过同一归档门禁。原同版本历史与 checkpoint 行为保持不变。此规则不增加对 `29659` 的通用支持。

Plugin 租约绑定完整主文件和 Journal，加载前持久化尝试与消耗记录。中断、失败消耗会受阻隔离，不自动重试。一次接受后轮询终态，证明受管、已保存、健康的身份、tick、原持久 Journal 和新凭据。离线测试不是实机恢复证据。

<a id="active-credential-explicitly-authorized-fixed-autosave0"></a>
## 有效凭据：明确授权的固定 AutoSave0

`reauthorize_fixed_autosave0` 只使用未变化的有效健康来源、相同受保护副本、原 Journal、已知进度下限及精确授权候选，预览固定原生 AutoSave0。要求证据版本 **6**，源、运行时、候选为同一支持版本，精确嵌入身份，`requiredProgressFloorGameTick <= minimumRecoveryGameTick <= expectedRecoveryGameTick = candidateGameTick = minimumGameTick`，并匹配专用 prompt/digest。仅此有效凭据模式可使用连续追加的 Journal 尾部，但仍要求有效健康凭据，并拒绝 saved-world-only 或 quarantine ticket。AutoSave0 候选与受保护主存档必须证明同一 Native 世界身份，并回显 `exactNativeWorldIdentityVerified=true`；原 Journal 完整保留，沿用 16 MiB 上限，prepare/commit 绑定完整内容哈希，并在 Native load 期间持有只读租约。候选必须覆盖 Journal 和 ticket 中的进度下限；主存档仍须匹配身份和 ticket tick。不能迁移或回退。

已有明确会话授权精确匹配披露候选时不用重复询问，泛化“继续”不授权另一个候选。Prepare 仍未确认且只读，commit 在匹配授权下声明并带新 digest；其他 blocker 保留。轮询一个 action，验证正常主重存、Journal、新凭据，对账已有工作，中断或未知时冻结。

<a id="expired-fixed-autosave0-credential"></a>
## 过期的固定 AutoSave0 凭据

`reauthorize_expired_autosave0` 仅使用固定 AutoSave0、过期健康来源、批准下限与精确 tick、未变化原主存档和 Journal。要求 `recoveryEvidenceVersion=3`、prepared 精确身份与候选、相同支持版本、专用 prompt/digest、要求确认且禁止立即 commit。候选必须新于 ticket 和已观察主存档；任意槽、LastExit、主存档作为加载源、迁移和回退均拒绝。

Prepare 不接受确认。展示具体披露并获得之后明确回复，再 commit 一次。持久消耗先于加载，完整文件租约和 Journal 连续性先于正常主保存、新凭据。保留并对账更新接受回执，不能重放。

<a id="preapproved-expired-fixed-autosave0"></a>
## 已预先授权的过期固定 AutoSave0

`reauthorize_preapproved_expired_autosave0` 是单独的显式模式，仅用于已有明确会话授权覆盖固定候选、受管世界和已知进度下限的情况；泛化“继续”不构成授权。要求证据版本 **5**、专用 prompt、精确身份与候选、支持的相同版本、唯一确认 blocker 和新 digest。Prepare 保持未确认且只读；commit 可以使用匹配的已有授权，无需重复询问。原过期模式仍要求之后的明确回复。两者使用相同的过期健康来源、完整文件租约、持久单次消耗、原 Journal 和正常保存／新凭据门；不能迁移或回退。

<a id="commit-discipline"></a>
## Commit 纪律

- 普通操作只 prepare 下一个已批准动作，要求 `prepared=true`、新 token、`commitAllowedNow=true`、无 blocker。只读预览是独立无 token 契约，不能囤令牌或扫候选。
- 重新授权 prepare 有意返回 `commitAllowedNow=false` 与 `USER_CONFIRMATION_REQUIRED`。仅在没有其他 blocker，且精确披露模式要求的明确会话授权已满足时，才可用确认标志和精确 digest commit 同一个仍有效的计划。该模式要求之后明确回复时必须先取得回复；在固定 AutoSave0 各模式中，只有规定的有效模式和预先授权的过期模式可使用已有匹配授权，其他模式按各自的授权规则处理。不能等待另一次 prepare 返回 true，也不能伪造 true 预检。确认只满足已披露的确认要求，绝不绕过其他 blocker。
- 直连 Bridge 脚本在同一受保护调用上下文保留 prepare/commit，不能打印、持久化 `planToken` 用于跨进程。普通 MCP prepare/commit 可按协议传递计划。只有证明零接受、零进行中操作，才能丢弃孤儿计划；可能接受就必须对账原 action。
- 使用正确哈希域。研究采用 `selectionStateHash` 的 `expectedSelectionStateHash`，不是通用 progression `stateHash`。Sorter-filter 使用根 `configurationStateHash`。仓容 `set-bans` 使用 `storageCapacityStateHash`，过滤操作可选完整 `stateHash` 严格绑定库存，或用 `storageCapacityStateHash` 允许期间继续进出货。提交时每格的过滤设置都必须与预览一致。普通移动采用 `ordinaryMoveStateHash`，升级采用 `upgradePlayerStateHash`，被动漂移和原生导航继续使用各自的观察哈希。诊断过期前先检查实际 payload 和哈希来源。
- 现有 Lab 调用器如 `Invoke-SpherewrightNormalAction` 必须同时绑定 commit 的 `sessionId`、`planetId`，不能临时手写新 payload。同阶段两次拒绝 commit 要停止调用器诊断；格式错误、响应丢失不证明拒绝。
- 每次 `spherewright_commit_*` 后，用 `spherewright_get_action_result` 轮询返回的每个原 `actionId`，直到 `terminal=true`。接受 commit 或 Host 超时均不等于完成。同步 commit 没有 `actionId` 时使用其规定终态再新读。核对 terminal/succeeded、身份、真实 ID、材料与增产点、双向边。可能接受后的丢响应、观察错误、格式断言、超时都冻结新写，不能换 key 重放。
- 普通 configure 计划的 `targetObjectId` 可选，返回绑定不是请求哈希回显。保留明确的模式专用检查。分拣器配置返回请求绑定的 `expectedStateHash`；`plannedSorterFilterItemId`、可空 target 不是配置必需字段，配置终态 `targetObjectIds` 可为空。独立验证时复用当前 Core 规范哈希，不编造回显，也不因调用器断言失败重放接受操作。
- 一个游戏写入者持有当前有限声明。交接要求原写入者停止、无尚未终态的操作或未对账结果及明确单写者交接。保留完整受保护意图、回执覆盖，包括未匹配 commit 意图。
- 格式化可选观察前，先保留 `actionId` 及其终态。普通动作回执可按已配置保留窗从观察到完成时起过期；活动、未知/恢复证据及检查点绑定飞行受保护。保留证据达到容量时，在接受前拒绝新的普通 commit，不能驱逐旧证据腾位。缺少旧回执不证明未执行。不能假定全部 DTO 都有 `capturedAtGameTick` 或编造字段；报告/脚本错误不是动作失败，应对账而不重放。保存后新查 `lastOwnedSaveGameTick`、`ownedSaveState`、`writeHealth` 和受保护恢复可用性。
- 执行前固定结果、范围、成功前缀、请求、时间、写预算、完成和停止条件。新 Lab 窗口按配置默认 20，既有十写声明保留上限和计数。所需正常保存在同预算内预留。到限冻结 commit、独立对账审计后明确重开。两次相似原生失败停止候选家族，做结构重设计。
- `wholePlanExecutable=false` 的只读结果不可执行。既有有限授权可覆盖另行批准的必要工作，但每操作仍需原生 prepare 和精确预算；不授权未批准恢复、另一个世界或正式发布。
- 采样保留原游戏 tick 截止、墙时截止及请求上限。之后零产出窗不证明此前无产出。保留失败窗、缺口、调用器时间和原证据，不自动扩预算、重启或追认通过。

直连检查字段是 **objectId，不是 entityId**（正实体、负预建造）；玩家用新 localPlanetId，配置用 entityId，转移用 storageEntityId。仍有 nextCursor 时，前 100 条缺少 ID 不证明消失。先修 schema 错误，不能重放成功建造。

<a id="research-buffers-and-inventory-accounting"></a>
## 本地操作与轻量观察

- 在 `spherewright_list_factory_entities` 或 `spherewright_list_resource_nodes` 同时传入 `centerX`、`centerY`、`centerZ`、`radius`，翻页时保留相同条件。`compact=true` 精简行内容，写入前仍须单独检查目标。实体用 `warningsOnly=true` 查询有 DSP 告警或未接入电网的设备。资源用 `kind=vein-group` 查看矿组余量和方向。
- `spherewright_get_player_state` 可用 `includeNativePhysics=false` 跳过物理报告，或用 `groundItemRadius=30` 查看 30 米内已落地的物品。`ground-to-player` 一次拾取距离小于 50 米的一整堆。把 `pickupSelector` 作为 `storageEntityId`，把 `pickupHash` 作为 `expectedStorageStateHash`。编号会复用，请在 60 秒内使用最近一次查询。缺少拾取哈希、背包空间不足、沙土或被原生过滤器屏蔽时无法拾取。
- 仅在确实希望丢下物品时使用 `spherewright_prepare_transfer(direction=player-to-ground)`。设 `storageEntityId=0`，指定单个物品 ID 和同一背包格内的 1–100 件，不能超过一堆的上限，沙土除外。两个预期哈希都用同一次完整玩家 `stateHash`。核对 `handTransfer` 与 `handTransferReadback.pileCreated`。物品可能移动、过期或被拾走。需要取回时，等落地后重新调查。
- 设置或取消单个已建分流器的优先级时，先检查完整堆叠。调用 `spherewright_prepare_configure_building(mode=splitter-priority, recipeId=0)`，指定 `entityId`，用 `stack.stateHash` 作为 `expectedFactoryStateHash`。同时传入 `splitterInputSlot` 和 `splitterOutputSlot`，取 `nativeBeltIds` 的物理下标 0–3，传 -1 取消该侧优先级。用 `nativeInputBeltIds`、`nativeOutputBeltIds` 核对方向，两个列表顺序可能轮转。`filterItemId` 默认 0，正值须指定优先输出口。核对 `plannedSplitterPriority` 的传送带**对象 ID**。预设未消除、所选端口未连接或路径无法核实都会拦截。只提交一次，检查 `splitterPriorityReadback.cargoAndConnectionsPreserved`。
- 单格铺地基用 `spherewright_prepare_configure_building(mode=terrain-foundation, entityId=0, recipeId=0)`，给出本星球坐标 `terrainFoundationPosition`，用完整玩家 `stateHash` 作为 `expectedFactoryStateHash`。在影响范围外落地停稳。目标须在建造范围内，未涂装且空闲，备好一个已解锁的零增产点地基和足够沙土。默认遇矿拦截。确实需要埋矿才传 `buryVeins=true`，检查 `plannedTerrainFoundation` 的吸附格、带符号的耗沙量、影响半径和 `affectedVeins` 每一项。仅 `willBury=true` 的矿点会埋入地下，其他邻矿可能随地表升降。目标不符就停止。采矿机、植被、建筑、待建、未知原生接口或无法确认的预览均会拦截。只提交一次，核对 `terrainFoundationReadback` 中的扣料、`buriedVeinIds` 和 `veinAmountsPreserved`。四个采矿机槽位必须始终为空，埋藏后碰撞体应高于矿点 0.4 米。埋藏的矿点不能直接采集。结果未知时禁止重放。
- 遇到 `nativeNavigationTask.matchesActiveAction=false`，先停止下达移动指令。若有 `cancelChallenge`，向玩家说明星球、目标和这可能是玩家自己的导航，主动询问是否停止这条路线。等玩家明确同意后，才可用同一会话、星球、观察到的 `stateHash` 和目标 X/Y/Z 调用 `spherewright_prepare_move`，将 `cancelChallenge` 填入 `cancelNavigationChallenge` 并设置 `userConfirmedInConversation=true`，省略其他移动选项。核对返回的确认码，仅提交一次 `spherewright_commit_move`，再读移动状态。重新查询或 90 秒过期后需重新确认。取消只调用游戏的 Abort，不强制下降。读档本身不授权取消。检查 `usesFlight` 和 `navigationStage`。若阶段、任务或输入变了须重新检查。成功取消后核对 `navigationCancellationReadback` 的原目标和 `nativeTaskCleared=true`，它不证明机甲已经落地。
- 在 `spherewright_prepare_transfer` 选 `tank-to-player` 或 `player-to-tank`，使用单个已建储液罐编号和完整 `stateHash`。每次 1 至 100 单位同种液体。取出时选偶数，取空最后一单位时可为奇数。放入时从一个背包格取料。关闭罐窗口、清空手持物、松开修饰键。液体双向转移和地面拾取都用完整玩家哈希，提交前核对 `handTransfer`，提交后检查 `handTransferReadback.conservationVerified`。目标变化、空间不足或无法验证堆叠时拦截。
- `spherewright_list_factory_entities` 可单独指定 `view`，不要混用精简模式或实体过滤。`production` 可附 `itemId`，返回原生 1、10、60 分钟产消计数、每分钟速率、窗口是否已满及背包数量。手搓可能只计入累计量。参考速率及仓库、物流站、传送带和其他设备的库存来自 `nativeUiCache`，可能过期或尚未初始化，即使为零也不能据此核算用料。 指定 `itemId` 可另读同一帧的 `selectedItemStock`，即使该物品尚无统计行也可用。分别统计仓库和储液罐、当地物流站槽位、传送带货物及玩家背包，排除在途货物、机器内部和分拣器持货。字段缺失或为空表示未知，原因见 `unavailableReasons`。每类最多 65,536 个槽位。传送带另限 64 条路径、32,768 格和 4,096 段，超出总量时仍可用 `view=belt-lines` 分页逐条检查。
- 指定 `itemId` 后，`selectedItemRateEstimate` 另按当前接网设备及配方估算每分钟产能和消耗，包含已使用的增产模式及已解锁的倍率。该值不扣除缺料、拥堵或电力不足的时间。实际吞吐看各时间窗口，统计界面参考值仍在 `nativeUiCache`。设备数据不足或实体池超过 65,536 个槽时，两项估算均为空，原因见 `unavailableReason`。
- 动作启动时若返回 `outcome_unknown`，保留原回执，禁止重放。查看 `failureKind` 和脱敏后的原因。升级失败还可看 `upgradeFailure.differences`。意外异常只公开安全的调用位置、异常类型和原因分类。
- `view=belt-lines` 分页查看本星球工厂，每页最多八条。每条 `line` 包含按运输顺序排列的传送带实体编号、路径长度、分类货物、输入输出路径及首尾外部连接。首次读取固定路径索引，货物按每条线路自己的观察时刻取样。缺少线路但返回 `unavailableReason` 表示状态未知。翻页保持相同视图和页大小。
- 用 `spherewright_prepare_build` 做只读选址时，传 `candidatePositions` 列表，含 1 至 16 个本地 `{x,y,z}` 坐标，选一种普通点建建筑或采矿机，可附朝向和模型。核对吸附位置、`nativeCondition`、碰撞、中心点供电覆盖和实际绑定的矿点。碰撞可能在原生检查前被拒绝。中心覆盖不保证最终接电。`placementPreview` 不返回令牌，选中后重新检查并单独准备精确建造。
- 要等本星球全部待建数量降到阈值，在 `spherewright_list_factory_entities` 传 `waitForPrebuildCountAtMost` 和 0 至 5000 的 `waitMilliseconds`。超时也要看 `prebuildCount` 和 `thresholdMet`，具体动作仍查原回执。
- 普通建造、采集、补充机甲燃料、手搓、玩家与普通仓库间的转移，可把 `workPlayerStateHash` 传给 `expectedPlayerStateHash`，容许手搓进度和无人机调度变化。库存、配方、队列余量、存活无人机和位置仍须匹配。生产槽等其他转移继续使用完整哈希。
- 科研移除用 `removeQueued=true`，仅限队列中唯一、非队首、没有后续依赖的科技。核对 `plannedRemovedTechId` 与 `researchQueueReadback`。不要同时传置顶或暂停参数。
- `product-to-player` 从制造台或独立生产实验室取成品。`player-to-lab-input` 向独立实验室投入配方原料或当前科研所需的矩阵。将建筑 ID 传入 `storageEntityId`。机器运行时，将本地详情的 `productionSlotStateHash` 传入 `expectedStorageStateHash`，只允许两次调用间的生产进度变化。传完整建筑 `stateHash` 时连进度也要一致。玩家始终使用完整 `stateHash`。每次 1 至 100 件，先核对 `productionSlot`，提交一次后查看 `productionSlotReadback`。取成品无需重置配方。
- 储液罐在 `spherewright_prepare_configure_building` 选 `open-tank-input`、`close-tank-input`、`open-tank-output` 或 `close-tank-output`，传 `recipeId=0` 和 `expectedFactoryStateHash=stack.stateHash`。核对 `plannedTankValveMode`、`plannedTankStackHash` 和最终的 `tankValveReadback`。孤立的 2306 水泵在重新检查、确认背包可全量回收后可拆除。
- `spherewright_get_action_result` 的 `waitMilliseconds` 最多为 5000。超时仍可能未完成，继续查询原动作 ID。查看完工时的 `builtEntities` 和 `energyObservedAtGameTick` 时刻的 `observedCoreEnergy`。遇到 `outcome_unknown` 保留原回执及 `failureKind`，不要重试写入。

## 研究缓冲与库存对账

`attached_existing_save`、`historicalCoverageComplete=false` 下，缺少首事件不证明从未制造。保留完整旧条目前缀、`durableThroughSequence`、无 pending、无 persistence error。操作不必新增 Journal，不能强求每次 +1。不能重放完成制造或补造跟踪前历史满足断言。

保留 `mechaResearchItemBuffer`、`autoManageResearchItems` 和前后 progression。每物品 **3600 点** 不是额外背包栈。正常管理可退回整件，余点不能向上取整；这不允许接受任意库存增加。数量、触发、操作边界不明就停止新写。

`get_progression_state.nativeTechnologyCatalog` 独立列出原生科技原型 ID、名称和是否存在存档状态；只有 `coverageComplete=true` 才能把条目视为支持版本的完整原型目录。`hasSaveState=false` 表示存档进度未知，不代表已解锁或可排除；旧版或缺失目录同样是未知。各项等级、排除理由和实际用途仍须分别核对。

`get_recipe_catalog.nativeItemCoverage` 和 `nativeRecipeCoverage` 分别核对原生原型声明数量、采集 ID 的唯一性与集合，以及原生查找身份。只有对应的 `coverageComplete=true` 才能将该列表视为完整；缺少覆盖结果是未知。原型完整不代表物品已分类、生产、运输或使用。

研究完成前采集 `completionItemRewards`（最多 32 条）。它不是交付回执；null 或缺失是未知，空列表是已观察无奖励。保留顺序和重复条目，对账 `unlockTick`、完整库存与增产点、缓冲和容量。交付未知、溢出或多个可能来源使增量未解决。绝不重放完成操作。奖励不是手工或生产，不得创建、补记首次生产 Journal 事件。

可通过 `prepare_select_research(researchPaused=true)` 暂停原生科研，传入现有队首 `techId` 与新鲜选择 hash。`researchPaused=false` 恢复科研。须核对准确 `plannedResearchPaused` 方向与 version1 回读，只提交一次并保留原动作终态。同 tick 验证保全完整队列、已上传进度、背包/燃料/手持物品及每一份科研缓冲点数。暂停期间原生自动供料仍会把随身所需矩阵收入科研缓冲，航行准入前应核对背包与缓冲状态。

所需施工科技排在无关研究之后时，先检查完整原生队列与前置条件。公布支持时，`prepare_select_research(prioritizeQueued=true)` 可经原生队列业务路径，把已排队、前置完成且不在队首的指定科技移至前端。其余顺序、已上传进度和库存保持；暂停、重复或不合格队列拒绝。只 commit 一次，轮询原 action 到终态，保留即时 `researchQueueReadback`，再新读研究及材料要求。重排不完成研究、不供应物品，不能清队列或写科技字段绕过阻塞。

核对运行时物品身份：请求 `itemId`、返回 `itemName`、`get_recipe_catalog` 输入输出必须一致；否则丢弃诊断，不能为错误物料 commit 供给修改。

核对单位：研究站缓冲为点数、每物品 3600，普通库存为 items/1。电力 `power-generation-current-tick` 绝非燃料库存；旧 Plugin 即使错报 items/1 也必须排除。`unitsPerItem=0` 无转换含义，禁止除零。整数有封顶，能量总数用完整宽度电力汇总。

原生生产是滚动 600 tick 窗口，不是区间账本。不能累加重叠窗口，或对有缺口窗口套完整区间不等式。重叠、缺口和库存观察区间分别保留。流入下限低于目标是无法下结论，不是上限失败；零 `P=C` 或满库存都不证明持续供给。修正标准不能追认旧窗，固定目标、容差、缺口清零规则不变。

<a id="rear-pickup-on-mixed-input-belts"></a>
## 混合输入带的尾部拾取

`beltCargo.rearPickup` 观察所选开放尾部的原生对齐包。排序段总量不是队列顺序，无对齐包不是空，unavailable 是未知。新读取双向站输入、needs、容量：原生输入不能跳过不需要的包，storageIndex 是上次接收槽，不是输入过滤器。

以重复包、needs 证据诊断持续阻塞。一个水源不能使共享带变纯。容量增加只是有限排空，必须证明持续源与汇；不能清库存制造吞吐，也不能重放部分路线。

<a id="energy-and-approach"></a>
## 能量与接近

移动、采集、建造、飞行前检查核心、燃料舱、可用燃料和充电路线，使用原生补燃料 prepare/commit 和守恒证明。`acceptedAsMechaFuel` 是原生证据，不靠记忆燃料棒名称；null 是未知。热值不证明范围、燃耗。不能反复探测耗尽核心。已稳定 Walk 就取消恢复意图。有限即时新读、prepare 重试只适用于确定未接受请求，不适用于未知 commit。

原生翘曲器舱为空时，以完整玩家快照的新鲜 `stateHash` 和精确 `count=min(20, fresh 包内1210数量)>0` 调用 `spherewright_prepare_supply_mecha_warpers`，再用原 UUID 调用一次 `spherewright_commit_supply_mecha_warpers`。原生舱须为单个空 `Filtered` 格，filter1210 / stack20，count/inc 为零且无禁用格，玩家须存活、着地且空闲。一次 `Mecha.AutoReplenishWarper` 保持现有 `autoReplenishWarper` 设置，不消耗翘曲器。查询原 action 的 `mechaWarperSupplyReadback`，核背包/舱 count/inc 与设置守恒。after 字段、`actualStored`、`nativeReturnedSuccess` 未证明时保留可空未知，`readbackComplete` 标明即时同步边界。超时、断线或结果未知时只核销原 action，不得再次转移或换键。

`prepare_move` 校验目标，不证明通道；`prepare_harvest` 也不证明接近通道。采集前以有界切平面路径点把观察到的障碍留在玩家身后。

采集准备在 `plannedPosition` 披露原生站位，由当前资源半径、实时 RTS 机甲半径及原生间距 0.6 米计算。植被产量按现场植株尺度及原生植株标记计算，每项数量对应其原生命中概率。以原回执和新鲜回读核对实际入包。采集接近在原生到达或产出、节点减少前使用相同 **180/600 游戏 tick** 进度窗。原地正常采矿不是停滞；缺电时暂停，恢复后重置。真实终态停滞保留原 action，不能重放、传送或内置寻路。

`prepare_move.surfacePreview` 是最短弧建议证据（最多 64 m、65 样本、130 射线），不是原生寻路或路线净空。Partial、unavailable、缺失是未知，不是干地。通过也不预测控制器或样本间净空。终态后要求实际稳定 Walk、低速和足够能量。

较长或不完整观察的过水，只能由外部选择一次连续原生 Move，目标必须是在当前受管世界重新观察、此前验证的 Walk 落点，带障碍证据、有限过水和恢复储备。建筑存在本身不是 Walk 落点。禁止建立中间水上目标；这不会把 unavailable 变干地证据，也不是未知岸线的通用例外。轮询同 action 至终态并要求 `movementState=Walk`；失败或非 Walk 到达立即停，不重复同目标。

完整观察的短过水可在途中有水。要求 `state=observed`、`unknownSampleCount=0`、`arcLengthMetres<=64`、完整间距 `arcLengthMetres/(samples.Count-1)<=1`，末尾干地后缀至少 4 m。后缀每点需 `groundHit=true`、`waterHit=true`、有限非 null `groundBelowWaterMetres<=-0.1`，且无岸线风险。采用 `arrivalTolerance=1.5`，不要强制 0.5 m；半径归一、三维距离会占用容差。容差要高于径向差并留停止余量，干地后缀还须 ≥`2*arrivalTolerance+1` 米。不能扩大失败操作容差重放。这仍不证明 Walk 或净空。浅水终点、缺样、partial、unavailable 均不合格。对精确审阅目标重 prepare、重核证据、commit 一次、轮询终态。失败或未就绪落点即停，保留 action；不能扩成候选扫描或自动寻路。

这是 Move 接近规则，不是建筑放置门槛。移动预览通过不批准建筑占地。已在当前原生建造范围内就不要额外 Move。全占地原生地面、碰撞、科技、材料仍必查，不能用路径样本覆盖 `NeedGround` 拒绝。检查真实 `plannedPosition` 的电力覆盖。

成功移动后原生减速可能需要有界只读稳定等待，例如最多八次、间隔 250 ms，而非额外或重复 Move。会话 revision 不是接受操作计数。已接受命令要继续轮询，不能竞争发命令。

<a id="stalled-move-recovery"></a>
## Move 停滞恢复

- `position_stalled`、`route_stalled` 终态后不重复同目标。
- 检查附近对象，包括带、分拣器。重合位置也保留不同 ID。用当前目录、检查确认物品，粗半径不是水平行走占地。不完整、过期分页不能排除障碍。逃出后留在障碍簇外，再穿同障碍不算新路线。无独立授权不能拆工作产线。
- 单个可识别障碍：切平面投影远离方向，prepare 一个表面目标，约 **5 m**。
- 多个或未知障碍：两个正交切平面轴，最多四目标 `+u,-u,+v,-v`，约 **4 m**，每方向一次。每次轮询终态，首次成功即停，四次全失败停止搜索。
- 登陆舱属于植被，不保证是工厂实体，保留四向回退。
- 原业务已可 prepare 时执行业务，不继续驱动至中心。

所有恢复复用 `prepare_move`、`commit_move`。禁止传送、输入注入、写位置或无界寻路。

<a id="construction-and-production-lines"></a>
## 建造与产线

安装的 `prepare_build` 公布 `initialSorterFilterItemId` 时，在新普通 2011/2012 分拣器连接混料源**之前**设置它。要求 `plannedSorterFilterItemId` 精确等于请求的非零过滤；缺失或不符不是获准计划，应安装匹配 Plugin/MCP 后新 prepare，不能 commit。零明确表示无过滤。原生预建造在第一次拾取前已携带过滤，完成时验证过滤/标记及两端。后配置不能撤销已送入的污染。旧服务没有该参数时，必须在独立过滤动作完成期间证明源为空或隔离；不能假定能赢过活跃混料带的时序。过滤也不能消除上游其他物品的队首阻塞，应诊断或建设真实专用供应后测下游交付。

合法仓储位置不是完整模块方案。优先完整有限模块原生预检；普通增量施工也须在消耗建筑前声明进出路线、过滤、电力和完整材料预算。新端点一旦可读取，就验证剩余连接。路线失败时先对账、复用已建对象，再提另一仓；不能隐藏对象、清库存或把更多模块当作吞吐。

建造终态成功与无人机空闲是不同事实。Working 计所有存活非空闲无人机。先核对返回对象、材料、连接；下一步需空闲时使用有界读取，例如最多 20 次、间隔 500 ms。仅以新哈希继续未提交部分，不能重放完成路线或模块。拆除后 ID 可复用，必须重查物品、姿态、端点。

不能对每次普通建造或保存都强加所有无人机空闲。已有成功终态读回、玩家静止健康且待建、待修目标为零时，返航中能否 commit 仍由原生校验决定。保留初始空闲边界与独立阶段就绪审计。这不允许操作重叠、未知结果或省略哈希。

`INVENTORY_INSUFFICIENT`、`NotEnoughItem` 后不能库存不变重试。通过正常制造或转移取得材料，按相同显式端点重查完整路径。材料检查可能先于其他失败，不证明放置。旧 Plugin 可能记为位置无效；混合、未知、占用、覆盖错误保留各自诊断。

新分拣器由原生成本、终态、身份、过滤和连接证明建造。`sorterEndpoints` 是未来放置几何，不是运行时序。即使 `sorterEndpoints=unavailable`，也查 `pickTargetObjectId`、`insertTargetObjectId` 和双向连接，不能把成功终态改成失败；也不能豁免原生 `prepare_build` 拒绝。电力和实际货物流另证。

建立 pending-readback，绑定原 action、新成功终态、唯一返回新 ID、计划源与终点。仅允许该证明对象在两端新增预期双向边，保留全部旧边和其他配置。两物理端点槽位均证明后才完成本地步骤。不能宽泛略连接、放行未证 ID，或未计新增边就做零变化断言。后检查异常不授权重放，新对账后只继续未提交后缀。

有条件时使用原生槽位姿态与外向方向；带虚拟姿态不知道物理占用。追踪所有允许物品通过的双向路径，完成相关分页。矩阵用研究站，不是制造台。当前 `buffers` 不观察带货物，空列表是货物未知，不是空带。不能清库存制造需求并声称输出。

详情 `beltCargo` 要求 observed；缺失、unavailable 是未知。带保护区的 512 格段可能与邻段重复，不能相加，也不是整路升级货物保留证明。

`materialInventoryObjectIds` 最多选 256 对象、64 路、总 32768 格、4096 成员，每路最多 8192 格、512 带。每路只计一次，包括选择外成员，不能按选择比例摊分。要求相同会话、星球、tick，无缺失或 unavailable。支持带、仓储、罐、分拣器、制造台、矿机、物流站及普通火力、核聚变燃料状态；订单不是库存，电力缓冲必须排除。电力节点（`power-node`）、其他发电机、研究站不支持。切片不证明流量，不同 tick 不能拼成同 tick 库存。

`tankFluidCount` 显式零证明空，null、缺失是未知，空 `buffers` 本身不是零。液体缓冲和标量是同份库存；单次排空不是持续氢汇证明。

仓储预览逐格绑定过滤设置。`set-bans` 禁尾部输入，`lock-occupied` 保留已占格，`filter-empty-or-matching` 保留真空或同物品格，`clear-filters` 清预留而非物品。混合输入开供前先预留容量：filter0 不证明格子为空，lock-occupied 不预留空格。两次成功配置之间的到货可占据预期空间；`storage_configuration_unchanged` 不证明目标预留已存在。重新检查过滤预览，不能重放相同请求或使用分拣器配置哈希。公共缓冲不是原生格号，保留精确数量、增产点、拓扑、投影过滤。

若批准有限容量调整，声明移动精确物品数及要恢复的原 bans。Bans 不是全局冻结：TakeItem 向前搜索，全部禁格仍可被普通分拣器取出。转移后重查，若声明恰一保留输出格就证明恰一个匹配投影过滤，保留其他格，仅规划未完成步骤。不能反复移库存或加有限仓储假装持续需求。

已有 sorter-filter 保留持货、运动，只改未来拾取。确认 `componentKind=inserter` 且字段存在的 `filterItemId=null` 是无过滤，请求 `filterItemId=0` 清过滤，两种表示不同。字段缺失、检查失败或非 inserter 仍未知。保留接受操作，绝不重放。改过滤不需要重做建造路径、放置预览。

`storageConfigurationReadback` 是同步原生配置边界，不是之后轮询时刻，不要求跨 tick 库存相等。例如终态转移 `600 -> 580`、之后 581 可能是后续原生流动；保留原转移终态并单独调查，不能作为持续供给基线。转移使用 `storageEntityId`。

不能仅因建筑存在宣告产线完成。证明已解锁配置配方、真实供电、输入运输或消耗、目标非零输出在有界 tick 增加。持久 Journal 可支持但不替代。批准里程碑后正常保存并验证保存 tick、健康。

<a id="power-and-fuel"></a>
## 电力与燃料

`configurationStateHash` 不是通用静态拓扑指纹。保留完整 before、probe、after 快照，对比身份、位置、旋转、电网、连接及其他静态字段。只有已识别发电缓冲的非负整数数量可变化，角色、燃料物品名、单位、增产点仍保留。无法解释的哈希继续阻止计划，不能重写返回哈希，每个实际操作仍新原生 prepare/commit。

`power-generation-current-tick` 不是燃料库存，零不证明燃料空。`isWorking=false` 不权威证明发电机停止，无独立燃料观察时数量未知。原生 `energyCapacity` 是动态观察，不是成员拓扑。独立比较受影响消费者、发电机成员，保留批准容量下限和供电比例及变化；这些值都不证明燃料库存、燃耗、连续性，变化本身不证明原因。Null 不证明断网。

公布时，详情 `inspect_factory_entity.fuelPowerState` 的 bufferedFuelCount 是物品，loadedFuelEnergyJoules 是能量，不是额外燃料。缓冲与已加载 ID 可不同，null、unavailable 是未知，零缓冲不代表无余热。材料切片需切片 tick 的 fuelPowerState。操作哈希不变，容量、当前发电为 J/t；额定计算不是真燃耗或持续分配。禁止为观察而调用修改能量、发电的原生方法。

采用当前原生 `fuelPowerProfile`，不能套记忆额定值。`fuelEnergyUsePerTick * 3600 / fuelHeatValueJoules` 是额定基础消耗，不是实发电、燃料库存或持续供给。这些火力、核聚变额定值不能给未建或未供燃料发电机信用。没有有效负载时增加发电机不会成倍增加燃耗，先声明有用需求与独立测量窗。

预算既有完整基础负载加全部剩余计划需求，包含闲置机器、充电、外送和新覆盖设备。不能等有利容量尖峰或忽略缺口。Power `energyCapacity` 是当前 tick 可用发电，不是不可变装机拓扑。保留解释变化，实际发电、容量、燃料分别成立。

Foundry 机器电力采用吸附 `site.machines[].position`，不是 `site.origin`，也不是另一设备的精确位置探针。不能把正面或负面结果跨偏移套用。检查真实 `plannedPosition`、明确覆盖余量及真实计划消费者，不能用代理机器替代；完成后核对消费者真实网络、供电。几何缺失是未知，不允许建造。

纯节点 null 详情不证明无网，读取完整汇总和成员。规划风机时两两至少 10.5 m，检查所有计划对。原生放置、电力门槛保留，不授权移动、重建成功对象。

有限额外仓储不证明持续供给，低于声明需求限流也不证明目标。保留失败窗、采样缺口。瞬时电力或燃料库存不等于长窗验收。

发电单位单独用 J/t。isWorking=false 不权威证明停机。纯节点可无网络详情，新塔可能合网改 ID；先对账完整汇总、实际成员数、覆盖、拓扑。缺证据或无法解释变化仍须停止。

<a id="bounded-blueprints-and-upgrades-development-subset"></a>
## 有限蓝图与升级（开发子集）

当前服务公布 `spherewright_get_foundry_plan` 时，用它检查目标速率、共用上游需求及机器规模。读取 `phase`、`executable`、`remainingChecks`：材料草案不批准选址，也不是可执行施工计划。电力/成本排除运输与供电设施，有限库存不证明持续外供。`planHash` 不能作写 token，材料哈希未变化也不能跳过新 prepare。

工具公布可选 `site` 时，只选一个明确地表原点和有界网格（最多 32 台机器），读取全部吸附位置、原生放置条件、计划内重叠及全案库存缺口。`machine_previews_clear` 只是一 tick 的机器评估，不是已有物流供电的工厂。`assessmentHash` 不能当状态哈希或 commit token。玩家介入、重启后重新评估，每次普通施工新 prepare；不能囤 token 或无界轮询替代网格。

Foundry 或蓝图预检返回 `site.power` 时，读取覆盖、分量预算及全部 blocker。它保留现有完整工作/待机/当前基础需求、充电、新覆盖但无电的消费者及外送，并计计划负载；新增发电仅给原生风机信用。`unavailable` 或边界/歧义是未知，不是剩余电力。独立捕获哈希及 `base_load_budget_ready_at_capture` 仅供判断，不是施工 token 或持续燃料/输出证明；仍须原生检查及建成对象的实际电力读回。

`get_blueprint_builds` 不给 buildId 时仅返回简短汇总。续建前指定一个精确 buildId，取得新世界对账与 stateHash。普通保存/重启丢失旧 plan token；使用 `prepare_blueprint_build(resumeBuildId=...)` 和新进度/玩家哈希，不替换代码或选址。完成对象绝不重提；实体、连接、回执变化或缺失，游戏 tick 过旧或提交结果未知均阻塞续建。不能重放整张蓝图，也不能从外观相似推断安全。

蓝图全部对象完成后，鲜读进度允许机器、仓库及传送带新增指向独立已建外部实体的双向连接，同时仍要求原内部连接全部保留。蓝图对象之间的意外新连接、原连接变化或缺失、未建成外部端点及蓝图闭合分拣器上的新增连接仍会阻塞。外接连接本身不证明物料流转或成品送达，须另行观察。

分页读取精确 buildId 时，先传 `page={offset:0,limit:100}` 并保留返回的 `stateHash`；后续每页使用 `nextOffset` 和同一 `expectedStateHash`。状态变化会返回 stale，须从第一页重新读取。对象和场地行保留原索引；每条连接只出现在包含其 `fromIndex` 的页。超过 256 对象的精确进度和读图自动分页。材料和供电汇总覆盖整图。大型回复把每个功率组件放在该组件最低计划索引所在页。单独读取最多 256 对象的 Foundry 组合计划。

蓝图检查、导出仅为数据，`executable=false`。导出最多 256 个、64 m 内明确完成对象；检查限代码 256 KiB、压缩 128 KiB、负载 1 MiB、8 区域。对象计数须符合受支持的二进制记录。蓝图施工默认整图，遵守存档批量建造容量及原生建造距离。未知内容、设置拒绝，元数据不可信。不支持的对象类型、内容、配置和已支持形态的连接问题在错误消息中给出 `objectIndex`、`itemId` 和 `field`；选区导出遇到不支持的对象时给出 `objectId` 和 `itemId`。整文件结构或大小错误不一定指向单个对象。复制 storageConfiguration，不复制货物。检查 `inputEndpointFacingDot/outputEndpointFacingDot`，负值表示背向，不允许绕过 `TooSkew`。

玩家可以提供原生蓝图码，或明确指定含该代码的文本文件。外部 Agent 在自己的工作区读取指定文件，以 `blueprintCode` 发送完整蓝图码。先检查整图，再根据当前行星的工厂及地形观测选择候选位置和 0 至 3 的 `quarterTurns`。对每个候选点，把所需输入和输出端口对应到实际供料及收货设施，检查原生场地供电、电网余量和整图材料与施工预算。记录选定布局返回的选址评估耗时，施工后保留图外供料、实际供电、首批成品和逐件回执。

分页读图和场地时，先传 `page={offset:0,limit:100}`。后续沿用同一代码、场地和玩家哈希，使用前一页的 `nextOffset`，并以首页的 `page.stateHash` 作为 `expectedStateHash`。场地、解锁或背包预算变化后须重新读首页。场地评估哈希与原生检查仍覆盖整图，连接只出现在其 `fromIndex` 对应的页。供电和计时各自取当前读取的样本。当前对象上限内，省略分页仍返回整份结果。

可选选址最多 256 显式对象、闭合内部端、无环依赖，检查完整原生成本、解锁、范围、地形、碰撞、电力。原生 `SnapTropic` 可调整跨回归线网格，返回逐对象姿态需重新批准，对齐不豁免检查。不能重放完成对象，也不能连续循环附近锚点应对重复拒绝。

有限 `prepare_blueprint_build` 绑定完全相同的代码、选址、评估或精确 `resumeBuildId`、新进度、新玩家哈希。省略 `maximumObjectsToSubmit` 或设为 0 时继续整图的剩余部分，指定较小正数会在该批次后暂停。使用一个 UUID 键及时 commit，轮询原 `actionId` 至终态，保留 `buildId` 和逐对象回执。每 tick 最多提交一个依赖已就绪对象，使用正常材料、无人机。批次暂停不是全完成；只续建未完成部分，绝不能重放整张蓝图。对进行中的普通蓝图使用 `prepare_cancel_blueprint(pauseOnly=true)` 主动暂停，须绑定原动作并核对 `plannedBlueprintPause=true`；默认取消也只停止未来提交。待建无人机可继续完成；续建须对同一 buildId 重新准备。受保护预写进度在恢复前对账身份、材料、配置、双向和自由端拓扑；重启不恢复 token，也不允许重提完成对象。未知隔离写入。

Foundry 材料读取不可执行。机器网格通过不含物流、电力设施和持续供应。显式蓝图组合绑定原 `foundryIntent`、其带物品/方向/对象索引/原生槽的 `boundaryPorts`、精确阶段数、全成本依赖、逐物品流和自由边界。读取 `construction.canPrepare`、全部 blocker、`blueprintSite.power` 中的独立原生电力及额定 `transportBudget`。`transportCapacityVerified` 仍 false，阻塞分配可低于需求。基础 2011/2012 跨度额定不是实测吞吐，堆叠 2013 阻塞此组合。将相同代码、选址、`blueprintSite.assessmentHash`、意图，以及作为 `expectedFoundryPlanHash` 的 `construction.planHash` 用于既有有限 prepare/commit；完整图、成本、电力、运输规则重新检查。恢复只提供 `resumeBuildId` 与新的进度/玩家哈希，不能替换代码、选址或意图，剩余电力不重复计完成对象。

升级仅公布有 Native 证据的制造台更高档、精确 `2309→2317` 化工厂配对或普通 `2011→2012`。化工厂必须由实时 Native ItemProto 证明 `canUpgrade`、双方 `Upgrades` 相同、`IsUpgradeOf`、精确 `GetGradeItem`、目标档位更高、两端均为 assembler prefab 且都报告原生 `Chemical` recipe type，并且目标已解锁；仅有配方不能证明可升级。fresh prepare 与 commit 会重复校验，Native 证据缺失或不匹配时拒绝。需一整台目标设备和返还空间。分拣器两条真实连接必须双向，不能只看缓存目标。原生 STT 不是游戏 tick：`max(10000,inserterSttRaw*span)`；基础理想周期 `max(4,ceil(2*STT/10000))` 是额定，不是实测。制造台进度重置，分拣器比例缩放。保留即时 `upgradeReadback` 和物品 delta，新读取实际结果 ID、产线、电力、流量。不能重放成功建造修调用器断言。

分拣器时序按档位区分：`inserter` 的 `progressRequired` 是原生 STT，**不是已过游戏 tick**。与同物品目录的 `inserterSttRaw`、`inserterGrade` 对照；支持跨度 1–3 的原生 STT 为 `max(10000, inserterSttRaw * span)`。已验证目录中，普通 2011 基础值 200000、跨度 3 得 600000；高速 2012 基础值 100000、跨度 3 得 300000。不能把高速枚举套普通分拣器，也不能仅以此值诊断停滞。基本单物品档满电理想周期为 `max(4, ceil(2 * STT / 10000))` 游戏 tick（普通跨度 3 为 120），不是实测吞吐。缺料、输出阻塞、电力均可降低实际速率；仍须核对原生终态、材料、精确双向端点、过滤、实际功率和流量。调用器后检在原生成功后失败时，保留原 action 并唯一读回完成对象；**绝不能重放成功建造**来修复断言。

拆除仅公布子集。空默认 2101 要全部 30 原生格为空、默认，无堆叠、连接、预建造、缓存引用，不自动重建。空 2001 链头最多 16 带、512 格，完整空独立路且无外部引用。先正常断开外部分拣器，不能移中段或相连尾。原生返还、幸存对象证明仍必需。

空仓回收将相关原生池完整扫到游标，每池最多 16,384 槽。超出完整扫描上限或原生池结构不一致时，拒绝结果会列出实际游标。

迁移风机时先检查单座已建2203和玩家，再以 `prepare_dismantle(previewOnly=true)` 读取 `windTurbineDismantle`，核对发电损失、预计电网、受影响/断开供电连接的消费者及未满足条件。对准确风机重新执行普通准备/提交，要求 `windTurbineDismantleReadback` 证明目标消失、建筑物品精确回收、增产点/世界对象/连接保全及电网连接核验。超时或未知结果持续保留原动作。成功回收后再检查当前库存和选址，独立准备普通建造。原生重新编号后通过实体成员核对电网。

<a id="governor-measurement-and-acceptance"></a>
## Governor 测量与验收

只读 `spherewright_get_governor_plan` 对 1–32 个明确的新读来源对象比较实测需求、缺口和成本排除项。星球速率要求相关生产者完整归属。采样前选定周期：默认 600 或 3600、原生六 tick 对齐计数；要求匹配回显及三个不同、独立且非零的窗口。验收要求稳定非零实测基线、预声明目标/容差及至少十游戏分钟（≥36000 合格游戏 tick）；仅返回提案不验收该长窗。源、会话、观察物品范围、周期变化清历史。

仅规划目标变化可请求实测两倍。锁前只重新定价目标速率保留不变来源历史，但须重编译、新核对新 proposalHash，在任何扩建写入前锁定。基线不稳定仍不稳定，不扩大容差或重试至好看样本。已锁目标、容差、规模不可改，原目标、容差、规模保持不可变。

写入前要求持久服务端 `validationBaselineProposalHash`，同源、同 revision、3600 tick 内。禁止客户历史速率或编辑归档。

Governor 公布可选 `parallelExpansionBlueprint` 时，提供一个明确蓝图代码、选址与自由边界端口，以比较新增产线。仅就绪非零基线可比较：速率为**目标减实测基线**，绝不是目标减缺料瞬时速率。读取 `parallelExpansion.intent`、完整 Foundry `plan`、所有施工/电力/运输 blocker 及各方案 `costScope`。全部显式模块对象均计成本；未规划外部供给/输出连接及额外发电仍排除在成本外，并非免费。就绪比较仍只读：扩建前锁 Governor 声明，再用相同代码、选址、返回意图与施工哈希走既有新鲜 `prepare_blueprint_build`。部分完成、取消、重启保留同一有限 buildId，不重放模块。扩建后吞吐观察省略可选布局，保留锁定声明哈希，新读完整扩建来源；重启清空全部观察信用，持久锁定声明只能经覆盖它的受保护计划恢复来恢复。

执行、采样保留同一锁。只有健康计划受保护恢复、相同受管身份、版本、Journal、原 ticket 下限覆盖锁才可恢复。重启总将连续观察清零；`durable=false` 描述采样，不否定持久声明。存储缺失、损坏或锁前证据是阻塞，不允许扩建后重新锁。

计锁定原生窗口连续并集，重复、墙时不加信用。缺口、无效速率、源变更、采样健康未知清进度。Governor throughputValidation.resetReason 是上次重置历史，不是当前失败标志。一起读当前速率、区间、容差、归属、健康、连续 tick；重复文本不是不同独立失败窗口。采样缺口不能恢复旧信用。

`targetChainFindings` 具备目标诊断、所选对象或上游路径证据；`unattributedPlanetFindingCount` 保留其他星球发现，不能假装它们已解释选定产线，也不能丢弃警告或声称矿已修好。目标链发现及真实供给速率缺口仍须诊断。`currentWindow` 是生产区间，所选缓冲变化有独立库存观察区间，不能改称生产窗。600 tick 计数每物品对应每分钟 6，3600 tick 对应每分钟 1。诊断仍按原 600 tick 保持新鲜，实测电力、目标链发现、归属与写健康仍是验收门。

长周期改善分辨率，不允许放松 10%、改进行中实验或重解释失败。连续 ≥36000 合格 tick，加要求时精确两倍、≤10%，仅为吞吐证据，不是整体平衡或逐 tick 健康。保留失败窗，源守恒、自动供给、真实运输、保存恢复另证。

`output_blocked` 的 `output_buffer_capacity` 是下一批准入阈值，不是物理仓储容量：`101-q`、`9*q+1`、`19*q+1`。短窗例外要求停止、满电；速率、电力、容量未知不合格，其他情形仍需完整周期。无诊断不证明持续供应，不能清库存抹诊断。

`stocked_logistics_boundary` 的 `configured_route_supply_total` 不是可用未预留库存，`logistics_dispatch_state=unproven` 不证明派送或原因。改物流、扩矿前检查原生订单、机队、路线进展。

读取另一星系中已知受管物流站时，复用 `spherewright_inspect_factory_entity`，传 `ownedRemoteLogisticsStation=true`、精确正数 `objectId` 及已存在驻留工厂的星球。不自动选择、不加载或创建工厂、不读取远端几何/材料切片，也不因此取得远端写入权。须核匹配的物流站详情回显；缺失或旧 Plugin 覆盖为未知。所有站点 prepare/commit 仍要求玩家实际本地星球及精确距离。

用有界 `logisticsStation.activeVessels`（`coverage=native_active_work_ship_data`，最多32条）保留原有限窗运输观察，区分完整、截断与未知。读取真实 `shipIndex`，不能用会压缩的数组索引冒充。`ownerGId/shipIndex/gene` 可重复，不是跨保存/恢复的永久航次 ID；`direction` 是离开/返回归属站，`t` 是阶段参数，不是 ETA。不公开运输船坐标或私有 `StateToken`。船移动、货物归零、一次到货或配置正确均不能关闭持续路线门。事前声明数量/速率、库存/能量/翘曲器趋势及覆盖多个原生完整运输周期的窗口；证明真实采矿、双边交货、母星实际消费和正常保存恢复后继续运输。运输船货物、订单不能加入物流站库存。

现有物流站机队 prepare/commit 也支持原生翘曲器 `itemId=1210`。须核新鲜的原生运输船曲速科技、真实 `warperCount`/容量、背包零增产点物品、完整玩家/机队哈希、本地距离及双边数量/增产点守恒。这是正常计数器转移，不注入物品，不新增远端写工具；转移结果未知只核原 action/key。

<a id="native-free-ground-belt-route-choice"></a>
### 原生自由地面传送带选择

默认 `native_grid` 适合网格对齐直线末段。显式 `beltPathMode=native_geodesic` 选择一个原生地面路径，不是自动寻路。要求 `plannedBeltPath.routingMode` 和完整原生路径检查，不修改玩家命令。本身不启用已有带覆盖，不证明两个分拣器连接。不能省端点 ID 绕 `belt_path_existing_overlap`，原生覆盖复用不自动修既有世界。

DSP **经度网格间距随纬度变化**。固定赤道行列公式不是权威 `native_grid` 路径；原生吸附、转折、去重会改变点位及数量。将有界纸面候选与完整新鲜 `plannedPath` 和 NEW 预算对照；不匹配必须拒绝，不能忽略意外点。占用拒绝不证明完整原生放置检查已执行。`OutOfReach` 需要单独检查的短距离接近和新建造 prepare，不能扩大距离或重用 token。即使 `shoreRisk=not_detected` 仍可含浅水样本；选择步行目标前核实际地面/水面证据。合法带路或纸面三格间隙均不证明最终分拣器连接。

**自由端点在路径生成前先吸附，包括 `native_geodesic`。** 请求坐标的无碰撞球面插值不是原生路径。纸面占用、点数、材料、连接估算前先考虑两端吸附，再核完整新鲜 `plannedPath` 与预算。被拒 prepare 没有返回路径时，不能编造吸附坐标或假定报错点索引对应纸面点。退役被拒候选；不能重试未变化目标、移除端点绑定或改已有产线绕过占用。

仅源覆盖的原生 2001–2003 子集要求同档、零倾角、自由输出、开放路径、最多一条输入带、新 ID 与哈希、唯一中心、有界旧货物证明及至少两 NEW。零成本、不移除锚点留在原生检查、创建中。此仅源路径拒绝终点覆盖、占用输入合并、替换或升级锚点、高架及闭路。创建须同帧保留完整旧货物、路径，只允许原自由输出变为与新预建造双向边。地面 2001 空终点复用另需不同完整空开路、自由输入、精确 `destinationBindingMode=non_removing_belt_cover` 和 `empty_open_path_native_geometry_v1` 回显；两完整旧路、所有旧边仍绑定。无人机完成后有序成员必须恰为源 + NEW + 终点，无额外实体或旧边丢失。唯一带供源例外是单独证明无电空钛矿机，不允许泛化带供给、带货拼接。源保留要求整路原生旋转和碰撞体证明，不是任意四元数容忍。证明未知隔离写入，绝不允许重放。

花费路线预算前检查源、桥、消费端。合法带不证明分拣器，球面对角虚拟朝向可能拒绝网格设备，优先直线末段。不要求建造前整链通过时，在最小批准接口测试前缀后先 prepare 关键分拣器，再建剩余路线。该前缀不是整路通过，预测基方向不是原生批准。

分拣器米距离、原生格跨度独立：带与设备 5.5 m、3.499 格；带与带 5 m、3.2 格。`TooFar` 不是 `OutOfReach`。加中继前检查明确已有内部带段、方向、货物、物理空槽、全部旧双向边。几何不是原生放置批准。保留整条成功路线，每新端点对只 prepare 一次，拒绝即停；不任意搜邻居、自动改路或重放。

精确、回退诊断分别保留 `nativeChecks`（真正调用 DSP 放置验证数）、`lastNativeRejection`、`lastPreNativeRejection`。零次表示放置未知，旧 Plugin 可能只报最后精确槽位错。候选数不是原生放置次数。读取 `candidate_validation_rejected`、`bestFacingDegrees=unknown` 等阶段原因。不能重放不变端点对、放宽门槛。回退不含火力电站，旧版本还拒绝双带插值，新版本可公布 `native_two_belt_segments`，要求两几何绑定、最多 64 原生路径区间，闭路拒绝。原生 quarter-turn、两次曲线投影前折叠 <40° 种子门槛不能由后续拟合救回。`TooClose` 是最小格跨度，不是玩家距离。支持不保证任意一对可连，几何变化需新 prepare。

<a id="frozen-geometry-and-whole-route-read-only-qualification"></a>
### 冻结几何与整路只读资格

使用 `inspect_factory_entity.geometry` 冻结最多 256 个明确有符号对象/64 地形点，绑定完整 `factoryGeometryHash`，包含预建造及扩张包围。建成带要求 `native_runtime_belt_collider_world_bounds`。可选 `geometry.nativeBeltSegments` 接收最多 16 个明确自由端到自由端的原生网格/高架跨度，长 1.5–30m、显式层级 0..3，每段最多 64 点/共 1024 点。要求完整有序端点/段回显、`read_only_native_belt_segment_points_v1`、`nativeConditionsChecked=false` 与 `executable=false`。这些无 token 读取不检查占用或原生放置；生成失败不能返回部分点，旧组件缺少回显也不允许用估算测地线替代。

端点预览绑定一 NEW2001 跨度、最多两真实端点、普通 2011/2012、过滤、quarter-turn。`plannedBeltQuarterTurns` 是向外槽位姿态：source 朝已有源反向，destination 朝已有终点。适配器已将终点转 180°，不能再转一次。预建造与完成带参考系不同，不能复制 quarter-turn 数；仍必须新查原生角度、跨度、占用、材料。

整路 `beltRoutePreview` 绑定两真实端点、冻结几何、最多 12 显式段、240 m 弦长总、192 NEW，要求完整 stage1、全部带与两分拣器联合原生检查及完整请求、哈希、预算回显。两预览必须 `prepared=false`、`commitAllowedNow=false`、`executable=false`、精确玩家哈希、无 token。不能交 commit 或普通执行器，旧组件缺回显为不可用，不回退建造。

区分原生前 guard、真实原生拒绝、通过。响应成功但 performed=false 或有 blocker 不是原生批准。通过仅证明采集时有界几何、材料、原生条件，不证明未来真实 ID、电力、持续供给或整计划许可。遵守固定候选、预览、请求预算，退役失败家族，不为每候选做审计读取循环。

<a id="one-explicit-elevated-native-belt-span"></a>
### 单个明确高架原生跨度

`beltPathMode=native_elevated_grid` 允许普通 2001、显式 `beltStartAltitudeLevel`、`beltEndAltitudeLevel` 0..3 且一端升高、每层 1.3333333 m、4..64 完整点、平坦两端、坡度 ≤0.5。边界为原生吸附端点 1.5–30 m 三维直线距离，不是网格路线折线总长。保留独立 64 点、每段、高度及全原生检查，不抬升、裁剪、任意寻路或静默拍平。

唯一高架绑定源为精确空独立高架 2001 尾，带新 ID、哈希、起点、自由终点、完整旧路证明及保留零成本覆盖；3..63 NEW 仍查占用、成本。不允许有货、供给源或终点复用；下一段须用真实终态读回 ID，不能预测拼接。

本地调用器断言不是原生拒绝。再 prepare 前独立核对原精确字段；成功不允许执行未批准整链。合法坡道不证明两个分拣器。仅轮询原操作至终态，保留成功坡道，只为独立授权后续新 prepare。

原地初估施工停止尾部预算时，fresh 读取 `spherewright_get_player_state.constructionDrones`，保留 `total` 及 `nativeSpeedMetersPerSecond`、`nativeEnergyPerMeterJoules`、`nativeEjectEnergyJoules`、`nativeRepairEnergyPerTickJoules`、`nativePendingJumpTicks`。须按单位计算；修复字段是 DSP29151 每游戏秒60 tick 体系下的 J/Native tick。null 保持未知，不得代入 Native 默认值或0；只用这些值估算行进/弹出/修复尾部的必要预算，待跳跃计数为0也不证明全部 idle 或放置前提。这些只是条件观察，不是执行许可或完整 Native 几何证明；是否可运行有界作业仍由 fresh prepare/commit 及原返程/core/reserve、单 writer 和较新 primary 保护决定。

## 原生玩家物理读回

研究移动边界前，可用 `spherewright_get_player_state` 中可选的 `nativePhysics` 检查实际引擎及物理设置。保留采集 tick，缺失值保持未知；即使所有设置均已观察，`safetyCertified=false` 也不变。步长、脱离穿透设置或采样干地点都不能证明完整停止区域。此只读快照不授予执行权限：继续保留已安装移动守卫、原航程储备、检查点及 fresh prepare/commit 门。

在 `nativePhysics` 中将 `groundContact` 与缓存 Walk 值分开读取；`cachedValuesAreObservationOnly=true` 及 `safetyCertified=false` 从不是准入许可。保留采集阶段、query/尝试标志、layer/trigger 策略及未知值。`resumeGroundContactPreSync`/`resumeGroundContactPostSync` 仅属于同一次接管/session，失配即清空；`autoSyncTransforms` 是观察设置，不是命令。此读取只做 query，绝不执行 SyncTransforms 或模拟。Native downcast 未命中后的缓存地距20只是20m搜索上界哨兵，不是实测值；新 query 仅实际 sphere hit 时距离为0，其他为真实有限 cast-hit 距离，或在 cast miss 时为 null 并保留 `sphereCastHit=false`，未观测/异常保持未知；这些诊断不确定地面检查失败的原因，也不证明已修复。

详细本地地形生命周期观察可另返回 `nativePhysics.terrain`、`resumeTerrainPreFirstFrame`、`resumeTerrainPostUniverse` 及 `resumeGroundContactPostUniverse`。须保留真实阶段/session/接管归属和 unavailable；计划阶段不是已采集 Native 轮次。这些字段与保留的旧同步诊断不运行首帧、不授权重试、不改变 v1 哈希，也不确定此前地面检查失败的原因。新首帧路径不调用 SyncTransforms；现有 query/缓存值及安全证书的区分不变。

可选的 `nativePhysics.resumeNearSupportPreFirstFrame`、`resumeNearSupportPostUniverse` 及 `resumeNearSupportLatest` 是脱离原生引用的只读观察，描述精确当前 Native near-collider Vein/Vegetable 池支撑。保留采集阶段、查询完整性及未知值；`safetyCertified=false` 不变。cast 命中或足部 overlap 为0均不证明 Native sphere 接地或严格物理空闲；这些诊断不授执行权限，也不改变 v1 哈希。

每份近支撑快照还可含可空 `identity` 诊断；其中 `queriedHit` 单独描述实际 query 命中，与保留的支撑物区分。`sameManagedReference`、`sameUnityObject` 和 `sameNativeInstance` 是不同观察；最后一项只比较非零实例 ID 是否相等，不输出其值。几何相同不证明身份相同。保留 record/collider/pool cell/object pool/chain 的比较、`planetColliderDirty` 和 `observationReasonCode` 可在外层 `state=unavailable` 时保留。缺失观察仍为未知，明确 false 仍为 false；即使全部为 true，也不自行证明归属、接地、重建或失败原因，不授权重新绑定、重试或准入。`safetyCertified=false`、全部既有守卫及 v1 哈希保持；这些诊断不新增物理查询。

若真实向下检测在 1 米内命中已绑定的活体植被碰撞体，恢复可在有限原生时段内观察自然落地。这不代表已经接地：只有游戏实际证明地面接触和空闲后才能继续，并保留原动作结果及返航账目。

应把地形 `footHits`（至多257条）及 `footHitDetailsComplete` 与原拒绝一起保留。未匹配当前 simulator 仍为未分类，不证明 foreign/ocean/另一星球归属。Unity 相等诊断不替代唯一精确引用归属及保留的 Native 绑定。已注册 owner 的有界观察仅是条件证据：未知、歧义、错 world/star/slot、未就绪或不完整仍拒绝；列表完整或已知 ocean/sphere 命中本身不通过足部门。原查询上限及 v1 哈希保持，普通 layer9 读取不新增该查询。深拷贝观察仍为 `safetyCertified=false`，不确定此前 owner，也不证明修复、物理空闲或重试许可。

同一 `spherewright_get_player_state` 可返回可空 `nativeLocalControlEnergy`，无新 opt-in。`perNativeTickEnergyUpperJoules` 是每 Native tick 的条件能量上界 P（焦耳），须保留 `basis`、`costInputsProved`、`independentDebitsExcluded`、`independentDebitsBudgeted` 及 `blockers`。旧 `independentDebitsExcluded` 保持原零独立扣费排除含义及 v1 basis；有界 v2 basis `conditional_native_walk_drift_tick_upper_v2` 可改为报告 `independentDebitsBudgeted=true`：P 已包含 `independentEnergyPerNativeTickUpperJoules`，并分别披露 `shieldRechargeEnergyPerNativeTickUpperJoules` 与 `laserRechargeEnergyPerNativeTickUpperJoules` 贡献。不得再把这些含项加到 P；它们是条件数学上界，不是实际已支付量。`executionPremisesProved` 始终 false：此读取不证明执行权限，暂停世界仍明确带 blocker。缺失/未证保持未知，不能当零；该脱离原生引用的观察不进入既有 v1 哈希。生成下界 g 仍来自航线预览 `coreGenerationLowerBoundWatts`（瓦），比较净值前须显式统一单位。P/g 未知或净值非正均不保证进度；即使估算为正，也仅可披露 fresh 守卫下的有限尝试，不保证充能或飞行完成。

<a id="voyager-visibility-and-route-previews"></a>
## Voyager 可见信息与航线预览

已安装 0.5 组件提供 `spherewright_get_voyager_star_catalog` 和 `spherewright_preview_voyager_route` 时，使用 fresh 受管 session/出发地观察及原生可见目标。这些是只读、无 token、`executable=false` 的观察，不起飞、曲速、耗料、保存、创建 checkpoint 或游戏 action。目录只对许可视图请求正常原生星图扫描，可能生成合法可见扫描缓存；扫描未就绪仍保持未知，不调用任意生成器或创建远端工厂。航线预览不开放跨星 commit，也不证明安全落地或原生验收。历史 0.4 同星系阶段范围不禁止 Voyager 开发；所有原生执行与确认门继续保留。

目录 `limit` 限定 1–32 颗恒星。航线 `maximumFlightGameTicks` 限定去返两段飞行，默认 36000，范围 7200–108000；可选 `plannedSurfaceWorkGameTicks` 另加现场工作时长；`returnReserveGameTicks` 默认从总窗内预留 18000，去返程各至少 3600 tick。`minimumCoreEnergyRatio` 须为 0.8–1.0 有限值；`extraWarperReserve` 在原生往返两枚之外额外预留 0–18 枚。保留 fresh `expectedPlayerStateHash`/`expectedCatalogStateHash`、明确米/光年与焦耳/瓦单位、独立预算检查及 `blockers`。即使 `budgetSufficient=true`，仍保持 `prepared=false`、`executable=false`、`commitAllowedNow=false` 且无 `planToken`；MCP 拒绝相反执行标志。

已观察恒星标记可使用 `destinationPlanetId=0` 和明确 `destinationStarId`，行星/资源仍保持未知，不猜隐藏行星。`maximumWarpGameTicksPerLeg` 默认1800，至少180且不超过任一单程窗口；`maximumArrivalOffsetMeters` 为100000–3000000有限值，默认3000000，仅恒星预算包含该偏移。v2 的 `budgetBasis=finite_native_warp_duration_and_explicit_return_recharge_v2` 将有限曲速能量与总窗口分开。`requiresReturnCoreRecharge=true` 要求返程前 fresh 读回核心达到 `returnCoreEnergyMinimumJoules`，同时保留已装燃料/翘曲器储备并安排真实正常充能；单程缓冲不证明之后能充电或落地。

在远端用同一非空受保护 `journeyId` 预览回家航线，要求 `isReturnLeg=true` 且朝向原出发地。预算只从原储备核剩余返程单腿：一次原生进入曲速加 `extraWarperReserve`，不能再要求一轮母星至远端的新往返。返程 prepare 同样保留原 `journeyId`；不传 ID 表示去程的往返预览。

资源可见性与预算的未知必须保持未知。未勘探不等于缺失，主题潜在资源不是已勘探矿脉；缺失资源验收要求合法完整的出发星系探索证据，不得要求抵达或正常探测前读取隐藏目的地矿脉。核对原生单位、距离/科技/核心/燃料、真实翘曲器消耗、去返程储备、落地、补给与撤回条件。`budgetComputed=false`、阻塞或不可用预算不代表零成本，也不许可消耗受保护返程储备，须保留 `budgetBasis`；目录/玩家绑定过期应刷新，不能把预览作为 plan token 复用。

`resourceSummaryScope=remaining_veins_and_native_gas_oceans` 表示剩余矿脉及合法可见的原生气体/海洋来源。某矿脉行归零不等于全系物品缺失；须完整覆盖所有相关行星和来源类型，该星系不能有未知、不完整或截断覆盖。无关恒星条目截断不使完整星系证据失效。`expectedPlayerStateHash` 使用完整玩家快照 `stateHash`，不是更窄的玩家 action 哈希。

预览成功不证明 checkpoint 可用或可恢复。取消、超时或断线后核销原 action，未知 commit 不得换键重放。只有精确且符合条件的失败/中断航程可使用其公布 checkpoint；成功或 primary 覆盖进度即退役，较新主档进度不得回滚。原生飞行扩展和安全可控失败/恢复演示仍是独立验收门；普通往返与离线检查不能单独关闭故障恢复门。

Flight ticket v2 复用现有受保护 `OwnedSaveRecoveryLease`，绑定 `CheckpointFileFingerprint`、精确内嵌 owned 身份、原生版本、和平模式及保存 tick。Prepare 和 commit fresh 重验完整文件证据，tick/mtime 相同也不能放行已变化内容。Commit 持只读 lease 贯穿原生异步认领，最多五分钟，成功、失败、取消或 dispose 均释放。拒绝缺少强文件证据的旧 v1 flight 票据，不得编辑或提升为新恢复权限；protected-primary 的确认及迁移要求保持不变。

Reload 在原生 dispatch 前登记原 action/key，持久记录 `ReloadPending` / `ReloadActionId`。进入原生加载后抛异常时，原 accepted action 保持 `outcome_unknown` 并保留 source lease/expectation；只查询原 action，不得换键或重放。Pending 阻止新 reload 及普通写入；成功须证明精确认领发生在不同于 dispatch 来源的新 session，旧 checkpoint 标志不能证明成功。核销后票据成为 `recovered`，保留原完成回执，再次 reload 须有新一次绑定航程失败。

<a id="bounded-voyager-execution-and-stop"></a>
## 有限 Voyager 执行与停止

已安装组件公布对应能力时，以精确已审阅 `expectedRouteStateHash`、完整玩家快照的新鲜 `expectedPlayerStateHash` 及受管出发地调用 `spherewright_prepare_voyager_flight`。空 `journeyId` 开始有限去程，返程使用同一受保护 `journeyId`。检查原生储备/阻塞读回后，以 fresh 计划和原 UUID 调用一次 `spherewright_commit_voyager_flight`。它复用现有 flight/checkpoint 协调器；普通同星飞行保留原守卫及独立提交模式绑定，不能使用 Voyager 计划。

prepare/commit 前要求 fresh 前进的原生 tick，并以短于 30 秒控制租约的间隔查询绑定的原 action。调用者过期或原生 tick 中断会锁定停止请求；须在原定 1,800 tick／30 秒清理上限内核实真实退出曲速与制动。暂停不延长墙钟期限。同进程恢复计入加载前捕获的 source tick 之前的耗时；真实进程退出后若 source tick 未知，只能精确受保护恢复，并保守核销原航程全部剩余时间，不获得新返程预算。保留原绝对期限、物料底线与保守计账标记。

查询同一 action 的 `voyagerFlightReadback`，核真实 `phase`、可空恒星/行星身份、能量、舱内/包内翘曲器、`nativeExitObserved`、`flightDeadlineGameTick` 和绝对 `journeyDeadlineUtc`。太空过渡中根 action 的 `planetId` 保留原出发地。跨 action/session 保留返程储备与航程期限；Host 中断不增加时间或库存。到达恒星标记范围不等于稳定落地，单程不等于完整 Voyager 验收。

有限停止使用 `spherewright_prepare_cancel_voyager_flight` 绑定原飞行 `actionId` 与出发地 `planetId`，`spherewright_commit_cancel_voyager_flight` 在同一 writer 锁存 `stopRequested`。持续查询原航程，核原生退出曲速、刹停及真实终态；停止回执不证明恢复完成。未知结果保留原 action/key；checkpoint reload 仍为独立受保护操作，不得回滚较新主档。安全可控的原生失败与精确符合条件的恢复仍是独立实机验收门。

<a id="voyager-local-work-and-structured-construction"></a>
去程报告 `flight_succeeded` 前，须通过与 `remote_landed` 闲置交接共用的完整严格谓词，仅有落地计数不足。除下述有界的核心单项落地补能等待外，任一条件未证时保留原 action 的失败/unknown 路径，并在 `voyagerFlightReadback.failureReason` 保留精确 predicate code，不以笼统到达结果覆盖细因。该要求约束新结果，不追改已记录的历史成功。`GameMain.Pause` 既不证明物理空闲或恢复完成，也不授予重载权限；checkpoint 恢复仍须独立受保护的 prepare/commit 及其适用确认门。

飞行在核心单项不足的有界落地补能等待中，继续在 30 秒租约内查询同一原 action。600 tick 最低稳定不是交接成功，原 7200 tick 接触/journey/返程时间不续期。Plugin 须在每个真实 501 以足额 2P 储备 fresh 证明全部独立完整预算及场景/地面/成本/工作包络；只允许 Native GenerateEnergy 自然充能，不保证净增为正。当前完整原 13P 闲置准入通过前，不进入本地工作或声称 checkpoint 成功。保留首次 `firstLandingHandoff`，即使其为 `proved=false` 也不确定最终结果；须以原 action 当前/终态结果为准。等待状态不授施工准入。任一守卫失败或原时间不足均走该原 action 停止/恢复路径，不换新键、不重放。

## Voyager 本地作业与结构化施工

有限本地工作墙钟窗口按每秒10个游戏tick容纳自然慢速运行，立即操作至少留1秒；窗口仍在原返程及清理墙钟储备之前截止。原游戏tick、能源、翘曲器和观察租约上限不变；超时不重开或重放原动作。

所有远端动作保留在原 `remote_landed` 航程及精确 owned 存档/Native/world 绑定内；保留原返程 UTC/tick 窗、loaded 返程能量底线与原生 `1+extraWarperReserve`。返程核心充能在起飞前重验，不是每个本地动作都要满核心。原生站点配置/转移仍要求玩家实际本地、精确站点及 fresh 哈希；owned-remote 站点只读观察不授权在母星写远端。

Move/Harvest 复用既有普通 RTS 动作并保留无水快路。有限能耗分支允许运行中有界 Walk/Drift，要求 fresh Native pre-player 钩子及精确 owned world/player/controller/mecha/本地工厂绑定；排队订单、手动输入/惯性、待跳跃、导航、快速旅行、曲速和 Fly 仍不支持。原生水平、推力及后台成本须覆盖有限工作窗与13个付费 Native 游戏停止 tick，含采矿与 RTS 减速同 tick 发生，且不侵入原核心/loaded 返程底线、原生翘曲器或返程时间。停止上限为原13个付费游戏tick或独立锁定的有限墙钟，先到为止。Harvest及旧60Hz Move保持1秒；严格准入Move在停止初次arm时观察原生物理步长，慢节奏可用max(1,1+ceil(13*fixedDeltaTime))秒、硬上限5秒，步长必须已证明为正且<=0.25秒。墙钟等待不增加模拟或能量，当前UTC准入仍须在原返程墙钟储备之外留足整段；读回或后续步长变化均不重置/延长该截止。任一上限均不重开原 action 或 journey 期限。本地 UTC/tick 期限及30秒原 action 租约的范围保持不变。此分支仅在有限能耗资格通过时替代原整球海洋排除门，不授予路线净空或连续干地区域证书。正常成功仍须实际干地 Walk 与真实 Native 零速度读回；RTS 归零、abort 订单或游戏暂停均不足。

成功远端落地后，同一原 journey 继续守护闲置能耗与原返程时钟，直至已预算的本地动作、受控施工或真实返航接管。失去闲置 Walk、成本或原返程时钟证据时，走精确 owned 绑定的 Pause/quarantine 分支；已成功的飞行或 Move 仍保留成功，后续闲置保护不改写其原结果。 Host 卸载或默认 Save 重载若丢失内存中的 landed-controller 绑定，不得静默重建资格；除非独立确认的精确票据绑定的 LastExit 续接证明新的独立 idle owner，否则只对同一 owned 世界 Pause/quarantine 并拒绝本地/结构化施工。保留 checkpoint 与确认门；普通路径支持同一 Host 内出航、本地作业和正常返航；物流保存恢复续运安排在回母星且 journey 闭合后，远端在途冷恢复尚未验证。

守卫失败、停止/尾返上限到期或调用者/Host 观察丢失时，有限能耗的失败保护仅在原 owned 绑定仍精确匹配时调用正常 GameMain.Pause。当前 LogicFrame 仍可能跑完 player 与无人机的一整个 tick，因此必须支付并保留该整 tick 的储备；只有后续 Native 游戏能耗/派发 tick 冻结。Pause 不证明物理空闲或尾返成功。保留未核销的 outcome_unknown、quarantine 及精确原 action/build/checkpoint，不自动恢复、Load 或重放；绝不暂停替换后的另一世界。Host 真正卸载时先暂停精确 owned 的受保护世界，再拆除钩子；普通 MCP 断线不卸载 DSP 内常驻 Plugin，租约检查继续。暂停不续原墙钟期限。新源码仍须完整 Plugin/回归、准确 SHA CI、Lab 锁/采用、冷部署及实机检查后才计运行信用；不新增公开工具或协议版本。

本地控制保留旧零独立扣费子集（护盾容量0或补能原已关闭，且激光未启用），并仅为护盾/激光补能费用提供已证明有界的替代路径。两条路径均仍要求旧弹仓为空、有效空选择且整个弹药仓 item/count/inc/filter0、真实 ROF/费用0，以及地面/太空 `fleetCount=0`：即**零配置机队槽位**，不是零活动船只。默认空弹药槽1可以通过；不会为符合条件而修改武器、补能或机队设置。Native 默认值、和平模式或当前满盾/满激光缓冲不证明零费用。复制器和机甲科研实际工作须静止，并以无输入及稳定性证据覆盖整个已预算包络内的生成与补能速度参数；未用完的原生科研物品 buffer 不必清空。


原出航落地可在既有owned站点补能，但须由完整付料记录证明全部已建对象、Native组件/姿态、被动站及双向连接，并由原活动航行绑定准确Journey；落地专用路径不接受待建体、未知批次或新的施工窗口。恢复待建体准入继续独立处理；落地专用路径不认证失败航行为成功；已保全的失败落地须使用下述独立来源准入。

首次出航已观测为已知terminal失败、实际触及既选外星且保存在最新边界时，可用`authorize_failed_landing_last_exit`准备固定完整LastExit。两个恢复tick字段均填准确当前已核销边界，设置`priorActionKnownTerminalFailed=true`、新的有限UTC截止、`continue_original_finite_task`及有界充能上限；不接受进度损失或新增tick。Prepare不预确认；核对独立保存会计锚、既选外星、原失败action、原预算及完整身份后，在适用所有者授权下提交该新鲜摘要。旧票据位置仅作来源，不手改它。新的Native初始化/接触/严格501准入通过后才可记录新的健康落地和覆盖保存；pending、adopted或unknown尝试禁止换键加载。已知暂停失败保留所有实际经过tick并释放源文件，供原生正常退出保全。这是新准入，不是旧出航成功、检查点回退或旧动作重放；源码与离线测试不能认证真实加载世界。

该新的健康准入成功并正常保存完整覆盖Primary后，后续显式`authorize_remote_primary_recovery`可回读`completedSavedLandingAdmissionUsed=true`及`originalFailedFlightActionId`。Native单独证明受保护completed_health记录、精确原失败CP、既选外星、保守会计及覆盖Primary。覆盖Primary使旧回退能力退役属于正常行为，不产生成功航行见证；旧航行成功字段仍false，成功航行退役预览仍null。仅这一显式新来源授权使用独立见证，旧模式保持原成功航行门；完整付料站点/待建体恢复证明、新鲜Native接触、有限预算及正常保存仍须满足。

空闲要求针对实际机甲工作，不等同于全局工厂科研队列必须为空。活动队列的有界Native证明要求每个已排队研究站科技都具有有效纯配方解锁、无解锁功能和完成物品奖励，且准确绑定的机甲研究点缓冲为空、背包不含任一排队科技的所需物品。由此排除机甲自动供料、研究能耗和点数消耗，同时保留工厂研究站运行。元数据未知/不完整、分数研究点、随身研究材料、属性升级及奖励仍拒绝。`prepare_voyager_flight.voyagerMechaWork`提供复制证明；准备、提交、飞行中、本地工作及远端恢复充能/稳定性检查均重新核验。不会为符合条件而更改科研队列、自动管理开关、库存、研究进度或费用参数；原空队列路径保留既有未用研究缓冲的行为。

正常暂停的队列表现为 `currentTech=0`，正数队首仍保留。完整原生机甲/研究组件/历史绑定、有效排队科技及输入元数据、非负科研缓冲点数和零随身所需科研物品共同证明暂停时的空闲状态，科研缓冲继续保留。`voyagerMechaWork.pausedResearch=true` 标识该观察。准备、提交和持续航行/本地工作检查均重新核对暂停状态。正常暂停/恢复接口另提供队列、进度及材料保全回执。


有界路径以全部已加载物品原型元数据的 fresh 安全超集、当前燃料选择、两张 Native inc 表的0..10索引及无原型回退值证明武器功率上界，防止正常换燃料逃出上界。未知、非有限、不稳定或不安全的转换/溢出算术均拒绝。每 tick 补能总上界 B 同时覆盖护盾与激光，不因缓冲当前已满或和平模式而减免；它在移动/工作消耗系数结算后相加，B 本身不乘 `energyConsumptionCoef`。这不证明本次子世界的实际费用，也不扩展到任意战斗支持。

既有有限原生施工适配器仅在后台预算已包含同一组捕获事实下的 B 时，才可显式采用相同有界补能证明；它核验预算覆盖关系，不重复计入 B。旧排除门仍为默认。生成/补能速度稳定性须覆盖完整已预算工作与无人机尾部加2tick；固定 Walk/锚点、实际抬高姿态距离、已证明的26m目标/28m无人机包络、原几何、核心/loaded/返程底线及未知/尾返门仍然适用。分拣器核算两个原生姿态，不另设固定16m地面跨度。

新的普通非叠层施工窗口按实际抬高目标距离核算，而不是一律按 28m 无人机包络计费。内部目标上界为实测距离向上取到 0.1m 后加 0.25m，最高 26m；无人机上界至少 10m，且比目标上界多 2m。原窗口内的 copied Native 每步使用同一上界，并将所选方案记录并纳入哈希。旧窗口保留原固定方案，叠层和单站证明继续使用各自方案。26m / 28m 是产品证明范围，并非游戏通用建造距离。源码测试、安装和实机建造分别核验。


计算有限施工尾部预算时，旧事实若缺少可选内部 eject 测距观察，继续使用 `s/4`。只有 fresh Native 速度 `10..12`m/s 且 fixed/live eject 的 float 测距 `<=0.0109m`，才可采用独立成本哈希的 `11s/20` 闭合分支；任一条件丢失后不得沿用证书，须由现有保护停止作业。保留原几何、实际抬高姿态距离及 产品证明的 `26m` 目标上界、`28m` 无人机外部上界、`0.01m` 锚点容差、`64` stage-1 加 `32` near 加 `2` tick、核心/loaded/返程底线、原工作窗、每 tick copied Native 守卫及真实尾返核验。该观察仍为内部事实，不新增公开工具/schema，也不证明实际预算已足。

仅对单台原生行星或星际物流站且高度目标超过26m时，可使用独立成本哈希的33m目标/34m无人机证明；必须 fresh 速度10..12m/s、fixed/live eject距离<=0.0029m，并逐tick保持锚点位移<=0.0025m。原生理想闭合5s/6扣除总计0.0268m容差后，在最低速度仍证明2s/3闭合；原64起飞/32近程/2备用tick及实际核心、loaded和返航资金检查均保留。10m/s时仍支付402尾部tick，半径还须独立满足34m<=eject半径/4。严格条件未知或丢失即停止；其他建造沿用原包络，不返还资源或续签窗口。

需要矿机、站点、电力杆、地面带或分拣器时，只用既有原生 `prepare_build`/`commit_build`，每批为2301/2103/2104/2201/2202/2203/2205/2001/2011或工厂主体2302/2303/2304/2305/2309/2101/2106/2211/2311/2312之一的同物品对象：2001传送带最多12个NEW对象，其余仍为1..8个。保留精确原生节点/姿态/连接校验，以及固定 hold anchor 周围的实际抬高姿态距离、产品证明的26m目标与28m无人机外部上界，单站适用上述独立证明的例外；高架路径及带覆盖复用不支持。完成的2103须绑定准确本地站组件、实体、行星站类型和本地星球身份，不虚构星际站ID。通用蓝图文本不增加站点或矿机布局能力。保留原 `actionId`、`buildId` 和 `constructionControl`；逐对象回执共享一次全批材料实测扣除，不能将每行当成独立扣除。完成前须核精确预建造/实体/组件及双向连接。

完成的无线输电塔绑定原生电网节点实体；电网连接和机甲充电效果须分别观察。

远端施工物品不受支持时，在创建前返回不可重试的 `ACTION_REJECTED`；重复读取未变状态不会让该物品变成受支持。本项仍是源码能力，须有匹配的Plugin/MCP实装组合及独立实机施工、恢复证据。

已付费保存工厂的准入可识别准确2103行星站、其有界原生闲置/工作中本地物流机数量及正常本地存储，同时保留原回执、实体和拓扑。此项仅读取保存状态，不召回、创建或调度物流机；行星站仍不得出现星际运输船/翘曲器计数，独立的星际站准入不变。源码检查通过不证明后续货物到达或实机冷恢复。

正常施工保持固定 hold anchor 处的 Walk；Drift 或锚损失立即停止新派发并走精确绑定的 Pause/unknown 失败保护，不能声称无人机已尾返。工作仍自原开始最多3600 tick/60秒，默认fresh resume不增加一分钟，working 原 action 查询只续30秒观察租约。已知的有限取消保留第一次尾部时钟。dispatchDisabled 不等于安全空闲：须关闭后跨过精确工厂真实 Native 施工轮次、原预发缓存清空、全部 owned 无人机实际空闲及 physicalIdleVerified，并保留原绑定/anchor/储备证据。守卫、租约或尾期失败走失败保护，不能写成空闲成功。保留未知的原 action/build/checkpoint，不启用无人机、不重放创建；已证 pending 对象仅通过 fresh prepare_blueprint_build，以精确 resumeBuildId 及进度/玩家哈希续接。过期工作仍过期，不覆盖用户暂停/输入、不自动恢复，也不从 Host 退出推断无人机已返。

<a id="restart-and-interplanetary-flight"></a>
### 隔离期间的暂停进度保全

`spherewright_prepare_save(..., preserveQuarantinedProgress=true)` 请求保存当前暂停且处于隔离中的 owned 世界，当前星球及工厂须已加载。配套 Plugin 回显 `preservesQuarantine=true` 和 `preservationGameTick`。原动作不必是已完成恢复或 idle 守卫：Move 结果未知、角色在水面或先前保存失败，本身都不妨碍新保存。加载/Journal 操作和其他动作须已结束，且暂停进度在不同渲染帧保持不变。Prepare/commit 绑定精确世界、会话、revision、tick 和隔离；其他世界、未知 Pause、进度变化或过期绑定均拒绝。覆盖现有 owned 主档前会检查主档没有更新进度。默认 Save 仍受隔离阻塞。保存不证明物理空闲、接地或返程预算。

使用原计划/key提交一次，核对同一动作。原生普通 Save 必须返回 true，精确 owned 完整文件须通过 prefix 及全文件核验，并等于绑定的当前 tick。失败保留同次 `nativeFirstFailure` 事实；暂停现场仍有效时可用新计划重试，原失败记录不变。保全不清隔离、不关闭或续期 Journey、不修改旧动作结果，也不 Resume 或 Load。只返航续接回执仅为其精确所有者记录；若回执记录失败，已核验的保存仍然成立，但不能据此取得续接证据。旧实装 Plugin 不会因更新文档或 MCP 自动获得此能力；RAM 尚无完整覆盖时，不退出或冷部署。离线 Native 替身不证明 Unity Data.Export 或实机验收。

### 在原窗口内续接已成功的远端接管

`continue_completed_remote_last_exit` 要求 `priorConsumedResumeToken`、`priorActionKnownTerminalCompleted=true` 及独立捕获的 `expectedRemoteRecoveryContextFingerprint`，使用 `voyager-completed-remote-context-v1` 域。同失败重授权一样绑定八项当前上下文字段，但域独立。保留原 Native 成功回执；消费记录和调用方声明都不是旧 Native 结果认证。不得把失败、未决、未观察或 outcome_unknown 声明为成功，不混用失败/legacy证明。这是显式固定LastExit模式，不是default回退。

Prepare从当前Native来源读取tick，继承立即前驱消费授权完全相同的绝对期限、scope、上限及最早窗口起点，不接收新期限/上限或prepare时确认。核对 `completedRemoteLastExitContinuationUsed`、`priorActionTerminalCompletionAttested`、`newChargingProhibited`、`inheritedWindowConfirmedAtUtc`；失败前驱标记均false，`nativeOriginalOutcomeProved=false`。Commit仍需准确披露/digest和适用授权；standing consent不能覆盖已耗尽窗口。原墙钟/tick/返程余量不足或过期时，在Load前拒绝。新续接如实记录本次确认时间，另存原窗口起点，后续冷操作不能续期。

不新增充能阶段。任何条件首帧前，fresh Native费用采样必须已能支付严格13的核心/loaded储备；原有14接触储备、151/501及Journey/UTC/翘曲器检查不变，首帧/接触计时沿用原窗口起点。已接地但低核心不能通过本模式进入充能。成功仍要求严格idle、普通完整主档Save和同会话续发凭据。所有已知远端终态复制锁存，后续Pause/隔离不改写已成功动作。测试的标志、渲染、加载和Data.Export替身不证明Unity实机续接；旧实装不因文档更新获得本模式。

## 重启与行星间飞行

普通主档覆盖已成功出航后，checkpoint 的重载能力退役，但精确绑定的历史飞行证明仍可保留。远端续接仍只加载固定 LastExit，且须覆盖当前主档及票据最低 tick。原 checkpoint 文件、成功 action、Journey、Journal、Native 身份及预算均须 fresh 绑定；成功记录缺失、失败/重载标记矛盾或退役证据不完整即拒绝。Prepared 的 `successfulFlightWitnessRetiredAtGameTick` 与确认文本披露此分支，受保护字节变化使旧 digest 失效。退役 checkpoint 绝不恢复可加载能力，此证据规则不授予 Save、Load 或重试权限。离线 Store/coordinator 测试不证明 Native 保存/导出或 Unity 恢复。

Codex、MCP Host 关闭、重启、断连、上下文压缩、回合结束，均不得触发 DSP 保存、退出、重启、加载。重连时新读受管身份、会话、revision、持久 Journal、外部接受计数和原操作账本。健康且已对账则继续当前世界、不受保护重载；当前是十写声明就保留该计数。未解决则冻结新写、对账同 action，绝不重放。换写入者要求原写入者停止、无尚未终态的操作或未对账结果、明确单写者交接。

只在用户明确关闭游戏，或必要且已授权冷部署时关闭 DSP，保留正常保存、终态、关闭、受保护恢复。Host 重启不授予加载权限，也不证明存档新鲜。

菜单 `gameLoaded=false` 正常，不能等 `gameLoaded=true` 才 prepare。受保护可用不表示原生就绪；prepare 查预加载、菜单、无 loader、精确源和 Journal，不消耗、不加载。只有真实未就绪拒绝才有界等待。接受终态后要求受管、已存、健康 tick 与 Journal。

既有远端隔离续接及其有界 V1–V3 来源开口仍使用 `recoveryMode=default`，普通 healthy/default 行为不变。下述独立命名的远端失败 LastExit 再授权不扩展这些来源代际。Fresh prepare 必须返回 `userConfirmationRequired=true`、精确票据绑定的 LastExit 的真实 `candidateGameTick`、`exactEmbeddedIdentityVerified=true` 及 `confirmationDigest`。执行方须有适用的明确所有者授权，并在 commit 前核本次 fresh 披露；commit 仍使用 `userConfirmedInConversation` 与匹配 digest。同类恢复的既有明确授权可以适用，无需重复相同询问；不能由此推导迁移、另一世界、原主档回滚或扩大范围的许可。

既有 `default` 窄提案可追加四个可选扁平参数：`recoveryDeadlineUtc`、固定 `recoveryScope=continue_original_finite_task`、`maximumChargeGameTicks`、`maximumChargeWallSeconds`。充能上限须为正且有界，最多18000 tick/300墙钟秒。Prepared 单列 `originalJourneyDeadlineUtc` 与 `effectiveRecoveryDeadlineUtc`，回显 scope/上限，并声明 `nativeChargeFeasibilityRequiresFreshCapture`，不承诺充能进度。所提有效 UTC 窗口不得超过原声明 UTC 跨度；凭据消费前绑定单一不可变提案、证据及适用明确授权下对本次新预览的确认；该授权须涵盖披露的期限与充能尝试。不得靠重键、更换 Host 或重建续期；原有效期、tick 最大值/已花值、返程预留及能量/翘曲器底线不变，普通 healthy/default 行为不变。

使用独立 `reauthorize_failed_remote_last_exit` 模式时，须采用本次 fresh 披露的上下文及 `expectedRemoteRecoveryContextFingerprint` 中所有者独立提供的期望承诺。接受令牌前核 `failedRemoteLastExitReauthorizationUsed=true` 及精确匹配的 `remoteRecoveryContextFingerprint`，并依适用明确所有者授权保留 fresh 确认/digest。这是新的明确上下文再授权，不是旧 grant 续期、V4 或旧 V1–V3 证明复用。已知终态失败 action 是控制方核实的事实断言，不是 Native 持久失败证书；未知绝不能如此断言。资格要求 active 未消耗的双凭据及直接两份固定记录。精确票据绑定 LastExit 的源须等于当前票据下界且严格晚于最近落地；超过原加1边界的有限本地 elapsed 仍与原 spent/max/返程储备及 UTC 一起计费。落地/已核销/成功 checkpoint 等值、全文件租约及禁止较新主档回滚检查保持，旧 unknown action 不核销；不追祖先，不加载成功 checkpoint。复用相同四个扁平窗口参数及固定 scope，两项充能上限不超过直接前次提案及18000 tick/300秒；原 UTC 跨度上限、journey deadline、最大/已耗/返程 tick 与能量/翘曲器底线保持。首帧/bootstrap/strict13 及独立 fresh 返航核心门不变。足部诊断不授重试许可，Pause 不证明物理空闲或恢复；核销原 action 而不重放。

按[协议固定八字段顺序](https://github.com/Arcueid77/Spherewright/blob/main/docs/protocol.zh-CN.md#%E5%8F%97%E4%BF%9D%E6%8A%A4%E6%81%A2%E5%A4%8D%E4%B8%8E%E5%AF%BC%E5%85%A5)从独立保护基线计算该承诺；复制本次 Plugin 预览回显不是独立证据。

接地起步的活动 Move 可以在原工作时段内继续原生 Walk 或 Drift 订单，跨过暂时失去地面接触的地形或水面。每 tick 核对实际移动、控制、可用能源及返航储备，既有移动进度检查和动作期限仍然生效。Drift 中的 sphere 命中不代表空闲或到达；只有新鲜命中且实际/帧均为 Walk 才清除接触缺口。停止后的订单仍需正常物理停稳回读。此行为不增加旅程额度，也不适用于 idle、施工、Harvest 或飞行。

独立旧本地 Move `outcome_unknown` 输入须在正常关闭前保护原公开 action/session 响应文本及完整票据/journey/checkpoint/Journal 文件字节。两项有界 JSON/哈希输入依[协议 carrier schema](https://github.com/Arcueid77/Spherewright/blob/main/docs/protocol.zh-CN.md#protected-resume-and-import)；种类/失败/源码版本仍为调用方断言，不是 Native 认证。核精确哈希/断言回显、明确披露及 `nativeOriginalOutcomeProved=false`。保原 Move 未知，仅用 fresh 精确票据绑定 LastExit 及原当前授权/digest 门，不换成功 checkpoint、旧 primary、失败恢复 witness 或已关闭调用预算。当前 Native 证明与首帧/接触/能量准入仍可拒绝，此输入不保证恢复。

单次旧来源兼容开口可同时提供 `priorConsumedResumeToken`、`priorSourceFingerprint` 及可空 `priorActionKnownTerminalFailed`，或三者全不提供；仅适用于此 `default` 窄分支与当前隔离。`true` 表示控制方已核精确原公开恢复 action 为终态失败且非未知；消费记录不是 Native 持久动作终态，未知绝不能作此断言。两份固定消费/授权副本须在只读租约下相符、每份不超过64KiB，具完整原版本授权、匹配的 journey/checkpoint/Journal/当前主档来源与同一 source tick，并保留全部禁止较新主档回滚检查。旧不可变提案与 prior 指纹只用于打开旧 v1 证据指纹，不执行旧提案/action，也不复用其预算。Fresh Prepared 须回显 `priorFailedResumeProvenanceUsed=true` 和 `priorActionTerminalFailureAttested=true`，原确认/digest 门保持；回显缺失或被忽略则阻止兼容。新提案须有当前适用授权；新授权记录标记本次 hop；原三参数路径仍拒绝已标记前驱。原最大/已花/返程 tick 与能量/翘曲器储备不重置，直接路径及普通 v1 路径不变。token/指纹实际值与记录 JSON 留在保护区。

显式 V2 前驱开口还要求非空 `priorLegacySourceFingerprint` 与原三个字段齐备。`priorSourceFingerprint` 指向直接前驱源，新字段指向它更旧的 legacy 祖先。四份固定有界记录均持租约：直接前驱一对与旧祖先一对，各对内字节相同、每份不超过64KiB，旧祖先不得有兼容标记。当前隔离须匹配公开已知终态失败的前驱 action 及控制方断言；两层来源均须在同一 source tick 打开精确 route/checkpoint/Journal/完整源/当前主档证据，并保留禁止较新主档回滚及全部原预算检查。Prepared 除原来源/终态断言回显外，还须返回 `priorFailedResumeV2ProvenanceUsed=true`；必需回显缺失或 false 时，MCP 不发令牌。新指纹域绑定全部证据，不改变 v1 玩家哈希。后继不能再作 V2 前驱，因为其祖先已带标记；此有限开口不是任意链、旧动作重放、推进 tick 或续预算。不提供新字段时，原三参数行为不变。

显式 V3 零进度来源开口还要求非空 `priorIntermediateSourceFingerprint`、全部原 prior 字段及已知终态失败断言。`priorSourceFingerprint` 是最新前驱源，`priorIntermediateSourceFingerprint` 是中间源，`priorLegacySourceFingerprint` 是最旧 legacy 源。六份固定有界记录持租约，组成三对字节相同副本及三个精确证据开口，最旧祖先未带标记。当前隔离须匹配精确失败前驱 action；三层 route/checkpoint/Journal/完整源/当前主档 witness、零进度/source-tick、禁止较新主档回滚检查及原预算均须成立。Prepared 必须返回 `priorFailedResumeV3ProvenanceUsed=true`，原来源、V2 及终态断言回显也均须 true；V3 acknowledgement 缺失/false 时 MCP 不发令牌。新域绑定全部三层 witness；后继不能再作 V3 前驱，第四代拒绝。新输入为空时保留 v1/V2 行为。证据开口本身不推进 tick，获准自然首帧须另受守卫并计费；不授予旧动作重放、未知断言、任意链、重开已耗时/上限或额外授权。

受限的已注册 Native 地形分支保留精确当前 surface 的正接触及全部原 bootstrap 前提。只有鲜活精确 world/star/注册 slot/ready 绑定、唯一精确引用归属与已证 sphere-disabled 原生分支前提齐备，才可计入本地星的其他 simulator；上限16个 simulator、各256个 surface，原257结果查询仍有界。正常 Native 注册可能早于真实 Universe(151) 的定位/层生命周期，这种可能性本身不为已采集 hit 定归属。真实151完成后，须 fresh 证明已注册非当前 surface 及其存在的 ocean 已禁用、sphere 已启用并完成预期 Native 定位，且无残留非当前足部占用；同时核当前 layer9、仅当前接触与 fresh ground。随后才可经真实501继续原 strict13，当前601余部仍须足额资金覆盖。复用既有首帧证据，不直接调用 SetLayers、UniverseTick、Simulate 或 gameplay 姿态/能量 setter。未知或生命周期后置条件未满足时，只对精确 owned 世界拒绝/Pause/隔离。已退役的 all-current-query 尝试仍退役，本源码适配不授额外盲 Load；既有六项可选恢复输入、fresh 模式回显及固定八字段上下文承诺不变。

加载完成后，初始化最多等待 8 次 host pump / 2 秒墙钟时间；准确 owned 世界保持 Native 暂停，source tick、actor、物料/能量及证据租约均保持不变。集合为空或明确仍待碰撞体刷新时，等待普通 Native Update/LateUpdate 稳定后才首次绑定支撑。就绪要求集合非空且明确无待刷新；刷新状态未知即拒绝。fresh resume 时若再次待刷新也拒绝，后续观察或重新绑定不能消除此拒绝。不手工调用 Update/Init/LateUpdate、不替换保留引用，也不把 pending 当作 idle。可空 `registeredColliderCount` 只是有限范围只读计数，不证明归属或接地；未观测仍为 null。fresh 初始化证明后至多一次 NativeResume，再走既有 151 到 501 / 至多 8 个实际 601 / 2 秒 / 14P 接触尝试；不预设实际计数或恢复成功。

既有首帧失败 code 保持不变。`FailureDetail` 与 action `Message` 保留首次失败前提。可选 `nativePhysics.resumeFirstFailure` 另提供脱离 Native 引用的首次判断快照：稳定 code、谓词、阶段/tick/UTC、有界原始数值、观察及已执行谓词。它在判断当时、Pause 之前采集，后续读取不会重新采样冒充失败事实。`true`、`false`、`unknown`、`not_reached` 分别表达；`factsState=not_observed` 或快照缺失均不构成证明，缺失或非有限数值保持 null。接触/充能 pending 不算失败或严格 idle。首次快照不被 Pause、取消或后续恢复观察覆盖。不新增工具、输入、canonical hash 或授权。链接生产接触/接管方法、真实 Store 租约和 Native 替身的回归只证明离线组合与时序，不运行 PhysX、完整 Session tracker、真实保存，也不证明实机恢复。

Native Import 可将 double 宇宙坐标逆投影为 float 本地位置；普通 LateUpdate 以 `relativePos + Maths.QRotateLF(relativeRot, p.position)` 回算，因此不保证与存档 double 逐位相等。仅精确加载的首帧路径在 Arm 时冻结同一 Native frame 及其精确投影端点。首次真实 151 只接受保留原值或该端点；其余本地姿态/刚体/input/能量/world/scene 及 source+1 门不变。同一次 151 完整判断通过后才锁定实际观察到的选中值，首次 501 必须精确匹配该锁定值。禁止 151 后换 frame、引入容差、任意重绑状态或写 Native 位置；普通 strict 检查及 paused hold 仍为原精确检查。接地、严格 idle、原能量/返程及正常 Save 门仍必需；此源码改动不新增公开工具、DTO 或授权，也不证明实机恢复成功。

精确恢复加载后，可在原预算内作一次有界接触尝试：至多8个实际 Native 601 tick（包含失败 Pause 当帧）及2秒墙钟时间。每步先经当 tick 真实151核验，再由同 tick 真实501消费；普通 Update 不消费步数。在该501 fresh 核同一 world/scene/当前支撑、全部非接地前提与成本、14P储备（当前 tick 加原13 tick停止尾部），以及原 elapsed/spent/max、返程/能量/翘曲器及 UTC 限制。只有实际 Native sphere 接地并且严格物理空闲，才可接入既有补能/Save链；守卫失败或尝试耗尽则 NativePause 并隔离。不写 gameplay 姿态、速度或缓存接地状态，不重放旧 Move 或失败 Load，不新增工具或参数。原已注册地形、确认及较新主档保护保持；源码实现不代表实机验收。

仅精确 owned、精确票据绑定的 LastExit 接管，在真实足下探测命中精确 owned 地形碰撞体 layer31，且其余模式/scene/输入/命令/UI/身份/原源文件前提全过时，才可有条件放行一次自然调度的首帧。已核足原2P储备的 bootstrap 及全部已耗时/充能/loaded返程/tick/UTC/翘曲器预算须已成立。此路径不调用 SyncTransforms、不手动调用 Native Update/GameTick，不写 gameplay 变换/速度/能量。须观察真实 Native post-Universe(151) 地形/接触结果，再经真实 pre-player(501) 检查；预检不冒充已观察任务轮次或 idle 准入。即使已请求 Pause，当前 Native 帧仍可能跑完 player(601) 余部，其费用仍须有足额储备并计入 Native 实际读回。接触及 bootstrap 前提成立后，仅原有有界、逐 tick 守护的充能可继续，直到真实501证明 strict13；独立 fresh 返航核心门不变。仍有未证前提就保持精确 owned 拒绝/Pause/quarantine。一次首帧不重开已耗时/上限，也不证明地面已修复、物理空闲或恢复成功。

原生加载前绑定固定源与当前主档的完整文件证据、精确同版本 owned/和平身份、原 Journal 及已成功 checkpoint/journey 来源；任何不可变恢复窗口授权须先持久化，再持久消费受保护凭据。成功 checkpoint 只作证据，绝不是加载源，也不伪造旧 `ActionRecord`。精确新 Native GameLoader 在 frame10 已完成且禁用的 `onLoadComplete` 同步回调，须在 Begin/InitLogic 后、首个 player(601) tick 前绑定新 Native logic，证明 owned 身份、原 Journal 与闭合 bootstrap 包络。在实时证明的运行前提下，bootstrap 要求核心至少2P、loaded 能量至少为受保护返程底线加2P；队列及可能无人机派发须闭合，独立护盾/激光扣费须被排除或由同一已证明的 P 覆盖。充能只使用新加载世界中自然运行的 Native GenerateEnergy，绝不 Resume 原隔离世界。该预检不伪称 Native tick 可用，也不发布 idle owner；证明未决禁止自动主档重存及本地/结构化写入。真实 Native pre-player(501) 须逐 tick 守护 bootstrap，只有某次证明原完整 strict13（核心至少13P、loaded 至少为原受保护返程底线加13P，以及原 tick/墙钟/翘曲器门）后，才可准入 idle owner、释放租约并允许重存，紧邻重存前仍须再核严格条件。原返航核心最低值仍是独立 fresh 返航起飞门，不追加为恢复接管条件。可行性须依 P/g 及 fresh 预算判定，不保证自然充能、后续 Move、任务或返程完成，也不降门或续预算。事后 Update 或轮询不能补首 tick 证明。充能在声明的 tick/墙钟任一上限先到时停止，且仍受原五分钟总接管上限约束；进入充能或更换 Host 均不重开。失败只暂停精确 owned 世界并隔离，不证明物理空闲，也不授予自动 Resume、Load 或重放。保留原 UTC 原件、最大/已花/返程预留 tick 及核心/loaded/翘曲器底线；原剩余储备不足则拒绝。

主存档早于已知接受工作时先停，不加载。独立的 `verified_newer_lastexit` 流程仍要求精确批准、健康且含 Journal 的来源、已知下限与批准候选、证据 1、嵌入身份、完整文件与租约。不推断确认、不伪造隔离、不任意选源、不覆盖主文件。对账保存实体、材料、连接，不能重放成功调用器或伪造旧会话审计。

主恢复、AutoSave0、飞行能力独立，不是选择器，新进度后不复活旧能力。Governor 附着失败保留原声明，不能改归档或替基线。修复后的冷组件可恢复同声明并清观察，不恢复旧信用。

飞行要求新核对正常核心、燃料、专用检查点，使用原生 Fly/Sail 并付能量，轮询到稳定落地。过渡中可选读取 `NO_LOCAL_PLANET` 不是终态，继续轮询同 actionId、延后本地读取，不能重启飞行调用器。

对已核实的 DSP `0.10.35.29659` 普通同星固体行星到达，Native 的 Sail→Fly 门槛为严格条件：地表高度 `<46 m`、相对旋转星球表面的速度 `<75 m/s` 且绝对竖直速度 `<7 m/s`；或高度 `<25 m`、速度 `<85 m/s` 且竖直速度 `<18 m/s`；或高度 `<7 m`。到达时仍处于 Sail、进入有界制动范围但未满足门槛，Plugin 在每次 `Player.GameTick` 后读取旋转行星局部速度和 Native 重力，预测下一次 Native 轨道稳定步骤，再通过 Native Sail 能量路径施加付费修正。每 tick 修正最多 7 m/s，并补偿可能在小幅制动后恢复切向速度的 Native 轨道混合。Sail→Fly→Walk 转换仍由 Native 控制。局部几何无法证明或修正无法付费时，保留原动作的失败/检查点恢复路径。正费用低于 1 J 时只等待下一个 Native tick，不免费改变速度。7200 tick 接触时限及连续 600 tick 接地低速核验不变；此处理不影响气态大气或 Voyager 控制。源码与合成测试不证明实机落地。

有界岸线恢复中，瞬时 Walk 不算到达，精确未完成命令必须持续进度、能量检查直到目标。不能发竞争 Move；要求连续 600 tick 地面低速。终态 `recovery_required` 不能从之后快照改称成功，只有仍公布的匹配检查点可恢复。

冷启动可能因精确主进度更新而使失败飞行检查点退役。不能改 ticket 或复活 token。公布的主受保护恢复是进入更新时间线的独立流程，检查后再新飞行、新检查点。失败重试在资格仍有效时可重复加载同匹配点。稳定到达后确认能力消失，并正常保存主世界使退役持久。

只返航任务在起飞前或落地后须停止时，以 `prepare_cancel_voyager_flight` 提供已披露的 `returnOnlyRecovery.taskId`、准确会话/当前星球，再commit一次；核验正常Pause和锁存的首个停止事实。正在飞行则使用飞行自身actionId及既有退出/刹车流程。两种停止均不授自动Resume或另一次尝试。

经单独确认的只返航检查点 Load 后，等待原动作 terminal/succeeded 且 `returnOnlyRecovery.nativeHandoffState=proved`。身份接管仍可能处于 pending；Native501 idle/能源保护完成前，普通写入与重存继续阻塞。它使用本次独立返航上限，不返还旧账额度。接管失败时保留原结果及首个同次失败证据，维持暂停，仅执行 fresh 预检实际允许的准确暂停保全保存。该保存不授健康、恢复凭据或重放。后续冷安装前先保全当前进度。开发阶段先构建测试、按需一体实装，再进行功能验证；功能验收完成后才生成最终手动/Thunderstore 双包。


中断返航无最终源tick观察时，冷恢复仍作废原剩余tick。另经用户批准的 `returnOnlyTask` 才可经准确合格检查点授予一次新任务，至多1200墙钟秒/54000游戏tick，必须明确接受未存进度损失并在commit确认。先完成离线准备，再开始已批绝对执行窗口；保留原终态、账目、资源底线及完整文件。核对prepare提案回显和会话任务绑定，仅返原母星，恢复后立即普通Save，到家再次Save并核完整证明。到家正常保存前继续拒绝其他写入。Plugin在新额度内保留停机/尾部成本，无客户端时也会在耗尽后暂停。有限观察器与游戏须独立于调用宿主的清理机制，读档前核验实际游戏进程；原操作消失时不重启，也不把进程创建回执当作任务接管成功。

继续原返航是另一种续接方式，不签发新游戏tick。空闲主菜单下fresh prepare须提供 `continueOriginalReturn=true`、未来的绝对UTC `returnContinuationDeadlineUtc`（不超过3600墙钟秒），以及精确的journey、失败flight action、checkpoint ID、checkpoint tick和指纹。原旅程期限必须已过；恢复后的原旅程仍为 `remote_landed` 且 `ReturnLeg=true`，原返航动作须以 `outcome_unknown` 终结并有 `recoveryRequired=true`，且不能已有 `returnOnlyTask`。提案指定的当前fixed LastExit才是加载源；准确checkpoint只作证明。commit须同时提供 `userConfirmedInConversation=true` 和prepare回显中的准确 `confirmationDigest`。提案保持原spent/maximum tick、期限、返程储备及失败账目，并回显 `additionalGameTicks=0`。身份、Journal、ticket、checkpoint、action、源文件指纹或期限缺失/变化时一律拒绝并保留隔离；不重放未知旧动作，也不替换成旧源。严格Native501 idle/能源接管成功后，只允许原返航、正常停止和普通Save；付费Native Sail近程控制仍消耗原旅程时间额度。

当前场景执行从当前 [Spherewright-Lab](https://github.com/Arcueid77/Spherewright-Lab) 检出目录开始，先读取其当前 [AGENTS.md](https://github.com/Arcueid77/Spherewright-Lab/blob/main/AGENTS.md) 与[活动交接](https://github.com/Arcueid77/Spherewright-Lab/blob/main/operations/active-handoff.md)；本内嵌指南不授予权限。[Lab 固定快照](https://github.com/Arcueid77/Spherewright-Lab/tree/14478a03c64c550e644c559405c8496b647552e7)与[已验收指南](https://github.com/Arcueid77/Spherewright/blob/2a7a98d1932c404e3a7abc2c11233d9c0b8780d9/docs/agent-playbook.md)仅保留历史证据、示例。历史成功绝不授予重放权限。

## 同会话暂停水面来源预览

原 Move 已终态 unknown 且同一 owned 会话保持原生暂停/准确隔离时，可用 `spherewright_preview_same_session_surface_recovery` 对同星球的有限新目标做只读检查：传当前星球、原动作 ID、revision、新鲜玩家 `stateHash` 和目标坐标。`awaiting_second_frame` 只表示仍需第二帧；`source_bound` 要求两秒内两帧稳定、原航程/日志和原生场景、移动模式及能源检查，但不证明路径无障碍或实际落地。核对准确会话、星球、revision、玩家状态哈希、原动作、目标、600 tick/20秒和只读、不可执行、未Resume及旧结果未改回显；缺失或不一致必须拒绝。未提议时窗时，原墙钟储备不足返回 `same_session_surface_original_wall_reserve_unproved`。可选传入更晚的 `proposedRecoveryDeadlineUtc`，对有限新时窗做假设核算，保留原有/当前截止及tick、能源和翘曲器储备；核对版本2回显中的准确提议、零新增tick和 `proposedWindowApplied=false`。它不授权或应用新时窗，不提供令牌，不解除隔离、不移动、不保存/读档。可执行水面恢复仍需另行实现、原生准入和实际验证。

## 同会话暂停闲置的原地复核

同一运行进程内，远端闲置保护导致暂停后，先读取当前会话，以精确的 `writeQuarantineActionId`、星球和 revision 调用 `spherewright_prepare_quarantine_reconciliation`。现有接口除核销结果未知的建造外，也可复核仍然保留的闲置控制绑定。检查 `completionCondition`：此分支要求相同世界、玩家和控制器，未改变的原旅程，没有未决动作或其他写阻塞，重新证明静止 Walk、接地以及原剩余 tick、墙钟、能量和翘曲器储备。Prepare 不恢复游戏运行。

使用该计划和原幂等键只提交一次。成功 commit 在当前原生世界恢复运行，并只解除匹配的写隔离；不 Load、Save、重发 Move、改写成功/失败/未知结果、续期或返还已耗资源。新操作前读回健康会话。世界或 Host 替换、检查点接管未决、仅返航范围仍活跃、未知动作、观察变化或储备过期仍拒绝。此操作是明确提交，单独点击游戏的“继续”不会清除写隔离。

## 保存后回主界面，在同一进程恢复

已有普通 Save/Load 授权时，使用 `spherewright_prepare_return_to_main_menu` / `spherewright_commit_return_to_main_menu`。先核当前 session/revision，等待已接受动作和加载结束。运行中的世界要求角色落地无指令、真实施工无人机闲置；使用已绑定的 `preserveQuarantinedProgress=true` 时则保持暂停，无需先接地或等待无人机闲置。远端恢复失败、尚无新落地闲置控制器时也可使用已绑定的暂停保存，仍须通过其自身准确世界、暂停及隔离检查。预检不保存、不离开世界。提交先普通保存并核验完整当前 owned 文件，再执行原生 EndGame；还可能生成正常 LastExit。查询原 `spherewright_get_action_result`，直到 `succeeded=true` 且 `mainMenuReturnReadback.mainMenuVerified=true`，并另核新 session 未载入世界；游戏进程保持打开。读档仍另需精确存档身份/进度、完整备份、新鲜恢复计划/摘要及适用授权。保留原回执和累计预算，回菜单不授新任务。失败先保留原件并调查、不重放。只有已授权 Mod 换装或其他具体技术必要条件才关闭进程。

### 已存未供电电塔及远端传送带端口

远端主档恢复可额外证明已存未供电矿机及可选空被动ILS旁最多两座已完成的2201电塔。每座须有原已扣料、完成且真实无人机闲置的回执，精确原生实体/姿态/组件/连接，以及空的已退役预建槽。整个绑定电网只含这些节点，不含发电机/蓄电器/能量交换器，储能、供能、输出及容量能量均为零。因此可接管已连电网但未供电的矿机；不授新建、缓冲写入或已供电站点恢复。缺证、异源、活动中或带能量状态仍拒绝。

远端传送带预检遇到原生合法但超过12个NEW传送带的能力上限的路径时，会继续检查既有有界端口候选，不截短路径、不改调用方已批准材料额度。若所有原生合法候选均超限，拒绝信息报告其中最少所需数量；该数量只是观察，不是增加施工预算的授权。

远端`native_grid`延伸可复用一条已付料/已完成2001传送带的准确开放尾端，但须完整当前源货道为空；仍只创建2..12个NEW对象，不接既有终点、不作高架。prepare、commit/start及Native Create之前均重新核源带/整道/货物和原邻接绑定。复用既有普通非拆除source-cover业务路径，证明旧身份/货物保持且只增加slot0的新互反输出，不再次扣除或创建旧源带。持久`emptyBeltSource`证据绑定该准入，并在完成、已付待建续接和保存现场核对时证明源实体/碰撞体的原生派生旋转及原邻接；已付续接不重放Create，也不要求已运行货道重新清空。仍须当前闲置锚点与实际抬高目标姿态满足已证明的施工包络，并满足真实物料、时间、能源和返航限额。

12节传送带是产品能力上限，不是材料授权。调用方若只获批8节，必须保留该额度，直到所有者另行批准增量；准备或测试较大的计划不授权提交。原生工作/停机时间、真实无人机闲置、原动作、材料实扣及返航储备检查均保留。

远端主档恢复还可识别原未供电矿机与被动ILS之间一批已完成、已付料的2..12节传送带；ILS首槽仅可为已配置1013供应/上限100且仍为空。必须匹配所有原实体/姿态/组件回执、一次全批传送带扣料、后来新增的完整端点拓扑、已退役预建槽、全部为空的完整Native货物路径以及整个零能源来源电网。仍须真实无人机闲置；不接纳已供电工厂、货物、订单、额外实体及活动/unknown施工。该证明只读现有状态，保留原塔的已封存失败/停机历史，不新建工作或改写回执。

已连接的物流站 **Input** 带口会通过已配置存储接收兼容货物。`logistics-station-belt` 可为没有待处理端口货物的已连接 **Output** 带口选择或更换输出物品。带上已有货物会继续流动；切换前应核对线路及下游筛选。该工具不能用于 Input 带口。

物流站存储槽的数量和增产点均为零、没有未完成订单时，可改选其他已解锁物品；仅有物品配置不表示槽内有库存。改用前应检查引用该槽的输出口和下游货物。

少量手动供料可使用 `player-to-assembler-input`，将随身的 1–100 个物品转入制造台当前配方的准确输入。读取玩家和设备，将设备的 `configurationStateHash` 填入 `expectedStorageStateHash`，准备期间设备可以继续加工。配方、连接或缓冲发生变化时重新读取。核对 `assemblerInput` 方案后提交一次，验证同 tick 的物品与增产点守恒。后续加工及自动供料另行观察。

为物流配送器补入配送运输机时，读取已建成的 2107 及其完整的 `stack` 附件观测。用 `player-to-distributor-couriers`，将配送器实体 ID 填入 `storageEntityId`，物品填 5003，并提供新鲜玩家哈希及 `stack.stateHash` 作为 `expectedStorageStateHash`。数量等于零增产点的随身运输机和 `courierCapacity - idleCouriers - workingCouriers` 两者中的较小值。核对绑定的 `distributorCourierSupply` 方案后提交一次，从同 tick 结果核对空闲运输机增加和背包扣减。配送器原设置和仓库存货保留。实际配送以运输机派出和货物抵达为凭据。

开通仓到仓配送时，读取两端已建成的配送器堆叠，用同一已解锁物品作为筛选。供方准备 `logistics-distributor-storage-supply`，需方准备 `logistics-distributor-storage-demand`。使用 `recipeId=0`，将货物填入 `filterItemId`，并将新鲜 `stack.stateHash` 用作 `expectedFactoryStateHash`。逐笔核对 `plannedDistributorStorageMode`。新建原生配送器可处于玩家模式 `Both`，仓间角色为空。筛选为空可正常开通。原仓已有货时可能预填筛选。若原仓只存该物品、运输机全空且自动补机关闭，可沿用该物品开通仓间供应。配置方案显示玩家模式切为 `None`。仍须排除在途玩家货物和受影响的订单。对应的 `logistics-distributor-storage-off` 使用 `filterItemId=0` 清除空闲的仓间设置。再补运输机，核查原仓物料、目标容量、供电、派遣和实物抵达。

同一已封存最小连接还可接管恰好两台已付料/完成的2203风机。必须绑定两份原回执、同物品旧实体归属、全部发电机/电塔/电网、所有原实体及当前真实无人机闲置。只保留绑定矿机的1013输出、上限100的被动供应槽，以及完整解码且无增产点的1013传送带货物。其他发电源、充电设施、蓄电器、能量交换器、异物、额外实体和未完工工作仍排除。该入口只读完整已存运行矿场，不授施工、能量或新航程资源；保留实际原生供电和运输测量，不把目录中的四舍五入估计当成已经提供的电量。

## 外星工厂分段保全

普通熔炉、Mk.II制造台、化工厂、小仓、液罐、聚变站、弹射器和发射井沿用相同的原生放置、全批一次实测扣料、有界无人机施工及准确组件/耗电器/姿态证明。生产配方、分拣过滤、仓储和弹射器轨道配置使用既有正常业务方法，并核新鲜有限远端即时动作预算。远端不开放普通无人机总开关；受控施工独立负责派遣预算。实际材料额度仍须来自调用方已获授权的范围。

保留准确`buildId`与原回执。默认续建不延长旧截止时间。在已知`paused_idle`物理停止且旧窗口过期后，可通过`prepare_blueprint_build(resumeBuildId=..., allowNewPaidConstructionWindow=true)`显式请求新的一次最多3600tick/60秒准入，须得到`plannedPaidConstructionReadmission=true`同源回显。旧窗口证据原样追加保留，原待建体ID/Create动作/扣料不变；新鲜原生闲置/几何/成本及原旅程、返航、能源、翘曲器预算仍须通过。该普通路径不接纳活动/unknown原动作，不重建待建体。保护存储最多4096计划、每计划16个旧窗口，总计不超过64MiB；达到界限拒绝，不淘汰历史。历史超过旧版128计划或4MiB上限后，需保留新版运行文件，直到未来有受支持的历史迁移方式。

当unknown仅指物理停稳未证明、而原Create/扣料及准确已付待建对象全部已知时，须独立的保存源恢复角色：新鲜准确owned恢复只观察已有已付无人机目标/返回及完整已付现场，证明更晚的禁派遣Native工厂pass和严格物理闲置后，追加`savedPaidStops`，绑定新源/会话、不可变原控制/扣料hash和已建对象映射；原unknown结果/控制保持不变、不调用Create，待建仍是待建。只有当前恢复owner可对同一`resumeBuildId`、`allowNewPaidConstructionWindow=true`再fresh prepare，独立有限窗口原样追加旧控制，原预建/扣料不变、不作新物料提交。映射不足、Create/扣料仍未知、另一会话、未证停稳或证据被改均拒绝；原生接地、当前几何/成本及全部返航/储备门保留。

成功出航并实际抵达后，无进度损失的当前主档恢复也可保留一批已完整建成、已付料但原动作仍为unknown的施工；较新的固定LastExit仅在它是准确当前无损边界时可用。当前受保护隔离可指向该施工或之后失败的恢复；唯一已付批次仍须绑定其自身原生Create，并独立核对完整保存现场、扣料、实体映射、禁派遣状态、已观察到的仅返航无人机及剩余Journey储备。新恢复只观察已有返航并记录更晚的物理闲置证明，不重新施工、不改写任一旧动作结果，也不将建成实体视为物流已运行。待建对象、来源变化或不唯一的已付批次不能使用这一较窄路径。

保存中的仅返航尾段在准入时按支持的最慢原生节奏一次性固定墙钟时限，因为加载器阶段的节奏可能早于存档世界较慢的节奏生效。原有限游戏tick、充能及Journey范围仍不变，观察不续期；条件失败时也尽可能记录同次判断的墙钟/tick、锚点及缓存状态。

远端闲置交接仅容许不超过0.00001米/秒的极小原生物理残差；队列或RTS移动仍须为零，并继续核验真实接地、归属、能源及原预算，避免把浮点噪声误判成活动移动指令。

已存现场恢复须逐一证明全部实体/待建体有已付料的已知回执、无人机真实闲置，以及原连接和后来付料连接的完整双向并集。因此可承认新带/分拣器接入旧机器，及原生合法复用已退休待建体槽。额外/缺失实体、无回执连接、单向边、unknown提交或其他旅程未完工对象均拒绝。正常配方/过滤等可变配置与不可变施工身份分别观察。准确存档/进度、原生首帧/接触/能源门不放宽，不加载或创建远端工厂，不增加旅程/时间预算。源码及替身测试不等于已实装外星验收。

旧空带源完成摘要绑定当时Native碰撞体编号，而编号在加载时重新登记。冷恢复先仅核对已付对象身份，再证明整个已付工厂当前姿态、组件及双向连接并集；只有完整证明通过，才以准确world/factory/session及不可变原施工绑定，另外建立仅驻内存的新源摘要。原持久hash及unknown回执不改。此后每次仍须证明当前原生路径推导的实体/碰撞体旋转、源旧邻接及当前会话摘要；另一加载、缺失付料对象/连接或当前池变化均拒绝。该角色不创建对象，也不在严格恢复闲置前授施工准入。

该独立绑定恢复可遇到Native保留的禁派遣施工搜索候选；它不同于活动无人机或已预约发射的工作。只允许准确已付待建体的有限唯一子集，Native数量一致、目标值有限，修理/重建目标为空，所有待建体的builder模块预约均为空。将源候选集绑定准确world/player/factory/module/session及不变的原扣料；后续只能减少该集合。初始化、接触、充能共用此证明，不清缓存、不启派遣。已有发射预约、其他builder、新候选、缺失已付对象或失去会话绑定均拒绝。独立停止证据/新已付窗口前仍须更晚Native工厂pass、严格接地机甲及无人机池真实闲置，不能把搜索缓存当作物理闲置。

独立已付新窗口按将写入新控制的当前严格接地锚点，计算全部几何与返回储备；prepare、重验、start及后续检查使用同一锚点。普通续接保留原锚点，活动中或未过期unknown不能取得替换锚点。旧控制/历史及扣料不改，实际姿态距离、成本、核心/loaded能源与返航门保留。费用拒绝不能通过暗改旧锚点或提高能源上限解决。

显式有界地表恢复中，完整、无外来对象且为空的脚部切面可能在宽球探针中先碰到准确owned物体的侧面；该侧面不能称为支撑平面。此时仅可另取从脚部上方开始、首命中准确当前地形的独立向下射线，仍按原0.5法线及[-2,0.2]米高度界限证明平面。首命中缺失/外来/未知、切面不完整、已有重叠、替代命中非当前地形或射线不支撑均不得借用此分支。两次事实及实际选用者均保留；Native接地仍须真实观察，最终严格接地/零尾闲置门不变。

## 首枚火箭：观察

详细检查已有2312发射井增加`silo`：合法物品1503库存/增产点、原始周期/目标标志、已有原生火箭ID/来源星球/目标节点/位置、接收节点结构点及恒星驻留工厂发射井覆盖。覆盖不完整时数量保持null，部分列表只代表部分观察。`firedAnimationActive`不是发射回执。须交叉核对制造/供料/准确消耗、来源隔离、真实飞行和目标抵达结构点增长。观察不创建球体/层/节点、不订购结构点或发射火箭。最小接收目标创建、真实发射/恢复仍需分别具备正常公开路径及证据。见[原生研究](https://github.com/Arcueid77/Spherewright/blob/06ba214792a610d9c3d25191f4c3c28473796361/docs/research/game-api-first-rocket.zh-CN.md)。

## 首张太阳帆：弹射器与戴森云

所有者指定的0.5首帆窄扩展复用正常制造、施工、供电和分拣供料。对已完成2311弹射器的详细`inspect_factory_entity`新增`ejector`，包含帆数量/增产点、固定/运行轨道、原生目标状态、周期原始时长和本地恒星已存在云的观察。null及轨道/恒星弹射器覆盖不完整均保持未知。`firedAnimationActive`是动画标志，明确不算发射回执。发射状态应读取弹射器专用字段；通用生产进度不描述发射周期。

选择固定轨道前fresh检查精确本地弹射器，再用`prepare_configure_building`，设置`mode=ejector-orbit`、`recipeId=0`、`ejectorOrbitId`及`expectedFactoryStateHash=ejector.configurationStateHash`，其他模式参数全部保持默认。原生自动选轨须关闭；正数目标必须存在并启用，0清除固定目标。核对`plannedEjectorOrbit`后只提交原token/key一次并核销结果。原生`SetOrbit`调用保留库存/增产点，不制造、供料或发射帆。实际运行由原生供电、几何和射界决定。以原制造/供料库存、精确弹射器消耗、来源隔离/覆盖及云中弹道/抵达交叉观察，随后正常保存并验证支持的恢复。轨道预检成功、动画或单个全局计数均不足以验收。
## 射线接收站模式

新鲜检查一个本地已建射线接收站（`2208`），用 `prepare_configure_building` 设置 `mode=ray-receiver-photon` 或 `ray-receiver-electricity`、`recipeId=0`，并以 `rayReceiver.modeStateHash` 作为 `expectedFactoryStateHash`；其他模式参数保持默认。光子模式要求原生光子产物已解锁。产物缓存必须精确为空，包括小数部分：原生切回发电时会清空缓存，返还整颗光子时还可能丢到地上。核对 `plannedRayReceiverMode` 后只提交原 token 一次，再检查 `rayReceiverModeReadback` 中的同 tick 模式和原生状态保留。切换模式不代表产出光子或持续供电，须另行观察供料、接收条件和实际输出。

## 大球层分段读取

普通球层读取截断时，针对同一球层请求 `get_dyson_state`，设置 `layerPage={"limit":100}`，随后以相同球层和 limit 跟随每个 `nextCursor`。每页须有 `completeNativeCapture`，且 `snapshotId`、`designStateHash`、采样 tick、页数与声明总数一致；收齐后按节点、框架和壳面 ID 去重再汇总实际交付量。各页来自一次有界原生快照，不是不同拓扑的重复读取。完整对象清单本身不证明球壳无缺口：还须单独核验实际几何与所有交付点。过期、错配或未收齐的页面不能作为完整证据。

## 普通机甲施工无人机

提交新的普通施工前先读玩家：总开关与施工开关均须开启，并至少有一架存活无人机。关闭状态仍可做只读几何/端点资格检查。要在施工开关已开启时显式开启关闭的总开关，使用`prepare_configure_building`，`mode=enable-mecha-construction-drones`、`entityId=0`、`recipeId=0`，`expectedFactoryStateHash`使用新鲜**玩家**`stateHash`，其他参数全部默认。须读到`plannedMechaConstructionDronesEnabled=true`，然后以原token/key提交一次。原生`ConstructionModuleComponent.ToggleConstructionDrones(factory,player)`仅将OFF切到ON并正常搜索现有建设/修复目标，不创建待建体或瞬间完工；开启前核对当前可调度工作与预算。保留已接受/付料的待建体并核销原动作，超时或重载后不得重新创建。源码验证不等于实装施工/恢复验收。


## 普通发电机冷启动

新建或已完全耗尽的燃料发电机须先正常放入燃料，供电分拣器才能运行。fresh检查准确已建2204火电或2211聚变机组及玩家；使用`prepare_transfer`，`direction=player-to-generator-fuel`、`storageEntityId`填该机组、正数原生接受燃料及count1..10、`expectedPlayerStateHash`和机组完整`stateHash`作为`expectedStorageStateHash`。须空手、来源燃料inc0、正常建造交互距离，机组缓存燃料/热值、已加载余热及当前容量/发电均为零。原生恰好烧完最后余热后仍可能保留此前加载的燃料ID；本子集只接受与拟补燃料相同的残留ID，插入过程中保持该原生ID不变。残留ID本身不代表余热或燃料库存。核对`generatorColdStartFuel`中的身份/数量/原生操作回读后只提交原转移动作一次，核销同tick背包/机组的等量反向变化。由原生`PlanetFactory.InsertInto`正常插入燃料，不直接写游戏缓存/能量或推进模拟；后续燃烧与发电属于普通原生行为。冷插入不证明供电、运输、制造或真实验收；此子集不支持热机补料或燃料取出。


保存中的静止原生Drift或未接地Walk可选择一笔**新的有界地表恢复Move**：在`spherewright_prepare_resume_owned_game`的`authorize_remote_primary_recovery`模式提供完整`surfaceRecoveryTargetX/Y/Z`三坐标，`additionalVoyagerGameTicks`须符合另获的所有者有限授权并准确回显（没有该增量授权则为零），充能上限至少600tick/20秒。来源必须是独立完成的保存落地准入，或具备原生启动及成功出航证明、无进度损失的准确远端保存。后者须以调用方保留的现场边界提供`surfaceRecoveryExpectedSourceGameTick`，核对准确回显及候选tick、`successfulOutboundSurfaceSourceUsed=true`、`completedSavedLandingAdmissionUsed=false`和零披露进度损失。此专用预期tick不同于通用凭据边界`minimumRecoveryGameTick`/`expectedRecoveryGameTick`；当前主档比凭据更新时，通用两项留空并核对专用回显。文件检查不认证调用方此前的现场观察。目标、可选预期tick和600/20上限均绑定fresh披露/`confirmationDigest`。缺坐标、错误来源或保存tick、其他模式、混合程序及错误回声均不暴露planToken。它不重放未知Move，也不会创建所需存档；保留原回执，现场边界未被保存覆盖时不得读档。

若同一世界正常保存时使用了不同名称，该成功出航地表模式可显式设置 `restoreRenamedLastExitIdentity=true`，并提供 `expectedRenamedLastExitContentHash`（固定 LastExit 完整文件的 `sha256:` 加小写 SHA-256）。仍须提供独立观察的准确保存 tick，通用凭据 tick 两项留空，不接受进度损失。Plugin 核对固定 LastExit 与原主档的原生创建/星系字段、完整来源哈希、原 checkpoint 和 Journal，才回显 `renamedLastExitIdentityRestorationPlanned=true` 及匹配哈希。精确原生加载器完成后，先核加载的来源名称和 tick，再通过正常游戏名属性在内存中恢复受管身份并接管；用户命名的存档不受修改。后续正常主档保存仍要求既有原生恢复成功。创建字段匹配及文件哈希不能认证调用方此前的现场观察，也不证明落地；仍须保留现场切面并重新核验。

新的 resume 任务绑定保存的世界、玩家、场景和当前能源后，控制一笔普通原生 Move。受控的原生 Drift 可以越过水面，不要求脚下立刻有地面或目标周围整片干燥，也不把这种状态称为已落地。控制器持续核对准确订单、原生模式和场景、逐 tick 能源及原旅程储备，并将工作限制在 600 游戏 tick 和 20 秒内。实际到达有支撑的 Walk 地面时，即使尚未走到指定目标，也停止订单并等待真正接地、运动尾部归零后才允许普通工作。无法完成时保留新失败并暂停；不重放旧 unknown、不设置位置或注入物品。`nativePhysics.resumeSurfaceRecoveryMove` 记录新订单和实际落地。

原活动Move耗尽原有接触丢失停止预算时，`nativeFirstFailure`记录原pre-player当刻复制值：地面查询、实际/帧移动模式、速度、RTS/手动尾部、能量、停止起止tick及订单状态。该截点中的post-player停稳、后续Pause、序列化及Resume保持not_reached；后来的Walk/speed0观测不覆盖首个失败、不认证旧任务成功或续发停止预算。

## 施工cadence与已保存返回中无人机尾程

新施工控制记录原生固定步长、独立有限工作/收尾时钟及同决策首错。游戏tick、完整帧能源、准确归属、固定锚点、停止派遣、原生工厂屏障与物理闲置仍必须证明。轮询仅可延续观察租约，不能延续已锁定收尾期限；旧控制保留旧时钟和序列化。新的显式owned恢复仅可为一份完整已付且已建批次收束尾程：原停止原因必须为 `construction_complete_draining`，派遣关闭、原绑定未丢失、完整站点成员/拓扑准确，所有活动机甲无人机均为无目标的原生stage4返回状态。新来源按自己的有限准入逐tick计费；后续追加的保存尾程证明绑定未改的原控制/动作以及真实更晚工厂pass和物理闲置。旧unknown/失败结果不改写、不重放；新建对象仍须独立fresh prepare。当前维护源码不等于已安装或实机验收。

远端 `enable-mecha-construction-drones` 不获得通用immediate模式许可。独立原生准入只在玩家严格闲置、全部自有无人机物理闲置、所有原生建造/修复/重建目标数组及当地待建池为空、完整当地已付工厂/拓扑已证明时，允许OFF→ON；仍须通常的一tick原行程储备。任何待建、修复、外来对象或工作无人机均拒绝，不得借此开启无预算施工。这闭合停止返回→健康但关闭→准备下一施工的生命周期，不改历史停止设置或结果。

## 稳定施工准入与已付待建恢复

新施工要求真实501中连续四次玩家姿态稳定、刚体/控制器零运动，以及独立自有支撑面距角色脚部不超过0.04m；宽范围Native sphere命中和报告速度零不能单独证明接地沉降已结束。拒绝不创建/扣料，只等待自然物理后fresh prepare。派遣后原固定锚点、模式及完整能源/无人机包络门不变；pre-player失败在Pause前保留同决策模式/锚点首错。

显式确认的当前来源恢复也可让原自有Native无人机仅继续原保留已付待建ID：派遣保持关闭，完整站点扣料/待建/实体/拓扑证明、新有限费用几何控制及全部队列目标必须绑定该批次。不调用Create、不新增扣料、不换目标键、不改旧结果。真实Native工厂callback核销完成后，下一整站检查读取已建状态；后来的物理闲置证书保留原控制哈希与unknown动作。工作/返回阶段、自有海面trigger与固体地形、初始化和最终闲置分别建模。活动无人机快照仅复制有界观测，覆盖缺失或不完整不能成为许可。

载入的当前地形支撑及其正常151中layer31→9转换沿用同一有限接地包络，必须由完整独立固体投射、精确归属和源几何选定。真实物理cadence固定原始墙钟截止，轮询不续期。下落中的球形接触仍为待定；健康接管必须真实Walk，刚体、控制器、角速度和Walk/Drift RTS尾部全零。施工锚点还须连续真实501稳定帧及自有向下支撑平面，高度使用原生Walk脚球范围（根点+.15、半径.35），不能把角色根点当脚底。事实捕获中断时保留原捕获首错，不让后续接地组合覆盖。

明确确认的任务扩展不扩大单次返航。Native读取器以protectedRemainingJourneyGameTicks保留实际任务剩余量，只把原有限返航段分配给飞行预检；路线哈希同时绑定两者。飞行启动保留原Journey上限/期限、累加实际已耗时间，控制器继续使用原返航储备；预算分配不退款、不授予权限，也不降低能源/核心/翘曲器下限。

有限跨星辅料包先核真实货船运量、最小装载、翘曲器、库存及两端。logistics-station-delivery模式绑定新鲜精确站配置哈希，仅对空闲星际站设置原生UI的1..100%货船最小装载。只改deliveryShips，同一回调完整核对站和玩家库存未变；Plugin必须回显plannedStationVesselDeliveryMinimumPercent后MCP才暴露令牌。该本地正常配置不代表运输/抵达，不授予物料或翘曲器；远端Voyager也不把此模式当无预算即时执行。

本地物流可在同一模式改用 `stationDroneDeliveryMinimumPercent`，将非采集型行星站或星际站的原生无人机最小装载设为 1..100%。无人机和货船百分比只提供其中一个，并提供新鲜 `expectedStationConfigurationStateHash`；MCP 须核对 `plannedStationDroneDeliveryMinimumPercent` 回显。正常 UI 字段只改一次，立即核对已观察的仓储、机队数量、能源、玩家库存和其他配置。无需停止正在工作的机队，但在途货物、派遣和抵达仍须另行取证；该设置不创造物品或直接发货。

当前原生物理观察额外复制帧移动模式、Walk/Drift RTS和手动速度、垂直速度、当前订单存在/targetReached及排队数量；它们不是动作凭据或可复用停稳证书。原生PlayerOrder到达采用随速度变化的水平测试，调用端arrivalTolerance则是三维条件。慢物理节奏下正常减速可停在更严终点之外；保留原停滞结果，选择不同的有界干燥落点并实读接地停稳，不重放原落点或改写速度。


普通大小仓库可选择准确层，或通过其已安装配送器选择父层。须核对`nativeStorageConfiguration`的选择器、实际目标、完整层/挂件集合及其他层保全证明。每次操作修改所选层，原同tick的`storageConfigurationReadback`及`otherLayersPreserved`证明库存、配置与整链保全。

### 空闲生产设备重置与原生材料守恒退回

使用 `prepare_transfer(direction=production-reset-to-player, storageEntityId=<准确设备>, itemId=0, count=0)`，绑定新鲜玩家与设备完整哈希。此独立披露动作调用正常界面的原生业务方法 `FactorySystem.TakeBackItems_Assembler` 或 `TakeBackItems_Lab`，退回全部已披露输入/产物，并将配方或功能重置为空。提交前核对 `productionReset` 及完整 `itemBudget`，只提交一次；后来物流或机甲自动补料导致数量变化不能作为重放理由。

只准入已证明空闲、主进度及额外生产进度均为零的制造设备或独立未堆叠研究站。科研站材料点数与增产点数都须准确整除3600，零碎点数保留并拒绝，不能取整；完整科研材料是未消耗库存，不是已上传科研退款。必须以独立空白且无过滤的背包格保证全部退回空间，不依赖其他物品竞争的部分堆栈。相同tick核对完整背包总量/增产点、设备归属连接和科技不变；不使用背包、机器buffer、进度、科技、能源或模拟setter。活动远端旅程拒绝可能激活未核算机甲科研的矩阵退回。回显缺失或不符不暴露令牌；能力本身不证明新配方、制造或场景验收。


### 原生机甲翘曲器自动补给复选框

以 `mode=enable-mecha-warper-auto-supply`、实体/配方0、新鲜玩家 `stateHash` 作为 `expectedFactoryStateHash`，其余参数保持默认值，调用 `prepare_configure_building`。必须获得可空回显 `plannedMechaWarperAutoSupplyEnabled=true`；缺失或false拒绝该组合。受管玩家须接地严格停稳、无手工制造或忙碌施工无人机、旅程已闭合，原生舱为精确的单格filtered1210/stack20。空舱、部分舱和满舱均可，因为此操作只把关闭的复选框打开，不调用 `AutoReplenishWarper` 或 `UseWarper`，不写库存或改变旅程储备。原动作的 `mechaWarperAutoSupplyReadback` 必须证明false→true，以及即时完整背包/舱count、inc守恒；读回不完整时可空after仍为未知。不得重放accepted或unknown写入。随后必须新鲜预览路线并重新prepare出航：只有经证明的原生自动设置才允许计入背包翘曲器，原额外/返航储备不变。

此设置路径已按DSP0.10.35.29151核对：`UIMechaWindow.OnAutoReplenishButtonClick` 的case4切换原生标志；普通航行先尝试使用舱内物品，失败后才走自动空舱补给。该标志由正常原生导出/导入保存。源码/构建测试不代表实装或实机验收。

## 原生垂直叠放

与1座集装机连接的独立空基础带路径可使用`prepare_configure_building(mode=reverse-belt-path, entityId=<传送带>, recipeId=0)`，绑定完整路径、无持货的普通分拣器及集装机叠放链。使用所选带新鲜完整`stateHash`，核对`beltPathReversal`后只提交一次。原生反向业务操作保全既有带实体和完整背包库存，反转路径方向、调整关联分拣器偏移并重新匹配集装机端口。核对`beltPathReversalReadback`后单独观察真实流转。范围上限64带/4096格，要求真实静止、空手及旅程闭合。

原生单件放带使用`prepare_transfer(direction=player-to-belt-cargo, storageEntityId=<传送带>, itemId=<背包物品>, count=1)`及新鲜完整玩家/带状态哈希。须核对`beltCargoInsertion`中准确的`CargoTraffic.PutItemOnBelt`操作、所选带、空的独立开放路径和单件背包扣除。此原生UI业务操作要求来源inc0、空手、真实静止、复制队列空、旅程闭合，以及完整路径全部成员位于建造交互距离内，路径上限4096格/64带。原终态证明同tick完整背包/路径的数量和增产点守恒，后续正常输送及设备消费单独观察。路径变化后重新准备。

有界运输库存回收使用`prepare_transfer(direction=belt-cargo-to-player, storageEntityId=<传送带>, itemId=0, count=0)`，披露完整独立开放路径及关联普通分拣器手持货物，须核对`beltCargoPickup`和完整item budget。该子集要求空手、真实静止、复制队列空、零增产点货物、至多4096格/64带/1000路径物品及完整背包容量。活动外星旅程中，通用本地转移准入还会核对实际落地会话及剩余返航储备。由原生`CargoTraffic.PickupBeltItems`及`FactorySystem.TakeBackItems_Inserter`回收，原终态证明同tick完整背包数量/增产点、被收货物为空，以及成员姿态/连接/过滤保持。后置检查不完整时保留原动作。

原生目录覆盖储仓、液罐、研究站、分流器样式、自动集装机和喷涂机。`maximumLayers=null`且`heightLimitKind=native_reach`时，由原生建造高度及可达范围决定准入；`maximumConstructionHeightMetres`回显当前原生高度额度。喷涂机使用原生Addon工具及径向2.666667米偏移。逐层核对集装机缓存物品/数量/增产点及模式，喷涂机传送带身份、增产剂余量/喷涂次数及工作状态。

仓库叠放通过双向13→0连接绑定顶部物流配送器，普通原生创建负责把同一配送器抬升到新层。计划保留其原身份，终态整链回读包含新父层/姿态、配置、配送机和货物。创建同tick核对挂件及既有各层的材料与能源守恒，待建或未证实挂件阻止准备。

`get_build_catalog.stacking`列出原生物品/模型样式、允许的下层物品、旋转规则、层数上限、解锁与背包数量。检查正数已建成锚点，并要求完整`stack`观察。选择器可指向任一已建成层或原生仓储挂件，返回顶层才是实际放置锚点。待建、循环或不可用的链须先重新核销，再考虑增加一层。

调用`prepare_build`时提供`stackOnObjectId`、`expectedStackStateHash`和可选`preferredModelIndex`，省略地面、资源、传送带及源/目的连接参数。原生按下层模型真实接点偏移、上层兼容与朝向、当前仓储/研究站科技、放置条件及1个已有建筑物品预检。提交前要求匹配的`plannedStackConstruction`与`plannedModelIndex`。正常无人机完成待建体，原终态`stackConstructionReadback`证明整条结果链。逐类另读仓格/物品、液罐流体、研究站工作/矩阵点数以及分流器端口/过滤/优先级。只读目录本身不证明库存行为或实机验收。

新安装物流配送器2107时，同一显式选择器在旅程关闭后绑定无挂件的普通仓库顶层。原生Addon工具按13→0连接放置并正常扣除1个自有配送器，准备计划明确这些接点、`buildToolKind=addon`及`heightLimitKind=native_reach`。终态保留原仓层，在`stackConstructionReadback`中回读唯一新增挂件。后续加仓可选择该配送器，由原生抬升并保留其身份。

省略新可选字段的普通请求沿用原路径。远端高层叠放使用独立绑定的垂直无人机包络，支付实际返程/收尾能量并保留原横向范围。原动作、来源身份、原生就绪及有限物料/时间储备继续适用。

## 步行阻挡诊断与短路线预览

Move/Harvest失败可在原失败tick保留`movementDiagnostics`。合读位置、实际目标、切向剩余距离、径向误差、到达容差及候选对象种类/ID。`current_scene_proximity`是原生重叠查询观察，`native_pool_clearance_candidate`来自复制后的几何，两者均为候选。`arrival_radius_mismatch`提示端点高差/容差问题。保留原失败动作，使用新鲜有界恢复。

`prepare_move(previewWalkingRoute=true)`是无token的只读模式，要求静止、站在已观察地面的Walk，目标距角色16m以内。Native捕获复合角色碰撞体、有界完整Physics/Belt碰撞池切面和场景归属。MCP在Unity外计算有限可见图，再按同一几何哈希取得候选及最终地表采样。上限为64候选节点、16航点、48m路线与512附近碰撞体。`route_observed`要求完整几何、干地采样、有界坡度及保守扫掠净距。每段元数据包含对应到达容差的起点位置余量。结果是观察切面，执行须另行使用普通移动。

每段开始前重新读取真实接地闲置角色及相关几何，核对上一段实际终点是否落在声明余量内，需要时从实际位置重新预览。沿用原已审容差。partial、unavailable、search_exhausted分别保留其证据范围。场景后续变化时，普通移动仍由原停滞看门狗核销。

## Ascension结构与接收器观察

对当前owned本地恒星使用 `spherewright_get_dyson_state(sessionId, planetId, layerId=0)`，正层ID1..10可缩小结构范围。使用汇总值前先核对 `structureCoverageComplete`、`receiverCoverageComplete` 和 `coverageIssues`。覆盖不完整时汇总保持可空、完整设计hash为空，池扫描与返回拓扑均有明确上限。

节点贡献已交付 `structurePoints`，框架两端合计一次，壳层已交付 `cellPoints`各计一次。`orderedStructurePoints`记录在途订单。`designStateHash`绑定会话/恒星/所选范围及静态拓扑，施工进度与发电采样值随正常运行更新。

已建成射线接收器可通过工厂详情 `rayReceiver`或恒星接收器列表检查。最近实际电能取 `generatedEnergyPerTick`，按每秒60个tick换算瓦特。容量 `capacityEnergyPerTick`、光子产品、预热和透镜缓冲分别记账，光子模式电力发电量为0。持续验收须先声明游戏tick区间，并在全程保持接收器身份、电网成员及采样覆盖。

观察无令牌，`executable=false`、`commitAllowedNow=false`。原生结构写入通过各自新鲜准备的正常动作执行。原生依据见[观察研究](https://github.com/Arcueid77/Spherewright/blob/main/docs/research/game-api-dyson-state.zh-CN.md)。

## Ascension设计与建造

先通过 `spherewright_get_dyson_state`读取一个已有层，再将其 `designStateHash`绑定到可选的 `designPreview.expectedDesignStateHash`。提供1..64个有序步骤，各有唯一负数 `localId`和一个 `structure`。后续步骤通过负数引用前序拟建节点，正数ID选择已有节点。读取 `designPreview.geometryComplete`、`technologyAllowsNow`、`requiredNodeLatitudeDegrees`、`requiredCarrierRockets`、`requiredSolarSails`和 `issues`。完整几何提供新设计的准确需求，科技就绪值记录当前应力限制。成本预览使用独立原生几何，保持只读且无动作令牌。

执行前取得实际用料/科研额度并完成正常前置条件。每个后续对象均重新读取该层，再调用 `spherewright_prepare_configure_building`，指定 `mode=dyson-structure`、`entityId=0`、`recipeId=0`、`expectedFactoryStateHash=所选层designStateHash`及 `dysonStructure`。kind为 `node`、`frame`或 `shell`。节点使用已有半径上的准确层内位置。框架引用两个实际已有节点，可设 `euler=true`。壳面使用3..32个按闭环顺序排列的实际边界节点，连接框架须已存在。其余配置参数保持默认。`previewOnly=true`返回单项已检查成本且无令牌。

要求 `plannedDysonStructure.evidenceVersion=1`、`nativeChecksComplete=true`及准确请求/hash、原生操作、计划对象ID和成本。使用 `spherewright_commit_configure_building`提交原令牌一次，然后轮询原动作。要求 `dysonStructureReadback`的方案绑定、计划/返回ID一致，`exactNativeObjectVerified`、`existingStructurePreserved`、`inventoryPreserved`通过，新增结构/细胞容量准确。后续步骤使用该实际对象ID并逐项重新prepare。预览预测ID描述此前的分配器观察。已调用而结果不完整的动作保留原回执和隔离边界，按原动作核销。

设计创建时已交付进度为0。继续观察正常火箭/太阳帆制造、供料、发射及交付，再按预声明游戏tick区间验证接收电力。正常保存/冷恢复需保全设计并能继续普通运行。

有限外星原生无人机施工范围同时接受2208射线接收站，并核对准确发电组件/模型完成证明。设计配置沿原单tick即时旅程工作预算，建筑物品、科研、供料和返航储备继续计入声明场景额度。

新建太阳帆轨道时，先新鲜读取 `spherewright_get_dyson_state`，要求 `swarmOrbits` 非空、原生覆盖完整并取得其 `stateHash`。调用 `spherewright_prepare_configure_building`，指定 `mode=dyson-swarm-orbit`、`entityId=0`、`recipeId=0`，以该hash作为 `expectedFactoryStateHash`，并提供一个 `dysonSwarmOrbit`：`radius`、`inclinationDegrees`（0至180度）、`longitudeDegrees`（0含至360不含），可选 `previewOnly`。方案回显原生调整后的半径、旋转、向上向量、下一个普通轨道ID和当前太阳帆数量；预览无令牌。执行时核对准确的 `plannedDysonSwarmOrbit`，只提交一次并保留 `dysonSwarmOrbitReadback`：ID一致、调用边界、新空轨道准确、旧轨道数据/太阳帆数量及背包不变。调用后结果不完整时保留原unknown动作及隔离。此操作只新建一个轨道；编辑/删除轨道以及实际供料/发射均为独立事项，源码测试不代表实机验收。

## 手工制造完成证据

手工制造预检声明 `handcraftReadbackVersion=1`。原终态中的 `handcraftReadback` 将配方和请求执行次数绑定到保留的原生 `ForgeTask`。完成要求原任务离开队列、剩余执行次数为0且交付缓冲为空。取消任务保留未完成次数。`inventoryProductsObserved` 与普通 `itemDeltas` 分别记录背包读回。产物进入原生自动用途时，继续核对背包实物、自动科研缓存和科技进度。后续转移采用实际背包库存，旧版缺少该读回的记录保留原证据范围。

原生 `MechaForge.AddTaskIterate`可将新请求合入已有同配方队尾，`handcraftReadback.initialTaskExecutions`包含原排队余量及本次新增次数。完成须等待同一原任务的全部剩余执行次数和交付缓冲归零。

## 原生行星导航

普通仓储转移与手搓可在本地Drift或低速Fly、无移动指令时保留新鲜服务器观察。`moveStateBinding`披露原始两秒观察、0.05m位移和0.15m/s速度界。库存、手持物、燃料状态、存活、容量和会话继续绑定，提交时重新核对转移距离。未接受的过期拒绝后，可重新观察并准备新方案。

对已关闭旅程中的owned本地接地角色，或具有新鲜服务器有界观察且控制已释放的低速Drift/Fly角色，`spherewright_prepare_move(useNativeNavigation=true, arrivalTolerance=3..5)`选择游戏普通行星导航器。先重新读取角色hash，声明当前星球上接近当前径向高度或地表的目标。漂浮起点保留原始两秒观察、0.05m位移及0.15m/s速度界。原生阈值决定可用距离，须超过Fly阈值及20m，并保持在Sail阈值及500m以内。省略`nativeNavigationMaximumGameTicks`保留3600tick默认值，也可显式选择1800或3600。1800模式保留900tick落地储备并将导航工作最多限制为900tick，仍须证明完整1800tick能耗。核对`nativeSurfaceNavigation`及其哈希中的选定上限、完整能耗、储备、请求/会话绑定和当前阈值。不支持的值或混合参数会在Plugin准备前拒绝，不会自动降档。1800模式已有策略测试，尚无实机Native试跑证明。使用匹配Plugin/MCP及已解锁推进器。

只有在原路线的 `hasTask`、`navigating` 和 `useFly` 均为 false 时，才算导航已释放。读档后残留的 `useFly` 也会阻止确认。若原动作结果未知，先核对其最终状态和当前角色，勿自动重发。

完整观测的队列配方解锁及原生戴森节点纬度科研可保留正常矩阵缓冲，并将科研工作计入导航能源预算。纬度科研要求唯一原生函数26、有限且大于0至90度的增量，以及0完成物品奖励。已观测的空配方解锁数组属于完整元数据。准备拒绝保留具体工作或充能前提。启动无人机施工、手搓或修改科研设置前，等待原导航任务释放并终结。

远端旅程落地后，也可正常选择经完整核验的纯工厂配方科研或戴森节点纬度科研。拟形成的活动队列须具备已知原生效果且无完成物品奖励，机甲科研缓冲及背包均不得含队列所需输入；暂停队列在保持暂停时可保留缓冲点及奖励元数据。唯一新增允许的纬度效果为原生函数26。新鲜准备与提交重核这些事实及原返航能源、翘曲器和时间储备，远端空闲守卫随后持续复核。入队不代表研究等级完成或矩阵供给已证；其他效果或机甲科研仍由该远端路径拒绝。

原移动令牌提交一次，轮询同一动作直至原生Fly、地表投影抵达及任务释放。要求 `nativeSurfaceNavigationReadback.nativeFlyObserved`、`nativeArrivalObserved`及 `nativeNavigationReleased`通过，`finalSurfaceDistanceMetres`满足声明容差。`movementState`报告Walk、Drift或Fly，`groundedStopVerified`单独报告实际接地观察。抵达水面后，可用 `allowPassiveDrift=true`新鲜准备普通移动前往陆地，或准备符合条件的新导航目标。导航保留游戏正常物理及资源消耗，原unknown结果沿原动作隔离核销。源码与原生依据见[行星导航研究](https://github.com/Arcueid77/Spherewright/blob/e221b263496c6f786f1c42e7b71d38e4312f9b62/docs/research/game-api-native-surface-navigation.zh-CN.md)。
