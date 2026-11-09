# 2026-11-07 教程读包、升级与区域续接静态修复

用户本轮明确暂时没有时间实机测试，要求继续使用 IDA MCP 修复其他内容。本轮未启动游戏、未操作窗口内 UI；客户端实机验收留待用户安排。参考源码保持只读，新增测试均使用临时目录中的独立数据库。

## 实际 dispatch 的加密尾部

发现旧自测只用通用 `PacketReader` 跳过尾部，却把结果描述为 CMD16/143/191/481 已覆盖；真实 `ServerHost` 仍调用全零尾部检查。原生 reader/dispatch_sig 只读取其业务字段，不验证 cipher tail 为零。本轮移除这个错误假设，统一保留小于十六字节的有界尾部，并继续进行字段边界、帧 CRC、账号归属和业务状态检查。

| 命令 | 实际字段 | 主要 owning source / IDA 证据 |
| --- | --- | --- |
| CMD16 | u16 dungeon，三个 u8 | `DisPatcher_SelectDungeon::read`，原生 EA `0x81C7E10` |
| CMD37 | 两个 u32 checksum | `DisPatcher_FinishLoad::read`，原生 EA `0x8264B66` |
| CMD38 | u8 kind、u8 slot、u16 index、u16 value | `old_data/Login/packet_dispatch/use_skill_dispatcher.cpp` |
| CMD143 | u32 flag、u8 reward | `Dispatcher_ChangeTutorialFlag::dispatch_sig`，原生 EA `0x820697C` |
| CMD191 | 两个 u8 | 客户端 `0x871230` / `0x8705F0` 和原生 dispatch_sig；NOTI170 reader `0x581A10` |
| CMD481 | 无业务字段 | 客户端 `0x1377A60` 构包后直接 flush；原生 read 无字段 |

`Protocol/TutorialRequests.cs` 现在由真实 `ServerHost` 和回归 fixture 共用。固定字段截断或尾部超长时拒绝该命令并记录，不再因教程业务解析失败而直接销毁整个已校验 TCP 会话。故事类型 1/2 按原生转发，0 继续等待真实活动任务上下文，其他类型直接拒绝。

同时核对普通登录、建角、选角、USERINFO、删除和广告请求的字段 reader，将业务字段后的加密尾部统一交给同一有界跳过方法；本地票据的回环限制、版本、字段数量和身份校验保持有效。删除角色的当天限制等业务校验继续执行。

## CMD481 地图与二级续接

当前客户端 `sub_1377A60` 的实际汇编比较地图值 `0xEE49/0xEE51/0xEE58/0xEE5F`，分别为 61001、61009、61016、**61023**。`sub_9C23A0` 返回 CMap 自身 `+684` 的地图 ID 字段。女剑升级请求来自第二房 61023，而此前模拟端和参考源码中的后加女剑分支写成了 61024；本轮按当前客户端消费契约修正主源码，不修改参考原件。

`NativeTutorial.LevelUpMapId` 统一为 61023，并在读取 PVF 时验证迷宫 `(1,0)` 的指定地图确为 61023。`ServerHost` 和 `LocalStore.TutorialLevelUp` 都使用这一条件，保留等级、经验、SP 的事务与重复请求保护。错误地图不会修改角色；已升级的同一房间重试仍 ACK，不重复发经验和 SP。

`sub_1377730` 按真实教程标志决定是否发 CMD15，没有“只能一级进入”的条件。主源码此前把 PVF 的最低等级 1 写成了唯一允许等级；现在按职业和最低等级校验，使仍有教程进度的二级角色可以继续。统一世界入口通知仍由 NOTI124 和实际持久化标志驱动，没有清空旧角色进度来强制重播教程。

客户端证据已保存到 `_tmp/ida-tutorial-command-readers-20261107.c` 和 `_tmp/ida-first-tutorial-admission-20261107.asm`。

## 八房 PVF 依赖

教程地图的实际顺序为 `61022 → 61023 → 61024 → 61025 → 61026 → 61029 → 61027 → 61028`，不能用地图 ID 自增代替迷宫指定表。

`NativeTutorial.Load` 现在继续解析各房间的 `[passive object]` 四整数布局，核对 `[monster specific AI]` 与怪物数量；当前八房均为 `[normal]` AI。全部三种怪物脚本（62246、62525、64005）和十六种装饰/路径门对象脚本（5、6、243、244、273、274、361..370）都从原生 `.lst` 解析至真实脚本，并通过 `NativePvfArchive.Tokens` 读取、验证条目 CRC 与编译脚本头。缺索引、缺文件、坏 CRC 或不支持的表结构均拒绝启动。

这些检查覆盖直接业务脚本依赖；客户端 NPK 图像、动画渲染与实际 AI 行为仍由真实客户端验收，不能把脚本读取通过解释为画面已经验证。

## 返回选角

原生 `DisPatcher_ReturnToSelectCharacter::dispatch_sig`（`0x81FD25C`）对有效游戏状态且非村庄 7 返回 CMD7 `[1]`，失败为 `[0,19]`。客户端 reader `0x55C130` 只有收到成功才执行原始返回选角流程。

主源码已实现 CMD7：按真实选中角色和村庄校验；成功时清除当前角色、教程运行实例和选择/开始状态，保留认证账号及已事务提交的进度，重新绑定真实数据库角色列表后响应。兼容层允许这条原始响应到达客户端 reader；没有伪造成功响应来绕过失败状态。

## 自动验证与交付

完整 selftest 新增两类覆盖：

- 八房真实状态机 fixture：按 PVF 地图和阵营逐房击杀，仅移除敌人，保留赛丽亚 NPC，核对全副本怪物 UID 唯一、加载边界、实际下一房 START_MAP，以及最终房间的越界拒绝。
- `Verification/NativeProtocolSelfTest.cs`：动态分配回环端口、使用隔离数据库和真实 Native85 cipher/CRC，直接执行生产 `ServeGame`。覆盖带非零尾部的登录/建角/选角、登录后无需 CMD8 即可选角、NOTI24 自身 UID/可见位、CMD16/191 畸形请求后继续会话、技能/标志、首房真实击杀、CMD45 到 61023、CMD481 升级与重复保护、返回选角、二级角色重入教程。TCP 测试覆盖首两房与续接；八房遍历由独立状态机 fixture 覆盖。

最终 Release 构建 0 警告、0 错误；完整原生 PVF selftest、真实加密 TCP 回环和兼容层回调测试均通过。日志在 `_tmp/tutorial-gate-validation-build.log`、`_tmp/tutorial-gate-validation-selftest.log` 和 `_tmp/tutorial-gate-validation-compat.log`。

最新部署备份为 `_tmp/pre-tutorial-gate-validation-20261107-190228`；运行 DLL 与构建输出 SHA-256 同为 `ed924dd9d7fb0f6b42e93976ab5914e2236c4807c6e86041bc66c7fa5bfcceb2`。真实运行数据库在本轮部署前后的行数和内容摘要一致，没有创建测试账号/角色或改动进度。当前后台服务端 PID 25128，未启动游戏。

当前仍未证明真实客户端已消费最新 NOTI3/24 或成功构造 CMD45；Boss 结算、随机掉落/击杀经验、教程最终返城和活动 quest 事件也不能据这些测试误报为完成。实机验收等用户有空后统一进行。
