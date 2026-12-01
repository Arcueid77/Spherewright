# 发行接口对照

[English](interface-freeze.md) · [简体中文](interface-freeze.zh-CN.md)

`scripts/compare-public-interface.ps1` 对照两份明确指定的 MCP 元数据读取及其各自的 `Spherewright.Contracts.dll`。最后合格的 0.7.x 与拟晋升的 1.0.0 均存在后可使用；对开发构建运行不代表发行验收。

每份元数据必须以方法名为键，包含完整的 `initialize`、`tools/list`、`resources/list` 和 `resources/read` 结果，并捕获所有已公布资源的内容。分页未完成、身份重复、缺少 schema、服务器版本不符或输入哈希变化均会拒绝。每份读取及 DLL 与实际合格包的对应关系须另行保留证据；对照本身不证明该来源。

提供四个输入的准确 SHA-256、预期服务器版本和完整小写源码提交。工具核验 DLL 的产品版本／源码印记，对照完整初始化响应、工具元数据及输入 schema、资源元数据与内容、响应外层元数据，以及公开 Contracts 类型、可空性、构造函数、方法、事件、泛型约束、自定义特性、常量和默认形态。工具逐份核对 `initialize.serverInfo.version`，并要求 `SpherewrightProduct.CurrentVersion` 与其产品版本三段值一致。比较时只归一化这两个已核验的版本值。产品常量的字段形态及其余协议、握手和错误码值均参与对照。采集到的工具、资源、契约或握手字段有变化时会报告差异。

```powershell
pwsh -File scripts/compare-public-interface.ps1 `
  -BaselineMetadataPath <baseline-metadata.json> -BaselineMetadataSha256 <sha256> `
  -BaselineContractsPath <baseline-contracts.dll> -BaselineContractsSha256 <sha256> `
  -ExpectedBaselineServerVersion <server-version> -ExpectedBaselineSourceSha <40-character-sha> `
  -CandidateMetadataPath <candidate-metadata.json> -CandidateMetadataSha256 <sha256> `
  -CandidateContractsPath <candidate-contracts.dll> -CandidateContractsSha256 <sha256> `
  -ExpectedCandidateServerVersion <server-version> -ExpectedCandidateSourceSha <40-character-sha> `
  -OutputPath <new-report.json>
```

报告只创建一次；发现差异或输入无效时命令以非零状态退出。工具会加载所给程序集并调用公开无参构造函数和属性 getter 以检查默认值，应使用可信发行构建。零差异只覆盖提供的元数据和 Contracts 表面，不证明行为等价、协议迁移、安装或游戏内结果；这些仍须独立的准确版本测试与证据。
