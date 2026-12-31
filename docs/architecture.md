# 架构与数据流（Architecture）

## 组件

| 组件 | 源码 | 产物 | 说明 |
| --- | --- | --- | --- |
| Rhino 插件 | `src/CodexSwitch/` | `CodexSwitch.rhp` | 提供 `CodexSwitch` 命令；Eto 面板窗口（`SwitchForm`）与 Liquid Glass 控件（`GlassControls.cs`）；档案 / 加密 / 路径 / 垫片安装（`Core.cs`） |
| 中继包装器 | `src/CodexRelay/` | `CodexRelay.exe` | .NET 8 控制台程序；顶替 `codex.exe`，按 `active.json` 启动本地协议代理、给真 Codex 注入 `-c` 参数并转发 stdio |
| 本地协议代理 | `src/CodexRelay/Proxy.cs` | 编译进 `CodexRelay.exe` | `ChatProxy`：监听 `127.0.0.1` 随机端口；协议 `chat` 时做 Responses ↔ Chat Completions 转换，协议 `responses` 时带官方客户端标识头透传 |

`src/CodexSwitch/Core.cs` 内的类型：

- `ProviderProfile`：名称 / Base URL / 模型 / `KeyProtected`（DPAPI 加密后的 Base64）/ `Protocol`（`auto` | `responses` | `chat`）
- `Paths`：`%APPDATA%\RhinoAI\Codex`（隔离 CODEX_HOME）、`%APPDATA%\CodexSwitch`（档案目录）
- `ProfileStore`：`profiles.json` 读写
- `KeyVault`：Windows DPAPI `CryptProtectData` / `CryptUnprotectData`（CurrentUser）
- `ConfigWriter`：历史方案——改写隔离 `config.toml` 的受管段落（v0.8.8 界面路径只使用其 `NormalizeBaseUrl`，未调用 `ApplyProvider` / `ApplyOfficial`）
- `RelayWriter`：部署 `CodexRelay.*`、安装 / 更新垫片（`InstallShim`）、选择真 Codex（`FindRealCodex`）、写 `active.json`、读取当前状态

## 数据流

```
┌──────────────────────────────┐
│  Rhino 9 AI 面板（Codex 代理）│
└──────────────┬───────────────┘
               │ 启动 codex.exe
               ▼
%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe
  = CodexRelay.exe（包装器，由 CodexSwitch 安装）
               │
               │ 读取 %APPDATA%\CodexSwitch\active.json
               │  · enabled=true : 解密 keyProtected，启动本地 ChatProxy
               │      base_url = http://127.0.0.1:<随机端口>/v1
               │      translate = (protocol == "chat")
               │      追加 -c：model / model_provider="custom" /
               │        wire_api="responses" / requires_openai_auth=false /
               │        supports_websockets=false / experimental_bearer_token=...
               │  · enabled=false: 不启动代理、不追加参数（官方 ChatGPT 透传）
               ▼
codex-real.exe（或 npm 安装的 codex.exe）
               │
               │ Responses 请求
               ▼
   ChatProxy（127.0.0.1:<端口>）
     ├─ protocol=chat     → 翻译为 /chat/completions，流式/工具调用转回 Responses 事件
     └─ protocol=responses → 带 Originator / User-Agent 标识头透传到上游 /responses
               │
               ▼
        你的中转 API（Base URL）

同时：stdin / stdout / stderr 三路异步转发，等待退出并透传 ExitCode
```

## 协议探测（插件侧）

`SwitchForm.ProbeProtocolAsync()`：

1. 用 `Authorization: Bearer <key>` 及官方客户端标识头（`User-Agent: codex_cli_rs/...`、`Originator: codex_cli_rs`）向 `BaseUrl + /responses` 发最小请求（`"input":"Reply with OK only."`）；
2. 不成功再向 `BaseUrl + /chat/completions` 发最小请求（`max_tokens: 16`）；
3. 返回 `chat_completions_disabled` → 判为 `responses`；返回 `client_not_allowed` → 按界面当前所选协议（Chat / 否则 Responses）；两次都失败 → 状态栏显示脱敏后的错误片段并中止；
4. 「测试连接」与「切换到此供应商」都会重新探测并写回协议（同一供应商不同模型可能需要不同协议）。

## 切换流程（插件侧）

1. `SwitchForm.SwitchToSelectedAsync()`：
   - 校验字段；探测并写回协议；`KeyVault.Protect(key)` 后写入 `profiles.json`；
   - `RelayWriter.ApplyProvider(profile)`：
     - `InstallShim()` → `DeployRelay()` 把包目录旁的 `CodexRelay.*` 复制到 `%APPDATA%\CodexSwitch\`（若中继正在运行导致文件占用，保留现有文件，下次重启生效）；在 `%LOCALAPPDATA%\OpenAI\Codex\bin\*\` 中找到 `codex.exe`（> 10 MB）改名为 `codex-real.exe`，再把 `CodexRelay.exe` 复制为 `codex.exe`；
     - `FindRealCodex()` 优先返回 npm 安装的 Codex（`%APPDATA%\npm\node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\...\codex.exe`），否则返回 `codex-real.exe` 或大于 10 MB 的 `codex.exe`；
     - 写 `active.json`（`enabled=true`、`name`、`baseUrl`、`model`、`keyProtected`、`protocol=chat|responses`、`codexPath`）。
2. `SwitchForm.SwitchToOfficial()`：`RelayWriter.ApplyOfficial()` 写 `enabled=false` 与 `codexPath`，不删除垫片。
3. `RefreshCurrent()`：读取 `active.json` 回显当前状态（**会显示 `model=` 与 `base_url=`，截图前请打码**）。

## 文件路径

| 路径 | 写入方 | 内容 |
| --- | --- | --- |
| `%APPDATA%\CodexSwitch\profiles.json` | `ProfileStore` | 供应商档案数组，Key 为 DPAPI 密文（`KeyProtected`），含 `Protocol` |
| `%APPDATA%\CodexSwitch\active.json` | `RelayWriter` | `enabled` / `name` / `baseUrl` / `model` / `keyProtected` / `protocol` / `codexPath` |
| `%APPDATA%\CodexSwitch\CodexRelay.exe`（及可选 `.dll` / `.deps.json` / `.runtimeconfig.json`） | `RelayWriter.DeployRelay` | 从插件包目录复制；单文件发布时只有 `.exe` |
| `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex-real.exe` | `RelayWriter.InstallShim` | 原版 Codex（只改名一次） |
| `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe` | `RelayWriter.InstallShim` | `CodexRelay.exe` 的副本 |
| `%APPDATA%\RhinoAI\Codex\` | Rhino AI 面板 | 隔离 `CODEX_HOME`；「打开配置目录」打开此处 |

## 源码索引

- 入口命令与插件：`src/CodexSwitch/Plugin.cs`（`CodexSwitchCommand` → `SwitchForm.ShowSingleton()`）
- 界面：`src/CodexSwitch/SwitchForm.cs`（保存 / 删除 / 切换 / 切回官方 / 拉取模型 `/models` / 协议探测 `ProbeProtocolAsync`）
- 样式：`src/CodexSwitch/GlassControls.cs`
- 核心：`src/CodexSwitch/Core.cs`
- 中继：`src/CodexRelay/Program.cs`（`FindCodex()` 优先 `codex-real.exe`，并排除自身路径、要求 `codex.exe` > 10 MB 以免自递归）
- 代理：`src/CodexRelay/Proxy.cs`（`ChatProxy`：`Handle` 路由 `/responses` 与 `/models`；`TranslateRequest` / `BuildResponse` / 流式转换；仅监听 `IPAddress.Loopback`）

## 设计取舍与已知限制

- **为什么不直接写 `config.toml`**：Rhino AI 面板每次启动 Codex 都会把隔离 `config.toml` 重写成默认（`sandbox_mode`、`[features]`、`[mcp_servers.rhino]`），直接写 provider 会被覆盖；因此改为进程级 `-c` 注入。
- **为什么总走本地代理**：Codex 只会说 Responses 协议；让包装器始终指向本地环回端口，可以在 `chat` 协议下翻译，在 `responses` 协议下统一补充官方客户端标识头（部分中转只放行最新官方客户端）。
- **命令行可见性**：`-c ...experimental_bearer_token=...` 会出现在子进程命令行中，本机同用户进程可读（见 [SECURITY.md](../SECURITY.md)）。
- **本地代理暴露面**：代理仅监听 `127.0.0.1` 随机端口，随 Codex 进程生命周期存在；不校验调用方身份，同机进程访问该端口可借用当前上游凭据（见 [SECURITY.md](../SECURITY.md)）。
- **代理实现边界**：`Proxy.cs` 是手写的极简 HTTP/1.1 + SSE 转发，只支持 `POST /responses` 与 `GET /models`，不支持 WebSocket（已注入 `supports_websockets=false`）；`reasoning` 等无对应字段的条目会被丢弃；`429/502/503` 会重试 3 次。
- **Codex 更新**：更新可能替换 `codex.exe` 使垫片失效；重新点一次「切换到此供应商」重建。若本机装有 npm 版 Codex，`active.json` 的 `codexPath` 会指向它。
- **无自动还原**：切回官方 / 卸载插件都不会把 `codex-real.exe` 改回 `codex.exe`，需手动还原（见 [install.md](install.md#卸载与还原)）。
- **历史代码**：`ConfigWriter` 的 config 写入路径与 `.bak-*` 备份逻辑仍在 `Core.cs`，但 v0.8.8 未调用；后续可清理。
- **测试**：仓库暂无自动化测试；中继依赖 Windows DPAPI 与真实 Codex 目录，验证以手工为主。
