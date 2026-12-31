# CodexSwitch for Rhino 9

让 Rhino 9 内置 AI 面板里的 Codex 走你自己的中转 API（Responses 协议），不用官方 ChatGPT 登录。像 CC Switch 一样，在 Rhino 里点几下就能切换供应商、拉取模型、选模型。GPT 类模型走 Responses 直连；只有 Chat Completions 接口的模型（如 DeepSeek）自动走本地协议转换。

> 已在 Rhino 9.3（Windows）实测走通。非官方插件，与 McNeel、OpenAI 无关。

[安装](#安装配置到-rhino) · [使用](#使用) · [协议与本地转换](#协议与本地转换) · [原理](#原理它改了什么) · [常见问题](#常见问题) · [贡献](CONTRIBUTING.md) · [安全](SECURITY.md) · [详细安装文档](docs/install.md)

## 功能

- 多供应商档案：名称、Base URL、API Key、模型、协议，一键切换
- 协议自动探测：切换 / 测试连接时先试 Responses，不通再试 Chat Completions，结果自动写回；也可手动指定
- 本地协议转换：只有 Chat Completions 接口的模型（如 DeepSeek 等）经本地回环代理转换，支持流式与工具调用
- 拉取模型：从供应商 `/models` 接口拉列表，**单选高亮**，带分类筛选（GPT/Codex、Claude、Gemini、DeepSeek、Qwen 等）和搜索
- 测试连接：真实发送最小请求验证当前模型与协议
- 一键切回官方 ChatGPT 登录
- API Key 用 Windows DPAPI 加密保存在本机，不明文落盘
- 苹果 Liquid Glass 液态毛玻璃模拟风界面

## 前置条件

1. **Windows + Rhino 9**（在 9.3 实测；Rhino 8 没有内置 AI 面板，不适用）
2. **已安装 Codex**（面板里的 Codex 来自 `%LOCALAPPDATA%\OpenAI\Codex\bin\`；若本机同时用 npm 安装了 Codex，会优先使用较新的 npm 版本。先打开一次 Rhino AI 面板，确认 Codex 能出现）
3. **一个中转 API**：Base URL 通常形如 `https://api.example.com/v1`，并有 API Key。**Responses 或 Chat Completions 任一协议即可**，插件自动探测（见「协议与本地转换」）

## 安装（配置到 Rhino）

### 方法一：双击 .yak 包（推荐）

1. 从 Releases 下载 `codexswitch-<版本>-rh9_0-any.yak`（仓库内也归档了当前版本：[`dist/codexswitch-0.8.8-rh9_0-any.yak`](dist/codexswitch-0.8.8-rh9_0-any.yak)）
2. 双击这个文件，按提示确认安装（会打开 Rhino 完成安装）
3. 重启 Rhino
4. 在 Rhino 命令行输入 `CodexSwitch` 回车，窗口能打开即安装成功

### 方法二：命令行安装

在 Rhino 命令行粘贴（路径换成你放 .yak 的位置）：

```
_-PackageManager _Install "C:\Users\你的用户名\Desktop\codexswitch-0.8.8-rh9_0-any.yak"
```

看到 `Successfully installed CodexSwitch` 后重启 Rhino。

> 注意：不要把 .rhp 拖进 Rhino（只在当次会话有效），也不要手动往 Rhino 包目录塞文件（会被 Rhino 清掉）。必须用 .yak 正规安装，命令才持久。

从旧版更新：直接安装新版 `.yak`（或在包管理器中升级）并重启 Rhino。供应商档案与加密 Key 保留在 `%APPDATA%\CodexSwitch\`，无需重填；更新后请在面板里重新点一次「切换到此供应商」，让垫片和 `active.json` 更新到新版。

### 换一台电脑安装（迁移）

到另一台电脑（需要 **Rhino 9 + 已装 Codex**）这样装：

1. 把 `.yak` 文件拷过去，双击它按提示安装；或在 Rhino 命令行粘贴 `_-PackageManager _Install "文件完整路径"`
2. 重启 Rhino，命令行输入 `CodexSwitch`
3. 重新填供应商、Base URL、Key，拉取模型点选，切换

> **注意**：你的供应商档案和 Key 不在包里。Key 用 Windows DPAPI 按当前用户加密保存，拷过去也解不开，换电脑要重新填一次——这也是对的，Key 不会被包带出去。

更多细节（校验和、还原 Codex、FAQ）见 [docs/install.md](docs/install.md)。

## 使用

1. Rhino 命令行输入 `CodexSwitch` 回车
2. 填供应商：**名称**（随便起）、**Base URL**（如 `https://api.example.com/v1`；只填域名会自动补 `/v1`，少了 `/v1` 会 404）、**API Key**
3. 点「拉取模型」→ 列表里**点选一个**模型（选中高亮，模型 ID 自动填好）。模型多时用分类下拉或搜索框过滤
4. 协议保持「自动探测（推荐）」，点「测试连接」确认通（会先试 Responses，不通再试 Chat Completions，并把探测结果填回协议）
5. 点「保存供应商」→「切换到此供应商」（切换前会再次按当前模型探测协议）
6. 回 AI 面板**新建对话**，模型保持 **Default**，发消息验证

之后换供应商：`CodexSwitch` → 点列表里的供应商（Base URL 和 Key 自动带出）→ 需要换模型就重新拉取点选 →「切换到此供应商」→ 面板新建对话。切换只对新建对话生效，旧对话还连着切换前的供应商。

协议下拉也可手动指定：`自动探测（推荐）` / `Responses（GPT 类）` / `Chat Completions（DS/Claude 类，本地转换）`。同一个供应商里 GPT 模型与 DeepSeek 模型往往协议不同，所以**每次切换都会按当前模型重新探测**，以切换后的结果为准；探测失败时可在协议里手动选定后再切换。探测请求会带上 Codex 官方客户端标识（`codex_cli_rs`），以通过只放行官方客户端的站点的校验。

切回官方：同一窗口点「切回官方 ChatGPT」，面板新建对话后回到 ChatGPT 登录。

## 协议与本地转换

| 情况 | 做法 |
| --- | --- |
| 中转支持 Responses（GPT / Codex 类） | 包装器把 Codex 指向本地回环代理，代理加上官方客户端标识头后**原样透传**到上游 `/responses`（流式不落盘） |
| 模型只有 Chat Completions 接口（DeepSeek / Claude 等） | 本地代理把 Responses 请求翻译为 `/chat/completions`，再把响应（含流式文本与工具调用）转回 Responses 事件 |
| 自动探测 | 依次 `POST /responses`、`POST /chat/completions`；返回 `chat_completions_disabled` 视为 Responses，返回 `client_not_allowed` 时按界面所选协议处理；两者都失败则提示并不切换 |

- 代理只监听 `127.0.0.1` 的随机端口，随 Codex 进程启动、退出而结束；不对外网开放。
- 翻译覆盖：system/instructions、用户与助手消息、函数工具声明、工具调用与结果、流式输出、用量映射。`reasoning` 等无对应字段的内容会被丢弃。
- 个别模型对 `reasoning_effort` 等参数挑剔时可能报错，可在协议下拉里手动指定后再切换。

## 原理（它改了什么）

Rhino AI 面板用隔离的 `CODEX_HOME`（`%APPDATA%\RhinoAI\Codex`），且每次启动 Codex 都把隔离 `config.toml` 重写成默认——直接改 config 写供应商会被抹掉，面板就会跳 ChatGPT 登录。AI 设置里也没有 Custom API Endpoint 入口，「位置」框只读。

所以 CodexSwitch 换了一条路：

- 切换时把 `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe`（真程序）改名 `codex-real.exe`，用包装器 `CodexRelay.exe` 以 `codex.exe` 顶替
- 面板启动 Codex 时，包装器启动本地 `ChatProxy`（`http://127.0.0.1:<端口>/v1`），并给真程序注入 `-c` 参数：模型、Base URL 指向本地代理、`wire_api="responses"`、`requires_openai_auth=false`、`supports_websockets=false`、Key
- 协议为 `chat` 时代理做 Responses ↔ Chat Completions 转换；协议为 `responses` 时带官方客户端标识头透传到上游
- 包装器优先运行 npm 安装的 Codex（若存在，通常较新）；否则运行 `codex-real.exe`
- 切回官方只是停用注入，包装器直通真程序，不影响官方登录
- 供应商档案在 `%APPDATA%\CodexSwitch\profiles.json`（含 `protocol` 字段），当前生效的在 `active.json`，Key 均为 DPAPI 加密形态

**不要删 `codex-real.exe`**，那是真 Codex。

更详细的组件说明、文件路径和源码索引见 [docs/architecture.md](docs/architecture.md)。

## 常见问题

**又跳登录了**——多半是 Codex 更新后换了目录，垫片失效。在 CodexSwitch 里把当前供应商重新点一次「切换到此供应商」，面板新建对话即可。不要去改 AI 设置里的「位置」（只读），也不要给隔离 config 加只读锁定（面板会报 Access denied 中断发送）。

**拉取模型没列表**——看窗口状态栏报错。常见是 Base URL 少 `/v1`、Key 不对，或这家中转的 `/models` 返回格式不同。

**测试连接 404 / 探测失败**——基本是 Base URL 少了 `/v1`。状态栏会同时给出 Responses 与 Chat Completions 两次探测的结果（已隐藏域名，仅显示报错片段）；都失败时检查 Key、额度或站点是否限制客户端。

**对话能通，但工具调用或参数报错**——在协议下拉里手动选 `Chat Completions（DS/Claude 类，本地转换）` 或 `Responses（GPT 类）`，再点「切换到此供应商」。

**`CodexSwitch` 命令不存在**——没装上或用了拖放安装。按上面方法一用 .yak 重装并重启 Rhino。

**卸载**——Rhino 命令行 `_PackageManager` 里卸载 CodexSwitch；先在插件里点一次「切回官方 ChatGPT」再卸载更干净。`%APPDATA%\CodexSwitch\` 档案可手动删除。完整还原步骤（含 `codex.exe` 还原）见 [docs/install.md](docs/install.md#卸载与还原)。

## 限制

- Chat Completions 模型经本地转换使用：流式与工具调用已支持；个别模型对参数（如 `reasoning_effort`）挑剔时可能报错，可在协议里手动指定
- 启用供应商期间，本地环回代理不校验本机调用方：同机其他进程只要找到该随机端口，就能借它向当前中转发请求（拿不到 Key 本身）。不用时请切回官方或结束 Codex 进程（详见 [SECURITY.md](SECURITY.md)）
- 非官方路线：RhinoAI 或 Codex 更新可能改变目录/行为，失效时先在插件里重新切换一次；仍不行请按 [Issue 模板](.github/ISSUE_TEMPLATE/bug_report.yml) 提 Issue 并附版本号、协议和状态栏报错（**务必脱敏**）
- 仅 Windows（DPAPI、垫片路径都是 Windows 的）
- Key 只存在你本机加密保存；换电脑要重新填，档案文件拷过去也解不开
- 切换生效时 Key 会作为子进程命令行参数传给真 Codex，本机同用户的其他进程可见该命令行（详见 [SECURITY.md](SECURITY.md)）

## 从源码构建

需要 .NET 8 SDK：

```powershell
dotnet build src/CodexSwitch/CodexSwitch.csproj -c Release
dotnet publish src/CodexRelay/CodexRelay.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

`Proxy.cs` 属于 `CodexRelay` 项目，会被自动编译进 `CodexRelay.exe`，无需单独发布。

打包 .yak：把 `manifest.yml`、构建出的 `CodexSwitch.rhp`、`CodexRelay.exe` 三个文件 zip 在一起，改后缀为 `.yak`（文件名形如 `codexswitch-0.8.8-rh9_0-any.yak`）。

### 仓库结构

```
├─ manifest.yml                # Yak 包清单（name / version / authors / description / url / keywords）
├─ dist/                       # 当前版本的 .yak 归档
├─ docs/
│  ├─ install.md               # 安装、迁移、卸载还原、FAQ
│  └─ architecture.md          # 组件与数据流、文件路径、源码索引
├─ src/
│  ├─ CodexSwitch/             # Rhino 插件（RhinoCommon 9 + Eto）
│  │  ├─ Core.cs               # 档案存储 / DPAPI / 路径 / 配置写入 / 垫片安装
│  │  ├─ SwitchForm.cs         # 面板窗口逻辑（含协议探测）
│  │  ├─ GlassControls.cs      # Liquid Glass 风格控件
│  │  ├─ Plugin.cs             # Rhino 插件与 CodexSwitch 命令入口
│  │  └─ CodexSwitch.csproj
│  └─ CodexRelay/              # 中继包装器（.NET 8 控制台）
│     ├─ Program.cs            # 读取 active.json、启动代理、注入 -c、转发 stdio
│     ├─ Proxy.cs              # 本地回环代理：Responses ↔ Chat Completions 转换
│     └─ CodexRelay.csproj
├─ .github/                    # Issue 模板、PR 模板、发布说明
├─ CONTRIBUTING.md             # 贡献规范
├─ SECURITY.md                 # 安全策略与敏感信息处理
└─ LICENSE
```

## 参与贡献

欢迎 Issue 和 PR，请先阅读 [CONTRIBUTING.md](CONTRIBUTING.md)：

- 缺陷请用 [Bug 模板](.github/ISSUE_TEMPLATE/bug_report.yml)，功能建议用 [Feature 模板](.github/ISSUE_TEMPLATE/feature_request.yml)；
- 安全漏洞请走私密通道（[SECURITY.md](SECURITY.md)），不要公开开 Issue；
- **任何 Issue / PR / 截图 / 日志都不要出现 API Key、真实中转站域名 / Base URL、`profiles.json` / `active.json` 内容**。

## 许可证

MIT，见 [LICENSE](LICENSE)。
