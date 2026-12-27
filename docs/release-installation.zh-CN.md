# 安装 Spherewright

[English](release-installation.md) · [简体中文](release-installation.zh-CN.md)

## 选择版本与包布局

v0.6.3 适用于 Windows x64、DSP `0.10.35.29151` 和 BepInEx `5.4.17.0`。从[发行页](https://github.com/Arcueid77/Spherewright/releases)选择手动包或 Thunderstore 布局包，核对相应的 SHA-256。参阅[更新说明](release-notes/v0.6.3.zh-CN.md)。

从[官方发行](https://github.com/Arcueid77/Spherewright/releases)或已审核本地包选择版本。包清单记录该构建的版本、源码提交与 payload hash，并应使用配套校验和记录。历史生产验收源码 `2a7a98d1932c404e3a7abc2c11233d9c0b8780d9` 及其原 ZIP hash 见[验收](validation/v0.4.0.zh-CN.md)。另行记录的 2026-10-17 包调用验收源码为 `e018b7f45c70f5fe029418cad987af794b5cb9bf`；这些历史包保留各自源码身份。

冻结生产验收使用 Windows x64、DSP `0.10.35.29145`、BepInEx `5.4.17.0`，一个和平、owned、非沙盒、1× 本机世界。引用的 e018 安装、调用及连续性检查使用同一本机环境及 DSP `0.10.35.29151`。运行兼容允许受支持的和平沙盒或资源倍率设置，不增加沙盒动作，但更广的 0.4 实机覆盖尚未建立。v0.3.3 结果保留原构建的历史范围。

引用的 e018 两种布局已通过官方事务路径实际安装，各自完整通过 64 MCP 工具调用，分别记录数据/预检成功及预期原生安全拒绝，矩阵 accepted/unknown 均为零。所有者明确确认的原主档迁移、正常保存及之后同版本恢复保留持久 Journal 和已完成历史。详见[固定实机报告及包 hash](https://github.com/Arcueid77/Spherewright-Lab/blob/00f4359eef704bc7cd5c148438c05e0d3121bda6/operations/package-callability-2026-10-17.md)及[原生验证](validation/native-29151-preflight.zh-CN.md)。证据只适用于引用的源码、包及源码/session 范围，本次不增加新的生产长窗。以后恢复过期的 29145 主档仍须准备披露精确 `29145→29151` 后再获明确确认；有效主模式证据 5/6 保持原范围。

2026-10-17 最终双包另对应源码 `b7c0002dbe2e8f5608c5ca140b0c6326a1818021`，不替换上述历史包身份。其手动与标准 Thunderstore 两种布局均已完成正常冷安装、`29151→29151` 默认 owned 主档恢复，且各自独立通过一轮完整 64 工具矩阵（23 数据成功 / 6 预检成功 / 35 预期原生拒绝，矩阵 accepted/unknown 为零）。两次恢复保留持久 Journal 和已完成历史，没有重做原世界迁移。对应源码安装、恢复及完整矩阵的最终独立结果审计全部通过。详见[固定对应源码报告](https://github.com/Arcueid77/Spherewright-Lab/blob/74a4ec3d91608467911460eaf0d317800e60309b/operations/formal-release-2026-10-17.md)。后续事实文档 SHA 不改变这些包的源码身份，也不重新打包。

**下载（2026-10-17）：**[GitHub v0.4.0](https://github.com/Arcueid77/Spherewright/releases/tag/v0.4.0) 已发布手动 ZIP、Thunderstore 布局 ZIP、校验和及生成清单。附注 tag `v0.4.0` 指向源码 `b7c0002dbe2e8f5608c5ca140b0c6326a1818021`。[Thunderstore 条目](https://thunderstore.io/c/dyson-sphere-program/p/Arcueid_77/Spherewright/)仍为 `0.3.3`，其 `0.4.0` 上传尚未完成；安装 0.4.0 请使用 GitHub 手动包。

两种布局提供相同游戏和 MCP 能力：

| 布局 | Plugin | MCP |
| --- | --- | --- |
| `Spherewright-<version>-win-x64.zip` | 手动安装到 `BepInEx/plugins/Spherewright` | 自包含程序，默认位于 `%LOCALAPPDATA%/Spherewright/mcp/<version>` |
| `Spherewright-<version>-thunderstore.zip` | 标准 Thunderstore 布局，标识为 `Arcueid_77-Spherewright` | 单文件程序，与 Plugin 一起安装 |

用户不需要源码或 .NET SDK。Plugin、MCP 与共享程序集必须来自同一构建。安装前退出 DSP 并停止相连 MCP 进程，禁止覆盖已加载 DLL。

## 从 0.6.2 升级

两种发布包的自包含 MCP 都内置 `System.Text.Json` 10.0.16。仅更新系统 .NET 运行时无法替换旧包内的依赖。

1. 正常保存并退出 DSP，停止旧 MCP。备份存档目录、BepInEx 配置、受保护的运行目录和日志。不要把凭据放进安装包。
2. 手动安装请完整解压 `Spherewright-0.6.3-win-x64.zip`，对原游戏目录运行包内的 `install.ps1`，把 Agent 指向安装结果中的新 MCP 路径。使用模组管理器时，在原配置中一起更新 Plugin 和 MCP，避免重复加载。
3. 启动游戏，确认 BepInEx 加载 Spherewright 0.6.3，MCP 初始化返回 `0.6.3.0`，再调用 `spherewright_get_status` 核对连接和游戏版本。原有配置、存档和 MCP 调用无需改写。升级插件不会自动迁移游戏存档。

## 手动包

另行安装 BepInEx 5。完整解压包并保留到验证成功。在解压目录运行：

```powershell
./install.ps1
```

安装器核验 `manifest.json`，通过 `-DspDir`、`SPHEREWRIGHT_DSP_DIR` 或 Steam 定位 DSP，并以 JSON 返回准确 Plugin 目录和 MCP 程序。多安装或非标准位置应显式指定：

```powershell
$dspDir = Read-Host 'Exact DSP installation directory'
./install.ps1 -DspDir $dspDir
```

重装同版本 MCP 需要 `-Force`，但不会绕过完整性、进程、目标目录或 pending 恢复检查。安装器不会启动 DSP、启用写入、安装 BepInEx 或修改存档。

将返回的 `Spherewright.Mcp.exe` 注册为 Agent 应用的本地 stdio MCP 服务。命令行不得传入运行时描述文件、认证 token 或存档身份。阅读包内 `AGENT-PLAYBOOK.md` 或 MCP 资源 `spherewright://agent/playbooks/opening-movement-v1`。从当前维护源码生成的新包也包含中文伴页；冻结候选保留原内容。

## Thunderstore 布局

使用标准 Thunderstore 布局，Plugin 与配套单文件 MCP 一同安装。引用的本机标准布局检查不证明独立 Mod Manager/r2modman profile；应核对选定 profile 的实际组件和 MCP 路径。

通过管理器安装选定版本及其声明的 `xiaoye97-BepInEx-5.4.17` 依赖。在该 profile 中找到：

```text
BepInEx/plugins/Arcueid_77-Spherewright/Spherewright.Mcp.exe
```

将其注册为本地 stdio MCP。管理器更新必须同时保持 Plugin/MCP 配套。另一 profile 或计算机需要单独验证。

## 手动批准新版 DSP 试跑

此功能需要包含 `ApprovedTrialGameVersion` 配置项的构建，请搭配同一构建的 Plugin 和 MCP。新版可能崩溃、丢失进度或改变存档格式。**请使用独立游戏目录和存档目录，只用新档或副本。** 单独切换模组管理器配置仍可能共用 DSP 存档、自动存档和 LastExit。

1. 启动隔离的 DSP 并连接 Agent。对于尚未验证的新版，Agent 会从 `spherewright_get_status` 取得完整版本和风险，主动询问是否仅试跑这个版本。拒绝或不回答都会继续拦截。
2. 想继续就明确回复，例如“同意试跑刚才显示的这个版本”。Agent 调用 `spherewright_decide_game_version_trial`，收到 `gameVersionStatus=trial` 后即可继续，无需重启。只允许当前精确版本，更新后需要重新同意。
3. 随时对 Agent 说“撤销这个版本的试跑批准”。撤销立即阻止后续游戏请求，不会自动保存或退出当前世界。
4. 批准记录保存在当前配置目录的 `BepInEx/config/dev.spherewright.bridge.cfg` 的 `[Safety] ApprovedTrialGameVersion`。也可关闭 DSP 后手动填写状态中显示的完整版本号，或清空撤销，重启后生效。不支持通配符。已支持版本照常运行，未识别和未验证的旧版仍被拦截。

批准后兼容性仍未验证。`AllowWrites` 和 `AllowUserSaveImport` 保持原值。

批准试跑不授权一般的跨版本迁移。唯一已研究的试跑迁移是精确过期主档 `0.10.35.29151→0.10.35.29659`；它还需要单独的 fresh `reauthorize_expired_primary` prepare，以及之后对披露 digest 的明确确认。不得从 Native 试跑提示推断此确认。依赖接口不兼容或存档格式无法识别时，相关操作仍可能被拦截。试跑时先由游戏写入新文件。替换已核验的自有主存档或返回主菜单前，会将已核验的原主存档或 LastExit 保留为同目录下唯一的 `.trial-*.bak` 备份。校验失败的临时文件可能保留为 `.unverified`。请给这些副本留足磁盘空间。DSP 自行触发的自动保存和玩家手动退出仍由游戏控制。详见[精确版本对研究](research/game-api-version-0.10.35.29659.zh-CN.md)。

## 开始会话

Spherewright 默认仅观察。仅在确实准备授权结构化动作时设置 `Safety.AllowWrites=true`，然后正常重启 DSP 使配置生效。

**新档：**让 DSP 停在空闲主菜单，要求 Agent 准备正常新建流程。它会创建和平、非沙盒、1× 的 `Spherewright_New_*` 世界。首次移动前阅读指南，accepted 动作轮询到原终态，只使用有界 fresh 恢复。旧 `Spherewright_M0_*` 名称本身不构成所有权。

**导入玩家已载入存档：**另行启用 `Safety.AllowUserSaveImport=true`，重启 DSP，并手动载入目标受支持和平存档。先 prepare 导入，阅读无副作用披露，再在后续对话中明确确认。之后 commit 才可通过正常保存 API 创建并 Header 核验独立 `Spherewright_Imported_*` 副本，原档不变。不补造此前历史，owned 副本的 Journal 从导入开始。玩家手动游玩后，Agent 后续写入需 fresh 观察及新 prepare。

**恢复 owned 主档：**DSP 停在空闲菜单，只使用该精确受保护票据、嵌入身份及 durable Journal。默认同版本恢复。已披露版本迁移或过期恢复各需后续明确确认，文件名前缀不授予所有权。重新授权在原生加载前持久消费票据；正常 Journal 绑定的默认恢复在原生接管并确认 Journal 连续性后消费。失败或中断的 accepted 操作应调查并核销原 action，禁止换键重放。

备份时将受保护 Journal 与票据副本一起保留。Journal 缺失、截断、重建或边界不一致会拒绝恢复或让恢复后的操作保持受限，不会静默建立新时间线。准确原生门见 Agent 指南。

## 核验与恢复

- 包被修改、不完整或存在活动 `DSPGAME` 进程时拒绝安装。
- 若安装留下 `needs_recovery` 或 pending marker，保留两侧操作目录、记录和备份。按[安装恢复](installation-recovery.zh-CN.md)进行只读预览及证据绑定的明确还原，不得删除 marker 或移动证据绕过拒绝。
- 安装事务崩溃恢复、另一台计算机、广泛第三方 Mod、黑雾战斗及多人/Nebula 尚未验证。启动门不能阻止旧 Plugin 已经驻留内存。
- 报告准确 Spherewright/DSP/BepInEx 版本、结构化错误及脱敏证据，不发布 Save、存档名、token、运行时描述文件或私有路径。

另见[发行说明](release-notes/v0.4.0.zh-CN.md)、[验收](validation/v0.4.0.zh-CN.md)与 [Lab 证据](sample-validation.zh-CN.md)。历史安装恢复记录只对其声明构建有效，不是重放命令。
