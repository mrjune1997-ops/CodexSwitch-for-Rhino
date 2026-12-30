# 架构与数据流（Architecture）

## 组件

| 组件 | 源码 | 产物 | 说明 |
| --- | --- | --- | --- |
| Rhino 插件 | `src/CodexSwitch/` | `CodexSwitch.rhp` | 提供 `CodexSwitch` 命令；Eto 面板窗口（`SwitchForm`）与 Liquid Glass 控件（`GlassControls.cs`）；档案 / 加密 / 路径 / 垫片安装（`Core.cs`） |
| 中继包装器 | `src/CodexRelay/` | `CodexRelay.exe` | .NET 8 控制台程序；顶替 `codex.exe`，按 `active.json` 给真 Codex 注入 `-c` 参数并转发 stdio |

`src/CodexSwitch/Core.cs` 内的类型：

- `ProviderProfile`：名称 / Base URL / 模型 / `KeyProtected`（DPAPI 加密后的 Base64）
- `Paths`：`%APPDATA%\RhinoAI\Codex`（隔离 CODEX_HOME）、`%APPDATA%\CodexSwitch`（档案目录）
- `ProfileStore`：`profiles.json` 读写
- `KeyVault`：Windows DPAPI `CryptProtectData` / `CryptUnprotectData`（CurrentUser）
- `ConfigWriter`：历史方案——改写隔离 `config.toml` 的受管段落（v0.7.1 界面路径只使用其 `NormalizeBaseUrl`，未调用 `ApplyProvider` / `ApplyOfficial`）
- `RelayWriter`：部署 `CodexRelay.exe`、安装 / 更新垫片（`InstallShim`）、写 `active.json`、读取当前状态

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
               │  · enabled=true : 解密 keyProtected，追加
               │      -c model=... -c model_provider="custom"
               │      -c model_providers.custom.base_url=...
               │      -c model_providers.custom.wire_api="responses"
               │      -c model_providers.custom.requires_openai_auth=false
               │      -c model_providers.custom.experimental_bearer_token=...
               │  · enabled=false: 不追加任何参数（官方 ChatGPT 透传）
               ▼
codex-real.exe（原版 Codex）
               │
               │ stdin / stdout / stderr 三路异步转发，等待退出并透传 ExitCode
               ▼
          回到父进程
```

## 切换流程（插件侧）

1. `SwitchForm.SwitchToSelected()`：
   - 校验字段；`KeyVault.Protect(key)` 后写入 `profiles.json`；
   - `RelayWriter.ApplyProvider(profile)`：
     - `InstallShim()` → `DeployRelay()` 把包目录旁的 `CodexRelay.*` 复制到 `%APPDATA%\CodexSwitch\`；在 `%LOCALAPPDATA%\OpenAI\Codex\bin\*\` 中找到 `codex.exe`（> 10 MB）改名为 `codex-real.exe`，再把 `CodexRelay.exe` 复制为 `codex.exe`；
     - 写 `active.json`（`enabled=true`、`name`、`baseUrl`、`model`、`keyProtected`、`codexPath=codex-real.exe`）。
2. `SwitchForm.SwitchToOfficial()`：`RelayWriter.ApplyOfficial()` 写 `enabled=false` 与 `codexPath`，不删除垫片。
3. `RefreshCurrent()`：读取 `active.json` 回显当前状态（**会显示 `model=` 与 `base_url=`，截图前请打码**）。

## 文件路径

| 路径 | 写入方 | 内容 |
| --- | --- | --- |
| `%APPDATA%\CodexSwitch\profiles.json` | `ProfileStore` | 供应商档案数组，Key 为 DPAPI 密文（`KeyProtected`） |
| `%APPDATA%\CodexSwitch\active.json` | `RelayWriter` | `enabled` / `name` / `baseUrl` / `model` / `keyProtected` / `codexPath` |
| `%APPDATA%\CodexSwitch\CodexRelay.exe`（及可选 `.dll` / `.deps.json` / `.runtimeconfig.json`） | `RelayWriter.DeployRelay` | 从插件包目录复制；单文件发布时只有 `.exe` |
| `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex-real.exe` | `RelayWriter.InstallShim` | 原版 Codex（只改名一次） |
| `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe` | `RelayWriter.InstallShim` | `CodexRelay.exe` 的副本 |
| `%APPDATA%\RhinoAI\Codex\` | Rhino AI 面板 | 隔离 `CODEX_HOME`；「打开配置目录」打开此处 |

## 源码索引

- 入口命令与插件：`src/CodexSwitch/Plugin.cs`（`CodexSwitchCommand` → `SwitchForm.ShowSingleton()`）
- 界面：`src/CodexSwitch/SwitchForm.cs`（保存 / 删除 / 切换 / 切回官方 / 拉取模型 `/models` / 测试连接 `/responses`）
- 样式：`src/CodexSwitch/GlassControls.cs`
- 核心：`src/CodexSwitch/Core.cs`
- 中继：`src/CodexRelay/Program.cs`（`FindCodex()` 优先 `codex-real.exe`，并排除自身路径、要求 `codex.exe` > 10 MB 以免自递归）

## 设计取舍与已知限制

- **为什么不直接写 `config.toml`**：Rhino AI 面板每次启动 Codex 都会把隔离 `config.toml` 重写成默认（`sandbox_mode`、`[features]`、`[mcp_servers.rhino]`），直接写 provider 会被覆盖；因此改为进程级 `-c` 注入。
- **命令行可见性**：`-c ...experimental_bearer_token=...` 会出现在子进程命令行中，本机同用户进程可读（见 [SECURITY.md](../SECURITY.md)）。
- **Codex 更新**：更新可能替换 `codex.exe` 使垫片失效；重新点一次「切换到此供应商」重建。
- **无自动还原**：切回官方 / 卸载插件都不会把 `codex-real.exe` 改回 `codex.exe`，需手动还原（见 [install.md](install.md#卸载与还原)）。
- **历史代码**：`ConfigWriter` 的 config 写入路径与 `.bak-*` 备份逻辑仍在 `Core.cs`，但 v0.7.1 未调用；后续可清理。
- **测试**：仓库暂无自动化测试；中继依赖 Windows DPAPI 与真实 Codex 目录，验证以手工为主。
