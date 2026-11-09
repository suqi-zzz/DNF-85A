# 86S4A21 经验与幸运点只读核查

用户允许参考 86A21 的经验与幸运点实现。本次仅打开其 SQLite schema 和源码/压缩包条目；没有读取账号凭据或角色业务行，没有向 85A 运行库导入数据，也没有修改参考文件。

实际核查的数据库：`D:\网单\DNF\86S4A21\S4A21_CN\AUM管理组件\ServerS4A21-AUM\dist\win-x64\Data\inventory.db`。该库没有 `monster_reward_ref` 或 `charac_stat`。

| 数据 | A21 实际来源 | 能否据此确定85A数据 |
| --- | --- | --- |
| 基础怪物经验 | `Server/DfoServer/Game/Dungeon/MonsterRewardTable.cs` 的固定100项数组，一级30、85级2697、100级3575；超范围返回0 | 只能作为参考候选，没有85A原生表的来源证明 |
| 角色累计经验 | `characters.exp INTEGER DEFAULT 0` | 角色进度，不是基础怪物经验表 |
| 幸运星 | `accounts.lucky_star INTEGER DEFAULT 0` | 账号货币，不是角色掉落幸运点 |
| 赛丽亚幸运值 | `accounts.seria_luck_value INTEGER DEFAULT 0`，BoosterGage按每点5单位投影 | 独立账号系统，不能替代 `charac_stat.luck_point` |
| 角色掉落幸运点 | 未找到对应schema列或 `CLuckPoint` 实现 | 无法据此确定85A初始缺省值 |

已比对安装目录源码、`D:\网单\DNF\ServerS4A21-master.zip` 和 `AUM管理组件/latest/ServerS4A21-latest.zip` 中的同名源码条目。三者文件SHA-256一致：`c6bdbd07d5fb8fe39e34aad44406ef8efa6cabba2d79869ddcce652d4e47706b`；固定经验数组的规范化值SHA-256为 `7e6082cf82d1deca701c080543071fb71e9270fd2fb9d7587dea2fea0632b84d`。两个源码包均没有游戏数据库导出，SQL候选只有物品schema和槽扩展脚本。

85A依据仍为 `data_manager_init.cpp::set_mob_reward` 对 `monster_reward_ref(level,exp)` 的读取，以及 `db_load_charac.cpp` / `db_save_charac.cpp` 对 `charac_stat.luck_point` 的读写。新建角色INSERT没有显式设置该列，初始化由原始数据库缺省值负责。因此暂不把A21固定数组或账号幸运值当成已经确认的85A运行数据；这不妨碍继续实现结算、入包、协议和PVF更新链。

补充核对了 85A 内存对象的初始化顺序：`CUserCharacInfo` 构造函数先将内存中的 `fields_.luck_point_` 清零，但 `LoadCharac` 随后会以 `DB_LoadCharac::_getCharacStat` 查询到的 `charac_stat.luck_point` 覆盖它，保存时再由 `DB_SaveCharac` 写回数据库。因此对象构造的临时零值不能证明数据库列缺省值为零；当前源码包没有该 MySQL 表定义或初始化数据，仍不能确定新角色的持久幸运点。

机器可读核查记录：`_tmp/a21-economy-reference-inspection.json`，包含schema摘要、各源码条目hash和候选列表。
