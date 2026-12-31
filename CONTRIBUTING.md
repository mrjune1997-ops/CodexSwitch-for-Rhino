# 贡献指南（Contributing）

感谢你愿意改进 CodexSwitch for Rhino！为了让协作高效、可追溯，请按下面的规范提交 Issue 和 Pull Request。

## 1. 行为准则

- 友善、对事不对人；尊重不同的使用场景与技术选择。
- 不提交、不索取他人在 Issue 中误贴的密钥；发现他人泄露 Key 时提醒对方尽快吊销。
- 本项目不接受任何绕过授权、共享账号或分发 Key 的用途。

## 2. 报告问题（Issue）

1. 先搜索已有 Issue（含已关闭的），避免重复。
2. 选择模板提交（`.github/ISSUE_TEMPLATE/`）：
   - 缺陷：`bug_report.yml`
   - 功能建议：`feature_request.yml`
   - 安全漏洞：**不要开公开 Issue**，按 [SECURITY.md](SECURITY.md) 私密报告。
3. 必填内容：CodexSwitch 版本、Rhino 版本、Windows 版本、Codex 应用版本、复现步骤、期望行为、实际行为（报错原文）。

### 脱敏红线（强制）

以下内容**任何情况下都不得**出现在 Issue、PR、评论、截图、录屏或日志附件中：

| 禁止内容 | 举例 |
| --- | --- |
| API Key / Token | `sk-...`、任何 `experimental_bearer_token` 值 |
| 中转站域名 / Base URL | 任何真实供应商地址、账号名 |
| 本机档案原文 | `profiles.json`、`active.json` 全文或 `keyProtected` 字段 |
| 含敏感信息的截图 | 列表里的供应商行、窗口底部状态栏（`RefreshCurrent` / `SetStatus` 会回显 `model=` 与 `base_url=`，请先打码） |

可以提供的安全替代物：

- 用 `https://your-relay.example/v1` 之类的占位地址描述问题；
- 报错文本里把域名替换为 `<relay-host>`、Key 替换为 `<redacted>`；
- 截图前涂掉供应商名称、Base URL 和状态栏里的私有信息。

## 3. 提交代码（Pull Request）

### 3.1 流程

1. 先在 Issue 里对齐问题（小改动 / 纯文档可跳过）；
2. Fork 本仓库，从 `main` 切出分支；
3. 按下面的规范提交；
4. 按 3.4 做你力所能及的验证，在 PR 描述里写清环境与结果；
5. 使用 [PR 模板](.github/PULL_REQUEST_TEMPLATE.md) 填写，关联 Issue 用 `Closes #<number>`；
6. 维护者 Review 通过后由维护者合并，**贡献者不要自行合并或强推 `main`**。

### 3.2 分支命名

| 类型 | 前缀 | 示例 |
| --- | --- | --- |
| 新功能 | `feat/` | `feat/model-category-filter` |
| 缺陷修复 | `fix/` | `fix/relay-fallback-recursion` |
| 文档 | `docs/` | `docs/install-guide-en` |
| 杂项 / 构建 / 重构 | `chore/` | `chore/ci-dotnet-build` |

- 全小写，用连字符分隔，简明描述主题；一个分支只做一件事。

### 3.3 提交信息

采用 Conventional Commits 风格，一句话说清「做了什么、为什么」：

```
<type>(<scope>): <summary>

<可选正文：原因、影响范围、注意事项>
```

- `type`：`feat` / `fix` / `docs` / `refactor` / `chore` / `test`
- `scope`（可选）：`plugin` / `relay` / `ui` / `core` / `docs`
- 示例：`fix(relay): avoid re-launching the shim when active.json is unreadable`
- 一个提交表达一个逻辑改动；不要在一个提交里混入全仓库格式化。

### 3.4 验证要求

本仓库目前没有自动化测试与 CI。提交 PR 前请按改动范围自行运行并在 PR 中说明结果：

**构建（需要 .NET 8 SDK）**

```powershell
dotnet build src/CodexSwitch/CodexSwitch.csproj -c Release
dotnet publish src/CodexRelay/CodexRelay.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

> 插件项目引用 NuGet 上的 `RhinoCommon`（版本见 `src/CodexSwitch/CodexSwitch.csproj`）；首次还原可能需要网络。

**打包 .yak**：把 `manifest.yml`、`CodexSwitch.rhp`、`CodexRelay.exe` 三个文件 zip 在一起并改后缀为 `.yak`。

**手工验证（按改动范围）**

- 插件（`src/CodexSwitch`）：在 Rhino 9 中 `_-PackageManager _Install` 安装后重启，执行 `CodexSwitch`，跑一遍受影响的操作（保存 / 拉取模型 / 测试连接 / 切换 / 切回官方），涉及协议改动时请分别用 Responses 模型与仅 Chat Completions 的模型（如 DeepSeek）各验证一次，记录 Rhino 版本与结果；
- 中继（`src/CodexRelay`）：在测试机验证 `enabled=true/false` 两条路径、`protocol=responses`（透传）与 `protocol=chat`（本地转换，含流式与工具调用）以及退出码透传；确认代理只监听 `127.0.0.1` 且不把 Key 写入日志；**测试请使用占位 Key 或一次性低额度 Key，不要用主力 Key**；
- 探测请求会带官方客户端标识头（`codex_cli_rs`），修改探测逻辑时不要记录或回显完整的 Key 与真实 Base URL；
- 若某项无法验证，在 PR 中明确写「未验证」及原因，便于 Review 者补位。

### 3.5 不允许进入仓库的内容

- 任何真实 API Key、中转域名、个人配置档案（`profiles.json` / `active.json` / `config.toml`）；
- 构建产物（`bin/`、`obj/`、`*.rhp`、`*.pdb`）；`.yak` 只保留 `dist/` 登记的发布版本，其余走 Releases；
- 与本次改动无关的格式化或重命名。

## 4. 文档改动

- 安装 / 使用行为变化时同步更新 `README.md`、`docs/install.md`、`docs/architecture.md`；
- 涉及安全或隐私的设计变化，同步更新 `SECURITY.md` 与 `README.md` 的安全说明。

## 5. 发布流程（维护者）

1. 更新版本号：`manifest.yml`、`src/CodexSwitch/CodexSwitch.csproj`、`src/CodexRelay/CodexRelay.csproj`（如有版本字段）；
2. 在 `.github/release-notes/vX.Y.Z.md` 写发布说明；
3. 按 3.4 构建并把 `manifest.yml` + `CodexSwitch.rhp` + `CodexRelay.exe` 打成 `codexswitch-X.Y.Z-rh9_0-any.yak`；
4. 把 `.yak` 放进 `dist/` 并提交；
5. 打 tag `vX.Y.Z`，在 GitHub Releases 发布并上传 `.yak`（正文引用发布说明）。

## 6. 许可

提交贡献即表示你同意以 [MIT License](LICENSE) 授权你的贡献。
