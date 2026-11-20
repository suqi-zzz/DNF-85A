# 2026-11-19 教程怪物掉落的原生核对

用户记得首段和二阶段教程怪物不掉物品。本轮核对当前原生85A PVF及提供的85A/Linux实现，证据不支持按“教程”身份一律禁止掉落，因此没有把所有教程掉落改为零。

## 当前PVF与原生调用链

本轮只读导出在 `_tmp/tutorial-completion-20261119/native-tutorial-drop-map-audit.json`。共读取36张包含怪物表的教程地图，归属地下城3506及10000–10003；普通怪的地图行随机/指定掉落次数均为1/1，BOSS为1/1或2/1。后一个组合表示随机次数2、指定次数1，不能将二者颠倒。原始地图行在坐标/朝向之后的两个整数由原生`ScanInt`读取，再由`CMap::insert_monster`分别映射：

- `map_runtime.cpp:2247/2248`：读取两个整数（重建类型名为summon_count/respawn_delay，不能据这些名称误认真实运行含义）。
- `map_runtime.cpp:5953/5954`：映射到`_mapMonster.raw_10/raw_14`。
- `battle_field_consist_map_runtime.cpp:1506/1508`：将其赋值为`specific_drop_count_ / random_drop_count_`。

首段10000–10003和GlobalTutorial3506的DGN均未设置circulation/blood抑制；3506的`[prohibit practice] 0`不是禁止掉落。地图的随机次数不是“必掉数量”，仍须经过服务器掉落概率和候选资源表，因此普通击杀也可能结果为空。

`CParty::kill_monster`（`cparty_die_mob_runtime.cpp:359`）将CMD39的`suppress_random_drop`字段原样传给战场，不按教程ID强制设为1。`CBattle_Field::kill_monster`（`battle_field_die_mob_runtime.cpp:743`）要求敌方team100、报告抑制字段不等于1、非instance mode1，满足时调用`_MakeDropItems`。实例标志来自CMD16的request_flag（`dungeon_pvp_dispatchers.cpp:1128`），当前实机请求该值为0，不能擅自把普通教程当mode1。

`_MakeDropItems`按怪物的地图次数运行normal/specific/world等真实owner（`battle_field_die_mob_runtime.cpp:165`）。`CMonsterDrop::generateRandomItem`（`item_generator_aux_drop_runtime.cpp:1110`）对地图的random count逐次调用普通概率生成；本层没有10000–10003或3506例外。`GlobalScriptTutorial::IsGlobalTutorialDungeon`的全仓调用只在EPLP退出特例，不参与普通怪物掉落判断。

实际BOSS/普通怪物脚本名包含Tutorial，不代表服务器自动禁掉落；当前脚本、地图次数及通用生成器共同决定结果。药品教学奖励来自CMD143/serverparameter.etc单独的奖励表，不能与击杀随机掉落混为一个owner。

## 结论及限制

按本机目前提供的85A原生资源与实现，教程允许进入普通掉落路径；不能仅根据玩家记忆禁掉金币、装备或物品。此次没有修改运行库存、PVF、怪物死亡确认或生成器，也没有启动/重启游戏。这个结论针对已核的本机85A基线，不将其它年代/地区教程行为冒充当前版本证据。

另发现一个与“是否掉落”不同的原生差异：`_MakeDropItems`给normal/specific生成器的等级输入取`monster.monster_level_`（`battle_field_die_mob_runtime.cpp:202/300`）；当前模拟端`NativeTutorialMonsterDropGenerator.Generate`将玩家真实等级用于normal context及候选校验。玩家在首段升到2级或二阶段客户端临时显示85级，并不改变地图怪物的服务端等级。该差异可能影响掉落概率/候选，需独立修正并以怪物等级与玩家金币上限比例各自验证，不能拿它作“教程应零掉落”的依据。
