# 85A 台服 Windows 本地模拟端

主工作区：`D:\Users\苏柒\Documents\Codex\DNF 85A`。

主工程为独立的 `src/Native85Server/`，以用户提供的已修复 85A 源码、原生 PVF 和当前客户端实际消费行为为依据。主线由 Codex 维护，DSH 的零散修复通过 `reviews/incoming/` 提交，经审核再合入。

用户明确 A21 仅作参考。此前基于 A21 的实验源码已归档到 `reference/A21-experiment-2026-11-05/`，旧 `runtime/` 不再作为主线运行环境。新数据目录为 `runtime85/`，使用原生 85A PVF；Windows 加密移植位于 `native/crypto85/`。

构建入口：`dotnet build src/Native85Server/Native85Server.csproj -c Release`；独立自测使用构建产物的 `--selftest`。`start-server.cmd` 启动独立主线，`start-client.cmd` 启动该服务端和原生游戏。运行 PID 与创建时间记录在 `_tmp/native-session.json`。

当前已实现原生 PVF 读取、频道、加密登录、角色列表、建角持久化及选角加载；用户已实机确认进入女剑新手教程。正在修复教程击杀和房间流转，修正版的提示清理、开门及换房仍待实机确认，见 [教程击杀与换房记录](docs/tutorial-death-2026-11-06.md)。窗口内操作由用户负责。

历史需求和会话摘录见 `docs/handoff/`，迁移清单见 `docs/migration-2026-11-05.json`。

结算基础与后续缺口见 `docs/systematic-repair-2026-11-07.md`。已准备结算使用 `Data/Pvf/History/<SHA-256>.pvf` 保留原设置；`--recover-dungeon-clears <已有85A数据库路径>` 是部署对应构建后的维护入口，会先建立一致数据库备份，再按原生截止时间恢复到期记录，不启动客户端或网络监听。没有未结算记录时只读返回。普通副本生产入口仍未开放，不能把离线回归视为实机验收或在当前人工测试期间直接部署。

已提交结算的选角/空闲网络恢复随后接入ServerHost：先恢复到期记录再加载真实世界库存，在线通知按已选账号/角色路由。普通副本的真实奖励生成入口仍须完成数据和业务owner衔接；上述恢复能力不代表该入口已经上线。
