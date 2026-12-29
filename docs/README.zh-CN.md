# 文档索引

[English](README.md) · [简体中文](README.zh-CN.md)

维护指南提供等价英文和简体中文版本，可通过页首语言链接切换。短兼容跳转页及商店模板在同一文件中包含完整双语。原始英文 MIT 许可具有权威性，[中文译文](../LICENSE.zh-CN.md)仅便于理解。

## 从这里开始

| 主题 | English | 简体中文 |
| --- | --- | --- |
| 产品概览 | [README](../README.md) | [说明](../README.zh-CN.md) |
| 当前产品与候选状态 | [Status](project-status.md) | [状态](project-status.zh-CN.md) |
| 安装与首次连接检查 | [Install](release-installation.md) · [Codex read-only check](release-installation.md#connect-codex-and-verify-read-only-access) | [安装](release-installation.zh-CN.md) · [Codex 只读检查](release-installation.zh-CN.md#连接-codex-并检查只读访问) |
| 手动安装中断 | [Recovery](installation-recovery.md) | [恢复](installation-recovery.zh-CN.md) |
| Agent 操作 | [Playbook](agent-playbook.md) | [指南](agent-playbook.zh-CN.md) |
| 协议与工具边界 | [Protocol](protocol.md) | [协议](protocol.zh-CN.md) |
| 发行接口对照 | [Interface freeze](interface-freeze.md) | [接口冻结](interface-freeze.zh-CN.md) |
| 架构 | [Architecture](architecture.md) | [架构](architecture.zh-CN.md) |
| 安全 | [Safety model](safety-model.md) | [安全模型](safety-model.zh-CN.md) |
| 贡献 | [Policy](../CONTRIBUTING.md) | [贡献政策](../CONTRIBUTING.zh-CN.md) |
| Agent 贡献者 | [Rules](../AGENTS.md) | [协作规则](../AGENTS.zh-CN.md) |
| 已批准的版本方向 | [Roadmap](../ROADMAP.md) | [路线图](../ROADMAP.zh-CN.md) |
| 变更 | [Changelog](../CHANGELOG.md) | [变更记录](../CHANGELOG.zh-CN.md) |

## 发行证据及边界

- [0.6 发行说明](release-notes/v0.6.0.md) / [中文](release-notes/v0.6.0.zh-CN.md)记录 Ascension 功能、包体兼容要求与实机范围。
- [0.6.3 更新说明](release-notes/v0.6.3.zh-CN.md) / [English](release-notes/v0.6.3.md)：维护更新、过期主档试跑迁移、已完成历史保留、Native 导航及 MCP 安全更新。
- [0.5.1 Wind Recovery](https://github.com/Arcueid77/Spherewright/blob/v0.5.1/docs/release-notes/v0.5.1.md) / [中文](https://github.com/Arcueid77/Spherewright/blob/v0.5.1/docs/release-notes/v0.5.1.zh-CN.md)记录 0.5 维护线上的电网影响预览、单座风机拆除及独立重建。
- [0.5发行说明](release-notes/v0.5.0.md) / [中文](release-notes/v0.5.0.zh-CN.md)汇总Voyager、发射、叠放和包来源。
- [0.4 验收](validation/v0.4.0.md) / [中文](validation/v0.4.0.zh-CN.md)：冻结生产验收源码、hash、本机证据与未验证分支。
- [0.4 发行说明](release-notes/v0.4.0.md) / [中文](release-notes/v0.4.0.zh-CN.md)：已正式发布版本、最终双包/安装证据及支持限制。
- [Lab 场景与证据](sample-validation.md) / [中文](sample-validation.zh-CN.md)：固定证据快照、当前 Lab 入口、只读产品锁与复现。
- [暂缓远程验收](remote-validation.md) / [中文](remote-validation.zh-CN.md)：后续设计，不代表已部署远程能力。
- [文档维护](documentation-audit.md) / [中文](documentation-audit.zh-CN.md)：2026-10-16 的定期审查及其核验边界。
- [商店包模板](../packaging/thunderstore/README.md)及[历史包说明](../packaging/thunderstore/changelog/0.3.3.md)为页内双语。

最新正式版本为 [v0.6.2](https://github.com/Arcueid77/Spherewright/releases/tag/v0.6.2)，打包源码 `f342fb87011e8db2134424ac5cf97d1f1477285c`。[发行说明](https://github.com/Arcueid77/Spherewright/blob/v0.6.2/docs/release-notes/v0.6.2.zh-CN.md) · [校验和](https://github.com/Arcueid77/Spherewright/releases/download/v0.6.2/SHA256SUMS.txt)

## 原生研究

| 主题 | English | 简体中文 |
| --- | --- | --- |
| 戴森节点、壳面与接收功率 | [Research](research/game-api-dyson-state.md) | [中文](research/game-api-dyson-state.zh-CN.md) |
| 首张太阳帆 | [Research](research/game-api-first-sail.md) | [中文](research/game-api-first-sail.zh-CN.md) |
| 首枚运载火箭 | [Research](research/game-api-first-rocket.md) | [中文](research/game-api-first-rocket.zh-CN.md) |
| 星球导航与抵岸 | [Research](research/game-api-native-surface-navigation.md) | [中文](research/game-api-native-surface-navigation.zh-CN.md) |
| 科研暂停与恢复 | [Research](research/game-api-research-pause.md) | [中文](research/game-api-research-pause.zh-CN.md) |
| 地表恢复流程 | [Research](research/native-surface-recovery-lifecycle.md) | [中文](research/native-surface-recovery-lifecycle.zh-CN.md) |
| DSP 29151 → 29659 过期主档迁移 | [Research](research/game-api-version-0.10.35.29659.md) | [中文](research/game-api-version-0.10.35.29659.zh-CN.md) |

- [29151 兼容预检](validation/native-29151-preflight.md) / [中文](validation/native-29151-preflight.zh-CN.md)：精确过期主存档方向、完成历史保留、离线证据及待完成实机检查。

[环境](research/environment.zh-CN.md)、[M0 历史基线](research/game-api-m0.zh-CN.md)、[Overseer](research/game-api-overseer.zh-CN.md)、[Foundry](research/game-api-foundry.zh-CN.md)、[29057/29088 历史](research/game-api-version-0.10.35.zh-CN.md)、[29104 历史](research/game-api-version-0.10.35.29104.zh-CN.md)、[29145 兼容](research/game-api-version-0.10.35.29145.zh-CN.md)、[29151→29659 迁移](research/game-api-version-0.10.35.29659.zh-CN.md)及[安装启动门](research/installation-startup-guard.zh-CN.md)均有完整双语。研究注明适用版本及直接符号；历史发现不验收当前运行时。

## 兼容路径

258 个短运行跳转页，包括[当前状态](current-status.md)、[证据索引](evidence/README.md)、[交付条款](v0.4-delivery.md)及[路线图历史](../ROADMAP-HISTORY-2026-09-24.md)，保留固定 Lab 链接。它们属于兼容或历史入口，不是当前执行指令。不要把完整历史账本当作工作计划加载。

在产品根目录运行 `pwsh -File scripts/verify-documentation.ps1`，检查全部 Markdown、语言导航、关键 hash/native 版本、相对链接/锚点及明显私有路径或凭据模式。CI 执行同样检查。翻译语义等价以及代码/证据解释还需要审阅。
