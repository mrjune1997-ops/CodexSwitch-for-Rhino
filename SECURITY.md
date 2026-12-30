# 安全策略（Security Policy）

## 支持的版本

| 版本 | 是否接收安全修复 |
| --- | --- |
| 0.7.x | ✅ |
| < 0.7 | ❌ |

## 报告漏洞

**请不要通过公开 Issue 报告安全漏洞。**

请使用 GitHub 的私密漏洞报告：本仓库 **Security → Advisories → Report a vulnerability**（<https://github.com/mrjune1997-ops/CodexSwitch-for-Rhino/security/advisories/new>）。

报告中请包含：

- 受影响的版本与组件（插件 / 中继）；
- 复现步骤或概念验证（PoC）；
- 可能的影响；
- 你希望的致谢方式（可选）。

维护者会尽快确认，并在修复发布后再公开细节。请先给维护者合理的修复时间，再公开披露。

## 敏感信息处理

以下内容**绝对不要**贴进 Issue、PR、Advisory 公开部分、聊天群或截图：

- API Key / Token（含 `experimental_bearer_token` 的值）；
- 中转站域名 / Base URL 与账号信息；
- `%APPDATA%\CodexSwitch\profiles.json`、`active.json`；
- `%APPDATA%\RhinoAI\Codex\config.toml` 及其 `.bak-*` 备份（如曾写入过 provider 段，里面含明文 token）。

需要给对方看配置时，请只贴字段名或脱敏后的片段。

## 安全设计说明（透明披露）

1. **Key 的静态存储**：`profiles.json` 里的 Key 使用 Windows DPAPI（CurrentUser 范围）加密，Base64 后保存；换用户或换电脑无法解密。
2. **Key 的运行期暴露面**：切换生效时，`CodexRelay` 会把解密后的 Key 作为命令行参数
   `-c model_providers.custom.experimental_bearer_token="..."` 传给子进程 `codex-real.exe`。
   本机同一用户下的其他进程可以读取该命令行。这是当前版本为兼容 Codex 配置体系所做的取舍。
3. **对 Codex 安装目录的修改**：首次「切换」会把 `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe` 改名为 `codex-real.exe`，并将 `CodexRelay.exe` 复制为 `codex.exe`。该改动影响本机所有调用 Codex 的入口，而不仅是 Rhino AI 面板。
4. **切回官方**：仅把 `active.json` 的 `enabled` 置为 `false`，中继透传，不还原 `codex.exe`。如需彻底还原请参考 `docs/install.md`。
5. **历史配置写入代码**：`src/CodexSwitch/Core.cs` 中的 `ConfigWriter` 仍保留「把 provider 段写入 `%APPDATA%\RhinoAI\Codex\config.toml`（含明文 token 与 `.bak-*` 备份）」的实现；v0.7.1 的界面路径不再调用 `ApplyProvider` / `ApplyOfficial`（只用了 `NormalizeBaseUrl`），但源码仍在。后续版本计划清理或改为 `env_key` 方案。

## 加固建议（给使用者）

- 不要使用包含生产 / 主账号额度的 Key 做测试；测试时新建一个低额度或一次性 Key。
- 不在共享电脑或多人共用同一 Windows 账户的环境使用。
- 若怀疑 Key 泄露：立即在中转服务商后台吊销并重新生成，然后在本插件里更新档案。
- 定期检查 `%APPDATA%\CodexSwitch\` 与 `%APPDATA%\RhinoAI\Codex\` 的访问权限。
