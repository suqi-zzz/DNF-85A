# 参考源码与目标边界

用户于 2026-11-05 再次明确：

- `D:\网单\DNF\85A\rednf-master.zip`：台服 70 级官方泄露 Linux 服务端源码，用来理解原版实现。
- `D:\网单\DNF\85A\源码.zip`：基于泄露源码改造并已修复、可连接 85A 正常游玩的 Linux 服务端，是 85A 协议和业务行为的重点参考。
- 本项目交付目标是 Windows 本地运行的模拟服务端。两份源码是参考，不作为部署 Linux、WSL 或虚拟机的理由。

`源码.zip` 当前外层根为 `DOF-TAIWAN-SERVER-main`；含 `df_game_r`、`df_channel_r`、`df_bridge_r` 及 `85A_sources_20261012.tar.gz` 快照。已核对内部快照与外层的关键登录、USERINFO、PacketBuf、PI 实现；核心实现一致，部分 crypto 文件存在换行差异。后续使用时应按具体文件核对，而非根据压缩包名推断内容。

此前来自 A21 的 C# 实验树现已整体归档至 `reference/A21-experiment-2026-11-05/`，仅作参考，不再作为可直接复用的主线基础设施或业务实现。新的 `src/Native85Server/` 无 A21 项目引用，直接读取原生 85A PVF，并从所给 85A PacketEnum.h 生成原生枚举；还必须逐项核对字段、包序和状态机。

当前客户端登录 ACK 的 relay IP 经 `0x55F681 -> 0x13C98B0 -> 0x13C9810` 读取，按声明的 DSTR 长度推进；16 是接收缓冲上界，并非固定线长。参考源码中相似位置的 `put_str(...,16)` 不能直接当作当前客户端布局。Windows 端按此实际消费证据移除多余补齐，避免把后续端口、认证和就绪字段读偏。

当前已证实的错配包括 85A 439（MERCENARY_INFO）对应 A21 439（UPGRADE_ITEM_SEPARATE，装备强化解除），以及 85A 486（REQUEST_INGAME_ADVERTISEMENT）对应 A21 486（CRANE_START_USE）。这两条请求已改为明确的 85A 入口，佣兵信息仍复用原业务服务，未创建第二套持久化状态。

## 2026-11-19 新增 Windows 移植参考

用户提供目录 `D:\BaiduNetdiskDownload\dnf-winport\`。根README将其标为rednf台服1031源码重建的Windows派生，基于rednf master695a666；`win-port/交接文档.md`区分重编C++服务与加载原70级ELF两条路线，重编版默认等级85且可配置。因此不能仅用“70/85级”推断其协议与当前85A一致。

该目录保留只读参考，本轮未编译、运行、安装或复制其数据库/PVF，也没有替换本工程。当前不含`win-port/runtime`、`win-port/build`或`rednf/.origin_1031`。文档中的历史ready/可玩声明不充当本机验收。

可交叉核对的源码位于`rednf/remake/source`：`Game/CUser/set_position.inc`保留完整char方向；`Game/GameWorld/move_area.inc`提供权限/路线/入区owner；`Game/STMapScript/ImportMapScript.inc`与`Game/CMap/set_map.inc`提供PVF导入；`Game/CUser/send_skill_info.inc`及退出owner可验证双树技能包和原退出顺序。协议编号须重新核查，例如该参考城镇错误包使用0x26，当前85A是CMD36，不能直接搬用。

新增研究入口为`win-port/compat/tss/tss_win_adapter.cpp`和`rednf/remake/secsvr/tss_sdk/recon/`内DPInterface实现：它们包含DPROTO解包adapter而非仅空回调，有助后续完善本工程CMD743处理。仍须核对当前客户端版本、会话key、配置和内层格式，不能直接加载替换已验证的85A加密或业务owner。
