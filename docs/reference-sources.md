# 参考源码与目标边界

用户于 2026-11-05 再次明确：

- `D:\网单\DNF\85A\rednf-master.zip`：台服 70 级官方泄露 Linux 服务端源码，用来理解原版实现。
- `D:\网单\DNF\85A\源码.zip`：基于泄露源码改造并已修复、可连接 85A 正常游玩的 Linux 服务端，是 85A 协议和业务行为的重点参考。
- 本项目交付目标是 Windows 本地运行的模拟服务端。两份源码是参考，不作为部署 Linux、WSL 或虚拟机的理由。

`源码.zip` 当前外层根为 `DOF-TAIWAN-SERVER-main`；含 `df_game_r`、`df_channel_r`、`df_bridge_r` 及 `85A_sources_20261012.tar.gz` 快照。已核对内部快照与外层的关键登录、USERINFO、PacketBuf、PI 实现；核心实现一致，部分 crypto 文件存在换行差异。后续使用时应按具体文件核对，而非根据压缩包名推断内容。

此前来自 A21 的 C# 实验树现已整体归档至 `reference/A21-experiment-2026-11-05/`，仅作参考，不再作为可直接复用的主线基础设施或业务实现。新的 `src/Native85Server/` 无 A21 项目引用，直接读取原生 85A PVF，并从所给 85A PacketEnum.h 生成原生枚举；还必须逐项核对字段、包序和状态机。

当前客户端登录 ACK 的 relay IP 经 `0x55F681 -> 0x13C98B0 -> 0x13C9810` 读取，按声明的 DSTR 长度推进；16 是接收缓冲上界，并非固定线长。参考源码中相似位置的 `put_str(...,16)` 不能直接当作当前客户端布局。Windows 端按此实际消费证据移除多余补齐，避免把后续端口、认证和就绪字段读偏。

当前已证实的错配包括 85A 439（MERCENARY_INFO）对应 A21 439（UPGRADE_ITEM_SEPARATE，装备强化解除），以及 85A 486（REQUEST_INGAME_ADVERTISEMENT）对应 A21 486（CRANE_START_USE）。这两条请求已改为明确的 85A 入口，佣兵信息仍复用原业务服务，未创建第二套持久化状态。
