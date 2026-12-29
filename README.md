# DNF 85A 台服本地模拟服务端

在 Windows x64 上用配套的台服 85A（0828）客户端单机游玩。服务端从 `Script.pvf` 读取任务、道具和副本等配置，用 SQLite 保存账号和角色。已接入频道、建角、初始任务、城镇服务和副本结算，部分多人玩法与历史活动仍在验证中。

## 下载并启动

1. 准备好台服 85A（0828）客户端。打开游戏根目录，应能看到 `Run\DNF.exe`、`Run\Script.pvf` 和原有游戏资源。发行包只提供服务端和客户端所需的增量组件；首次安装需自备完整客户端。
2. 关闭游戏。下载发布页 **Assets** 中的 **DNF-85A-Server-win-x64-版本号.zip**，将 ZIP 内的 `Server` 和 `Run` **一起解压到游戏根目录**，允许合并文件夹并替换同名文件。若要保留原版客户端，先备份 `Run\dbghelp.dll` 和已有的同名组件。[下载最新发布包](https://github.com/suqi-zzz/DNF-85A/releases/latest)
3. 双击 `Server\start-server.cmd`，保持窗口打开。服务就绪时 `Server\logs\server.log` 会出现 `READY native85-only`、`channel-port=7101` 和 `sdk-configured=True`。
4. 双击 `Server\start-client.cmd`，选择频道，创建或选择角色。默认本地账号 `codex85` 自带一级 GM 权限。要用普通账号游玩，在 `Server` 目录运行 `start-client.cmd "..\Run\DNF.exe" my_account`。
5. 要使用 GM，选角后在游戏聊天框单独发送 `//dhflwls` 开启本次会话，再输入指令。例如 `//lv 85` 设置角色为 85 级。发行包内的 `Server\85A-GM指令.md` 列出了 142 项原表指令的参数、实际效果和支持状态。[在线阅读 GM 指令表](docs/85A-GM指令.md)

解压合并后的目录如下。中文路径和空格均可使用。

```text
游戏根目录/
├─ Server/
│  ├─ Native85Server.exe
│  ├─ start-server.cmd、start-client.cmd
│  ├─ VERSION.txt、CHANGELOG.txt、85A-GM指令.md
│  ├─ cfg/
│  └─ Data/dproto85/
└─ Run/
   ├─ DNF.exe、Script.pvf 和原有游戏资源
   ├─ dbghelp.dll
   ├─ db_ghelp.dll
   ├─ DNFServer.dll
   └─ DNFServer.ini
```

从 v1.0.2 起，随包的客户端组件提供汉化字体、输入法及本地频道解析。默认将 `start.dnf.tw` 指向 `127.0.0.2`，保留原端口 **7101**，无需编辑 Windows hosts。

当前源码构建的希罗克开放 **1、6、11–24、52–56、161、186** 共 23 线。10 线龙之路已关闭。旧发布包的频道以对应版本为准。更换 PVF 时，任务、道具、副本等业务配置仍支持热更新。

**公平自由场选 161 线**（本机端口 `30161`）。若客户端也显示为“自由练习场”，请按线号区分。首次进入时先领取公平装备，再建房或加入对战。默认允许全部段位，若 `etc/pvpchannellist.etc` 单独配置了 3 组 161 线，则使用该行的段位上限。52 线仍为普通自由练习场，53–56 线仍为分段场。

## 存档与升级

在服务端窗口按 **Ctrl+C** 停服，备份整个 `Server\Data`，再解压新版。这个目录包含 `native85.db`、自定义配置和待结算副本使用的历史 PVF。旧多 DLL 版想换成干净目录时，可先改名保留整个旧 `Server`，解压新版，再迁回存档、历史 PVF 和自己的配置，保留新版随包的 `Data\dproto85`。继续使用原来的账号才能看到原角色。

服务端默认读取同级 `Run\Script.pvf`。如果放了 `Server\Data\Pvf\Script.pvf`，它会优先读取该副本。使用自定义 PVF 时请核对两端实际使用的版本。每次升级的差异见发布页和包内 `Server\CHANGELOG.txt`。

## 从源码构建

玩家使用发行包即可，无需安装 .NET SDK、PowerShell 7、Python 或数据库服务。开发者需要 Windows x64、**.NET 10 SDK** 和 **x64 MinGW-w64 GCC**。把 `dotnet.exe`、`g++.exe` 加入 PATH；也可以把环境变量 `NativeCompiler` 指向 x64 的 `g++.exe`。[.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) · [MSYS2](https://www.msys2.org/)

双击仓库根目录的 `build.bat`。它会还原依赖、编译原生加密库和预编译的单文件服务端，检查 SQLite、加密库与频道配置，并把两部分输出到 `artifacts\package\Server` 和 `artifacts\package\Run`。按上面的目录结构合并即可使用。也可在 GitHub Actions 手动运行 Windows 构建并下载产物。[Windows 构建工作流](https://github.com/suqi-zzz/DNF-85A/actions/workflows/build-windows.yml)

首次构建需要网络。脚本从 v1.0.1 发布包提取五个服务端会话 SDK 文件，从 v1.0.12 发布包提取四个客户端组件，并逐个校验 SHA-256。已有 NuGet 缓存和相应工具链时，也可将对应文件分别放进 `artifacts\dproto85`、`artifacts\client85-v1.0.12` 离线构建，或用 `DprotoDirectory`、`ClientComponentsDirectory` 指向现有组件目录。

v1.0.12 更新了 `Run\DNFServer.dll`。从旧版升级时请同时更新 `Run`。自行设置过 `ClientComponentsDirectory` 的开发者，请改用新版四件套或取消该变量，让脚本自动下载。原有 `artifacts\client85` 缓存可以保留。

## 常见问题

| 现象 | 处理方法 |
| --- | --- |
| 找不到 DNF.exe 或 Script.pvf | 检查游戏根目录下是否直接并列 `Server` 和 `Run`，并确认已有完整 0828 客户端。 |
| 看不到频道、字体异常 | 关闭游戏，重新将 ZIP 中的四个 `Run` 文件一起合并到实际启动的客户端目录。确认服务端日志中的地址是 `127.0.0.2:7101`（分别显示为 `channel-ip` 和 `channel-port`）。旧版自定义 `Server\Data\cfg\channel.cfg` 的 `[server]` 段应设为 `this_ip = 127.0.0.2` 和 `this_tcp_port = 7101`。 |
| 看得到频道，创建或选择角色无响应 | 核对启动日志有 `sdk-configured=True`，从完整发布包恢复 `Server\Data\dproto85`（含 `tss` 子目录）。 |
| 服务端提示端口占用 | 检查是否已启动另一个服务端。频道目录使用 TCP 7101，游戏频道使用 TCP 30000 加线号，STUN 使用 UDP 2311–2313。 |
| 换图或拍卖上架长时间等待 | 记录点击及恢复时间，重启前保留 `Server\logs\server.log`。`REQUEST_READY` 给出请求处理阶段耗时，换房看 45、上架看 183。出现 `database is locked` 时，检查同一存档是否正被其他程序占用写事务。 |
| 构建报错或组件哈希不一致 | 运行 `dotnet --version` 和 `g++ -dumpmachine` 核对 SDK 10.x 与 x64 编译器；按错误提示核对组件所在目录和来源版本，重新提取原发布包中的对应文件。 |
