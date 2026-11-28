# GlobalTutorial 的 Z 与流心动作限制核对

本记录对应 2026-11-19 用户反馈第 2、3 项。没有修改技能等级、动作状态、锁表或 PVF，也没有凭报告强制启用技能。以下区分确定事实和下一次验收所需证据。

## Z 输入

当前原生 PVF 的 `skill/swordmanskill.lst`：UpperSlash 为 skill46、command 为 `(SKILL)`；FlowMindThree 为 skill109、command 同为 `(SKILL)`。剑魂的 GlobalTutorial 预览 12 槽是 8、67、105、107、108、109、38、68、9、72、73、86，不包含 46。105 的原生 command 为空；107/108/109 分别为 ATTACK/JUMP/SKILL。

EXE `935120` case3 会保存当前槽中技能等级并将其设 0，再按 Global PVF 配置给预览等级和快捷槽，最后调用 `A70E50`。因此最初处于快捷槽中的 46 在预览阶段被设 0，是当前原生 EXE/PVF 可直接读出的行为；不能通过硬授 46 或修改真实角色技能来宣称修复。2026-11-19 19:56 男剑城镇的纯读取快照中，46 已是 level1，故该城镇快照也不能单独证明教程现场的 Z 失败原因。

## 流心姿态限制

11 月 26 日用目标 EXE 的汇编重新核对了男鬼剑的动作分派。虚表 `1AD8214` 的方法 `F14BB0` 调用 `8B7640 -> A58210 -> B4D7D0(0)` 清理技能可用性，然后按动作和角色条件重新设置。普通状态 0/14 包含给技能 107、108、109 调用 `B3F3B0` 的分支，可查 `F151B1`、`F151C8`、`F151E1` 和 `F15352`。此前记录漏读了这些分支。流心状态 62 还会检查技能等级，设置 107 至 110 对应指令对象的可用位，可查 `F15475` 至 `F154DD`。`B394B0` 检查快捷栏技能可用性，`B3CE50` 在指令匹配前读取持久锁。状态 63、64、65 另有连招处理。

正式目录的原生 PVF 通过 `n_string.lst` 索引 12 引用 `Skill/Skill.kor.str`。刺、跃、升的 `[explain]` 均明确允许单独使用，并标注攻击力降低。各自的 `[command key explain]` 把流心动作中的指令列为 X、C、Z。狂的说明要求先进入流心，指令为流心动作中的空格。二阶段验收需分别观察快捷栏单独释放、流心中按键和伤害变化。现有样本尚无相同角色、装备与目标的实战伤害对照。`[pre required skill]` 用于学习前置，`[command customizing]` 控制按键自定义。

## 已排除的假设

- Global 只注册快捷表、遗漏 active 表：`935120` case3 的尾部 `A70E50` 会调用 `B4EE30(currentTree)`，把 manager+160/+180 对应树复制到 active manager+120 并注册输入，不能直接补一次注册来修复。
- F102F0 是保护入口导致 gate 丢失：先前由于该地址未建立 IDA function 而无法反编译，被误当成保护入口。补建分析函数后可反编译，它是普通技能依赖同步；并非流心动作 gate。F24BA0 的体积超过 0x12000，完整反编译失败也不能据此认定为保护代码。
- B50B80 是纯刷新：它可经 B50A40 发送 CMD506，不能用作随意调用的本地刷新方法。
- 初始技能槽分配错误：原生 create-character active 技能同样先占 0..5 快捷槽，不能为绕过 Global 清理而擅改初始槽位。

## 现有现场证据及下一次采样

`_tmp/tutorial-skill-actions-20261119/skill-cache.json` 保存了男剑退出 Global 后的只读缓存：105 level1、107/108/109 level10 仍残留，46 level1。它证明退出恢复问题涉及缓存等级，但不证明战斗时动作 gate 的实时运行情况。`gate-state.json` 为稍后 job11 首阶段教程的纯 ReadProcessMemory 快照，不能冒充男剑 Global 的现场。

最小观察片段位于 `_tmp/tutorial-skill-actions-20261119/skill-action-observer.js`，供主代理纳入下一次统一部署。仅在 Global preview 生命周期、job0、当前本地 actor 中记录普通 `F14BB0` 返回前后与 `B3CE50` 指令匹配。读取 state、level、allowed、locked、command enabled、active/tree 槽归属；没有 NativeFunction、setter、保护 CALL hook、字段写入、返回值替换或桌面操作。下一次剑魂预览里普通 Z、未进入流心直接用衍生技、进入流心后再用同技能，能在同轮区分等级清零、指令竞争、gate 未调用、gate 后被覆盖与动作状态异常。

所有当前反编译证据存于 `_tmp/tutorial-skill-actions-20261119/` 的地址命名 `.c` 文件；原生 PVF、EXE 和正式数据库均未修改。
