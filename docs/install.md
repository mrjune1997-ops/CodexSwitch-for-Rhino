# 安装与迁移（Install）

## 前置条件

- Windows x64 + Rhino 9（在 Rhino 9.3 实测；Rhino 8 没有内置 AI 面板，不适用）；
- 已安装 Codex（打开一次 Rhino AI 面板确认 Codex 能出现；若本机同时用 npm 安装了 Codex，会优先使用 npm 版本）；
- 中转服务兼容 OpenAI **Responses** 或 **Chat Completions** 任一协议（Base URL 通常到 `/v1` 为止）及对应的 API Key；插件会自动探测协议。

## 全新安装（本机）

### 方法一：双击 .yak（推荐）

1. 下载 [`dist/codexswitch-0.8.8-rh9_0-any.yak`](../dist/codexswitch-0.8.8-rh9_0-any.yak)，或从 Releases 页面下载同名文件；
2. 双击 `.yak`，按提示确认安装（会打开 Rhino 完成安装）；
3. 重启 Rhino；
4. 命令行输入 `CodexSwitch` 回车，窗口能打开即成功。

### 方法二：Rhino 命令行安装

```
_-PackageManager _Install "C:\Users\你的用户名\Desktop\codexswitch-0.8.8-rh9_0-any.yak"
```

看到 `Successfully installed CodexSwitch` 后重启 Rhino。

> 不要把 `.rhp` 拖进 Rhino（只在当次会话有效），也不要手动往 Rhino 包目录塞文件（会被 Rhino 清掉）。必须用 `.yak` 安装，命令才持久。

### 校验安装包

`codexswitch-0.8.8-rh9_0-any.yak` 的 SHA-256：

```
cce6ac8c90ea726a243762bd36f32f59380c8a1580bf32305461f97055c93c0d
```

PowerShell：

```powershell
Get-FileHash .\codexswitch-0.8.8-rh9_0-any.yak -Algorithm SHA256
```

安装后可在 Rhino 包目录核对文件：

```
%APPDATA%\McNeel\Rhinoceros\packages\9.0\CodexSwitch\0.8.8\
  ├─ manifest.yml
  ├─ CodexSwitch.rhp
  └─ CodexRelay.exe
```

> 包内的 `CodexRelay.exe` 是 .NET 8 框架依赖的单文件程序，目标机器需要可用的 .NET 8 运行时；若启动时提示缺少运行时，请安装 .NET 8 Runtime。

## 从旧版更新

直接安装新版 `.yak`（双击或 `_-PackageManager _Install`）并重启 Rhino 即可，无需卸载：

- 供应商档案与加密 Key 保留在 `%APPDATA%\CodexSwitch\`，无需重填；
- 重启后打开 `CodexSwitch`，对当前供应商重新点一次「切换到此供应商」，让新版垫片与 `active.json`（含 `protocol` 字段）生效；
- 若中继进程正在运行导致 `CodexRelay.exe` 复制被占用，会保留旧文件，下次重启 Rhino 后再切换一次即可更新。

## 换一台电脑安装（迁移）

到另一台电脑（需要 **Rhino 9 + 已装 Codex**）这样装：

1. 把 `.yak` 文件拷过去，双击它按提示安装；或在 Rhino 命令行粘贴：`_-PackageManager _Install "文件完整路径"`；
2. 重启 Rhino，命令行输入 `CodexSwitch`；
3. 重新填供应商、Base URL、Key，拉取模型点选，切换。

> **注意**：你的供应商档案和 Key 不在包里。Key 用 Windows DPAPI 按当前用户加密保存，拷过去也解不开——换电脑要重新填一次，这也是对的，Key 不会被包带出去。

## 卸载与还原

### 移除插件与档案

1. 先在插件里点一次「切回官方 ChatGPT」再卸载更干净；
2. Rhino 命令行 `_PackageManager` 卸载 CodexSwitch（或删除 `%APPDATA%\McNeel\Rhinoceros\packages\9.0\CodexSwitch\`）；
3. 如不再需要档案，可手动删除 `%APPDATA%\CodexSwitch\`（内含供应商档案与加密 Key）。

### 还原 Codex 可执行文件（彻底还原）

首次「切换到此供应商」时：

- `%LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe`（真 Codex）被改名为 `codex-real.exe`；
- `CodexRelay.exe` 被复制为新的 `codex.exe`。

卸载插件 **不会** 自动还原它。要彻底还原：

1. 完全退出 Rhino、Codex 应用与所有 Codex 终端进程；
2. 打开 `%LOCALAPPDATA%\OpenAI\Codex\bin\`，进入含有 `codex-real.exe` 的子目录；
3. 删除当前的 `codex.exe`（它是中继包装器），把 `codex-real.exe` 改回 `codex.exe`；
4. 按需删除 `%APPDATA%\CodexSwitch\`；
5. 打开 Codex，确认已回到原有登录方式。

> 也可以重装 / 修复 Codex 应用来恢复原始 `codex.exe`。**平时不要删 `codex-real.exe`，那是真 Codex。**

## 常见问题

**Q：点「切换到此供应商」后，AI 面板还是走官方？**
A：切换后需要在 Rhino AI 面板里 **新建对话**，并把模型选为 **Default**；已有对话不会自动切换。

**Q：拉取模型成功，但列表里没有我要的模型？**
A：可以直接在「模型 ID」里手动输入；`/models` 返回的列表仅用于点选方便。也可以看窗口状态栏的报错，常见是 Base URL 少 `/v1`、Key 不对，或该中转 `/models` 返回格式不同。

**Q：「协议」该选什么？只有 Chat Completions 的中转能用吗？**
A：保持默认的「自动探测（推荐）」即可。测试连接与切换时会先试 `POST /responses`，不通再试 `POST /chat/completions`，并自动写回协议。只有 Chat Completions 的模型（如 DeepSeek）会经本地回环代理转换，支持流式与工具调用；个别模型对 `reasoning_effort` 等参数挑剔时，可手动选 `Chat Completions（DS/Claude 类，本地转换）` 或 `Responses（GPT 类）` 后再切换。

**Q：测试连接 404 / 探测失败？**
A：基本是 Base URL 少了 `/v1`。状态栏会同时显示 Responses 与 Chat Completions 两次探测的错误片段（已隐藏域名）：两次都 404 检查 Base URL 路径；都是 401/403 检查 Key、额度或站点是否限制客户端；若提示 `client_not_allowed`，插件会按界面所选协议继续，可直接切换后再在 AI 面板验证。

**Q：状态栏显示「探测失败」且无法切换？**
A：看状态栏里两段错误：`404` 多为 Base URL 少 `/v1`；`401/403` 为 Key 或权限问题；连接超时为网络/代理问题。把错误中的域名替换为 `<relay-host>`、Key 替换为 `<redacted>` 后再反馈。

**Q：Codex 应用更新后失效 / 又跳登录？**
A：更新可能替换 `%LOCALAPPDATA%\OpenAI\Codex\bin\` 下的 `codex.exe`（垫片失效）。重新打开 `CodexSwitch` 点一次「切换到此供应商」，面板新建对话即可。不要改 AI 设置里的「位置」（只读），也不要给隔离 config 加只读锁定（面板会报 Access denied 中断发送）。

**Q：`CodexSwitch` 命令不存在？**
A：没装上或用了拖放安装。按上面的方法一用 `.yak` 重装并重启 Rhino。

**Q：如何彻底回官方？**
A：点「切回官方 ChatGPT」，或在 AI 面板里新建对话。中继程序仍在，但不再启动本地代理、也不追加任何参数，原样透传。

**Q：本地代理安全吗？**
A：代理只监听 `127.0.0.1` 的随机端口，随 Codex 进程启动、退出而结束，不对外网开放；但它不校验本机调用方，同机其他进程找到端口即可借用当前供应商凭据请求中转。不要在共享电脑或多人共用同一 Windows 账户的环境使用；不用时请切回官方或结束 Codex 进程。详见 [SECURITY.md](../SECURITY.md)。
