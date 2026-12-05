# DNF 85A 本地模拟服务端

这是一个独立的 Windows 本地服务端，面向《地下城与勇士》台服 85A 配套客户端。它用 C# 和 .NET 10 实现频道、角色、城镇、任务、背包、战斗和结算，用 SQLite 保存本地进度，并从 85A 的 `Script.pvf` 读取游戏配置。部分多人玩法和历史活动仍在验证中。服务端监听本机回环地址，适合单机游玩和离线验证。

项目提供服务端源码和构建包。请自行准备台服 85A 客户端、同版本 `Script.pvf`，以及该客户端版本所需的本地连接组件。普通台服客户端的角色列表和任务消息还需要服务端会话 SDK。v1.0.0 的 ZIP 漏装了这组文件，若使用此版，请先将配套服务端的完整 `Data\dproto85` 复制到 `Server\Data\dproto85`，再启动服务端。就绪日志应显示 `sdk-configured=True`。

## 下载和启动

1. 下载名称带版本号的 `DNF-85A-Server-win-x64-v1.0.x.zip`。包内的 `Server\VERSION.txt` 标明版本，`Server\CHANGELOG.txt` 和发布页列出相对上一发布版的修复与变更。[下载发布包](https://github.com/suqi-zzz/DNF-85A/releases/latest)
2. 将解压出的 `Server` 整个文件夹与客户端的 `Run` 放到同一个可写目录。路径可以包含中文或空格。

   ```text
   DNF/
   ├─ Server/
   │  ├─ start-server.cmd
   │  ├─ start-client.cmd
   │  ├─ Native85Server.exe
   │  └─ cfg/
   └─ Run/
      ├─ DNF.exe
      ├─ Script.pvf
      └─ 客户端的其他配套文件
   ```

3. 双击 `Server\start-server.cmd`。保持窗口打开，等 `Server\logs\server.log` 出现 `READY native85-only`。服务端默认读取同级 `Run\Script.pvf`。若提供 `Server\Data\Pvf\Script.pvf`，会优先使用该文件，请保持双端资源一致。
4. 双击 `Server\start-client.cmd`，进入客户端选频道、建角或继续游玩。启动器使用 `127.0.0.1:7001`（或本地配置的频道目录端口）和默认账号 `codex85`。使用另一个本地账号时，在 `Server` 目录运行 `start-client.cmd "..\Run\DNF.exe" my_account`。

Windows x64 构建包包含运行所需的 .NET 和 SQLite 组件。用包启动时无需安装 .NET SDK、PowerShell 7、Python 或数据库服务。第一次运行会创建 `Server\Data\native85.db`。迁移或升级前，在服务端窗口按 **Ctrl+C** 停服并备份整个 `Server\Data`，其中包括存档、可选配置和历史结算所用的资源快照。

## 从源码一键构建

- 构建电脑需要 Windows x64、**.NET 10 SDK** 和 **x64 MinGW-w64 GCC**（例如 MSYS2 UCRT64 的 `mingw-w64-ucrt-x86_64-gcc`）。请把 `dotnet.exe` 和 `g++.exe` 所在目录加入 `PATH`，再打开终端。也可把环境变量 `NativeCompiler` 指向本机的 x64 `g++.exe`。[.NET SDK](https://dotnet.microsoft.com/download/dotnet/10.0) · [MSYS2](https://www.msys2.org/)
- 下载源码 ZIP 或克隆本仓库后，双击根目录的 `build.bat`。脚本自动还原 NuGet 包、从源码编译本机加密 DLL、发布自包含程序，并检查 DLL、SQLite 和配置能否加载。把输出 **`artifacts\package\Server`** 整个文件夹复制到 `Run` 旁边；本地构建会标记为 `local`。
- 没有本地构建环境时，登录 GitHub，在工作流页面选择 **Run workflow**。任务成功后下载构建产物。首版为 `v1.0.0`，后续版本使用 `v1.0.<运行号>`。`main` 的服务端源码、原生加密适配器或随包启动脚本相对上一个发布版有变化时，构建成功后自动发布。PR 和手动构建提供临时构建产物。[Windows 工作流](https://github.com/suqi-zzz/DNF-85A/actions/workflows/build-windows.yml)

开发时可以在 Visual Studio 打开 `DNF 85A.slnx`，或在根目录运行 `dotnet build -c Release`。只检查已发布目录能否加载依赖，可运行 `Native85Server.exe --check-runtime`。本机加密适配器位于 `native/crypto85`，服务端主工程位于 `src/Native85Server`。

从 v1.0.1 开始，发布包包含上述会话 SDK。`build.bat` 校验本地缓存，首次构建会从固定的 v1.0.1 发布资产获取这五个文件。离线构建可将完整的 `dproto85` 放入 `artifacts/dproto85`，或用环境变量 `DprotoDirectory` 指定已有目录。

## 常见问题

| 现象 | 如何检查 |
| --- | --- |
| 提示缺少 SDK、编译器或 NuGet 还原失败 | 在新终端运行 `dotnet --version` 和 `g++ -dumpmachine`。前者应为 10.x，后者应为 `x86_64-w64-mingw32`。还原包需要访问 NuGet。也可直接下载成功的 GitHub 构建包。 |
| 服务端提示找不到 PVF，或资源解析失败 | 检查 `Server` 与 `Run` 是否同级，以及 `Run\Script.pvf` 是否为配套的原生台服 85A 数据。若服务端目录里也有一份 PVF，核对两端是否一致。 |
| 提示频道目录连接失败，或服务器端口被占用 | 先看 `Server\logs\server.log` 是否出现 `READY`。检查 TCP 7001、PVF 配置的频道 TCP 端口，以及 UDP 2311–2313 是否被另一个本地实例占用。关闭确认属于自己的旧服务端后再启动。 |
| 客户端指向别的服务端，或频道、角色界面异常 | 确认使用配套的台服 85A `DNF.exe`。若已有本地连接组件和 `DNFServer.ini`，核对其重定向地址及端口与本机服务端一致。需要原生 SDK 的安装可从自己的配套服务端带上完整的 `Data\dproto85` 目录，包含 `session.exe`、`libantisvrimport.dll` 与 `tss` 配置。日志的 `sdk-configured` 字段可确认服务端是否找到该目录。 |
| 启动窗口秒退，或迁移后看不到角色 | 从终端运行 `start-server.cmd` 查看启动错误。确认整个 `Server` 包已解压到可写目录。迁移角色时同时迁移 `Server\Data`，并使用原来的本地账号。 |
