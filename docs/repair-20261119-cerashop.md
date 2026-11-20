# 2026-11-19 商城静态修复

商城此前 CMD64 仅读取第一个商品号，其余购买模式、收件人、时装选项和购物车都丢弃，随后固定回失败。这一轮新增独立商品目录、完整购买请求、持久余额、账本和事务回执。未启动客户端，未触碰正在运行的服务端及正式数据库。

## 当前客户端消费证据

- IDA `0x57EA40` 注册 class1/CMD64 → `0x5770C0`；`0x5770C0` 成功分支读取 gift:u8、group/goods/order/count/creature:i32，随后读取**两组** u16 数量和 itemId/addInfo 对，最后一笔再读 bonusItem/bonusCount。新 serializer 保留第二个空列表；85A Linux 恢复源码只有第一列表，直接照抄会错位。
- class0/NOTI53 注册到 `0x5AD7E0`；reader 依次读取 success:u8、CERA:i32、mileage:i32、CERA point:i32。Windows 70 参考 `CUser/SendCashData.inc` 也明确这三个字段。新通知为13字节；不照搬旧 `cerashop_transactions_runtime.cpp` 中仅5字节的残缺直接发送路径。
- CMD64 失败保留 `0:u8,0:u8,error:u16,gift:u8,group/goods/order/count/-1:i32`，已与 `ProcessError` 和当前 reader 的 u16 错误读取核对。
- 85A `npc_shop_params.cpp` 的 `DisPatcher_BuyCeraShopItem::dispatch_sig` 明确每笔先 select_type:u8、再 avatar_select:u8。完整请求还保留购买模式、收件人、1..35商品、每笔最多35个选项和35个附加选择，校验重复附加项和有界加密尾部。

## 原生商品与业务依据

- `old_data/PVF/legacy_datamanager/data_manager_init.cpp:2695` 将 `GetCeraShopGoodsName()` 设为 `Etc/NewCashShop.etc`；`CItemList::init` 首先加载此文件，再依次叠加三份 `CashShop/Sudden_Shop_*.shp`，按商品号覆盖。
- 已用唯一可运行85A VM成品二进制进一步确认：`CDataManager::init` 的 `0x813F9F1` 将 `Etc/NewCashShop.etc` 写入对象 `+0x8CD4`；getter `0x831BDB0` 返回此字段；`CItemList::init 0x8328210` 经 getter 调用 loader `0x8327D30`，随后加载三份 sudden-shop。`NewArad_CashShop.shp` 在 `0x813FA0B` 单独写 `+0xA8DC`。此次只读分析未保存/修改VM原件。
- `cash_shop_file_name_` 同处另设为 `CashShop/NewArad_CashShop.shp`，不能混淆为服务器计价表。当前 PVF 的 `NewCashShop.etc` 多种商品确实定价金币1、CERA0；这些是实际资源配置，新实现没有改价或发免费余额。
- 商品 grammar 来自 `old_data/PVF/data/item_list_pvf_lifecycle.cpp`：普通、时装、礼包、里程和服务标签分别解析；名称兼容普通字符串及9+10翻译引用，服务商品延后附加，商品限制读取当前归档，目录缓存限定于单个不可变 PVF archive。
- `etc/NewCashShop_Restrict.etc` 读取账号和角色范围、数量、事件期限及重置周期。当前 PVF 的周期为 0，按整期持久限购。后续的非零周期实现、显式重置时间和旧计数兼容策略见 [续做记录](static-repair-2026-11-19.md#周期限购与续做入口)。
- `etc/PremiumList_New.etc` 的 target-item 与 item 记录用于识别必须交给会员服务 owner 的商品，不当作普通道具入包。
- 普通道具通过现有 NativeItemFactory 与分页/堆叠检查真实交付，复活币校验原生总量100000上限。金币、胜点、CERA、里程、CERA点的余额校验、扣除、物品及限制记录与回执在一个 SQLite 事务中提交。购物车按原生逐件结果返回，成功项提交，失败项无扣款/发货。

## 接口与集成

- LocalStore 构造完成基础表后执行 `InitializeCeraSchema(db)`；钱包默认全0，未登录充值、未自动补造余额。
- `GetCeraWallet(account)`；`CreditCeraWallet(account, amount, externalReference, reason)` 为明确操作员/账务入口。充值需要可审计外部编号和原因，相同编号重放不会再次充值，编号数据冲突拒绝。
- CMD63通知 `NativeCeraPackets.Balance(store.GetCeraWallet(account))`，无需虚构 CMD63 ACK。
- CMD64 `ReadPurchase(body)` → `BuyCeraItems(account,character,template,archive,request,reference)`；reference 应由服务端会话身份+包序号形成，不能仅用商品内容哈希，否则合法重复购买会被吞。
- 按 `Lines` 返回各笔 `NativeCeraPackets.PurchaseResult`。提交后同步实际主背包变更、金币、胜点及复活币、NOTI53；若 `Replayed` 为真，不能重复发送物品增加特效。回执重放只返回当前角色状态，永不回写旧快照。
- `NativeCeraSelfTest.Run(archive,directory,templates)` 覆盖全12职业的实际PVF金币商品、余额不足、真实发货/扣除、重放不重发、变更购物车重放拒绝、可审计充值、钱包重开持久化和完整当前客户端wire布局。测试目录必须为 `_tmp` 独立目录，父代理负责串行构建和运行。

## 未完成项，不能宣称全部商城已完成

- 时装专属库存/价格选项、宠物专属 owner、会员/洗点/扩仓等直接服务、礼包展开/选择、活动奖励、赠礼及满包转邮件尚待独立owner接入。未实现类型在扣款前明确失败，不能当作普通道具塞入主背包。
- 当前 source selector 与客户端新版商城 UI 存在独立文件。尚未实证当前客户端请求的所有商品号都属于原生 selector；需要继续查 VM实际目录加载及客户端商品表入口，不能偷偷合并两个价格不同的表。
- 目前没有部署/实机验收结论。新增测试尚待主代理统一构建运行，不能以静态reader核对替代实机。

## 通用事务入口审查补正

本轮后续限定为通用钱包和事务可靠性审核，已停止新增商品服务/赠礼兼容。

- `BuyCeraItems` 在事务入口重新验证合法模式、账号/角色、收件人、购物车、空引用、选项数量和重复附加项。原实现直接调用时允许 BuyType=2，可能通过一种钱包余额检查却绕过两种合法扣款分支；网络reader虽能拦截，此漏洞仍须在业务owner封堵。
- 购买已改用主代理提供的 `LoadCharacter(db,transaction,...)`，在同一个 SQLite 写事务内读取角色及余额、发货、扣款、写账本和回执；消除先读独立事务快照、再开购买事务的跨 LocalStore 实例覆盖窗口。
- 充值入口拒绝空金额对象、非法账号及不存在账号，保留外部编号冲突检查、溢出检查和全事务回滚。
- 已新增隔离测试：非法模式/空字段拒绝且无修改、变更充值金额的幂等编号冲突、溢出充值无账本记录，以及用测试trigger强制最后回执写入失败，检查物品、余额、账本和回执均回滚。仍由主代理串行运行。
- 会话层目前以GUID+16位帧序号作为引用，长会话序号回绕可能误判旧请求；该处由主代理负责，不能把当前事务级幂等测试当作已经解决跨连接重试和序号回绕。
