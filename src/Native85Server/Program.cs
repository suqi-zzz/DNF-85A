using System.Buffers.Binary;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Native85Server;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "--launch-client" or "--check-runtime")
            return await PortableInstallation.RunTool(args);
        if (args.Length == 0 || args[0] is "--help" or "-h")
        {
            Console.WriteLine("Native85Server：独立 Windows 85A 主工程，不引用 A21 实现或数据。");
            Console.WriteLine("--inspect-pvf [原生PVF路径]：读取真实目录、脚本与频道定义。");
            Console.WriteLine("--verify-pvf [原生PVF路径]：校验全部原生 PVF 文件的解密与路径 CRC。");
            Console.WriteLine("--selftest-pvf-runtime [原生PVF路径]：验证隔离 PVF 替换、缓存和业务读取。");
            Console.WriteLine("--selftest [原生PVF路径]：验证协议、PVF 资源与模拟端状态机。");
            Console.WriteLine("--selftest-wire [原生PVF路径]：只验证隔离数据库内的加密协议回环。");
            Console.WriteLine("--selftest-stamina [原生PVF路径]：验证隔离账号的 85A 在线体力/幸运点分钟计时器。");
            Console.WriteLine("--selftest-equipment-wire [原生PVF路径]：验证原生PVF普通装备掉落/拾取的加密TCP路径。");
            Console.WriteLine("--selftest-town-wire [原生PVF路径]：只验证城镇加密协议链，不进入副本。");
            Console.WriteLine("--selftest-quest [原生PVF路径]：只验证任务条件、奖励与 NPC 可接任务通知。");
            Console.WriteLine("--grant-initial-quest [原生PVF路径] [账号] [角色]：显式补发该职业缺失的首个任务。");
            Console.WriteLine("--selftest-town [原生PVF路径]：只验证城镇 NPC 商店、出售与装备修理事务。");
            Console.WriteLine("--selftest-town-skills [原生PVF路径]：只验证技能拖动和技能学习事务。");
            Console.WriteLine("--selftest-object-drops [原生PVF路径]：验证特殊被动对象掉落、PVF分配与START_MAP字段。");
            Console.WriteLine("--selftest-disassembly [原生PVF路径]：验证装备分解。");
            Console.WriteLine("--selftest-pet-equipment [原生PVF路径]：验证宠物穿戴与重登。");
            Console.WriteLine("--selftest-craft [原生PVF路径]：验证图纸制作。");
            Console.WriteLine("--selftest-player-trade [原生PVF路径]：验证玩家面对面交易。");
            Console.WriteLine("--selftest-recruitment [原生PVF路径]：验证城镇队伍招募。");
            Console.WriteLine("--selftest-party-dungeon [原生PVF路径]：验证多人进图、击杀、拾取和换房。");
            Console.WriteLine("--selftest-world-chat [原生PVF路径]：验证区域、队伍聊天与密语。");
            Console.WriteLine("--selftest-private-store [原生PVF路径]：验证人偶商店交易与返邮。");
            Console.WriteLine("--selftest-guild [原生PVF路径]：验证建会、邀请与公会聊天。");
            Console.WriteLine("--selftest-friends [原生PVF路径]：验证普通好友关系与在线名单。");
            Console.WriteLine("--selftest-account-cargo [原生PVF路径]：验证账号仓库。");
            Console.WriteLine("--selftest-cargo-transport [原生PVF路径]：验证装备跨界石的资格、事务、重放与跨角色取出。");
            Console.WriteLine("--selftest-inventory [原生PVF路径]：只验证隔离角色的库存/消耗品事务。");
            Console.WriteLine("--serve [原生PVF路径] [--data-dir 目录] [--checkout-reset-hour 0..23]：启动本地服务端。");
            Console.WriteLine("--launch-client [DNF.exe 路径] [本地账号]：从同级 Run 或指定目录启动配套客户端。");
            Console.WriteLine("--check-runtime：检查本机加密组件和 SQLite，无需 PVF。");
            Console.WriteLine("--recover-tutorial-reward 原生PVF路径 账号ID 角色ID 标志：补发已确认漏发的原生教程奖励。");
            Console.WriteLine("--recover-dungeon-clears 已有85A数据库：先备份，再依据历史PVF恢复已到期结算；不启动游戏或网络监听。");
            return 0;
        }
        if (args[0] is not ("--selftest-initial-quest" or "--selftest-daily-stacks" or "--selftest-zombie-channel" or "--inspect-pvf" or "--verify-pvf" or "--selftest-pvf-runtime" or "--selftest" or "--selftest-wire" or "--selftest-stamina" or "--selftest-equipment-wire" or "--selftest-town-wire" or "--selftest-quest" or "--selftest-town" or "--selftest-town-skills" or "--selftest-services" or "--selftest-account-cargo" or "--selftest-cargo-transport" or "--selftest-friends" or "--selftest-party-routing" or "--selftest-player-drop" or "--selftest-party-seats" or "--selftest-recruitment" or "--selftest-quick-party" or "--selftest-tower-settlement" or "--selftest-death-tower" or "--selftest-member-relations" or "--selftest-dungeon-metadata" or "--selftest-map-apc" or "--selftest-despair-tower" or "--selftest-tower-apc" or "--selftest-acceleration" or "--selftest-mercenary" or "--selftest-quest-shop" or "--selftest-machine" or "--selftest-achievement" or "--selftest-growth-quest" or "--selftest-profession" or "--selftest-town-disguise" or "--selftest-clone-title" or "--selftest-title-book" or "--selftest-guild" or "--selftest-private-store" or "--selftest-party-teleport" or "--selftest-item-links" or "--selftest-world-chat" or "--selftest-party-revival" or "--selftest-party-dungeon" or "--selftest-player-trade" or "--selftest-craft" or "--selftest-creature-feed" or "--selftest-creature-name" or "--selftest-pet-equipment" or "--selftest-collection-box" or "--selftest-striker" or "--selftest-pet-compound" or "--selftest-disjoint-avatar" or "--selftest-emblem-compound" or "--selftest-avatar-emblems" or "--selftest-avatar-sockets" or "--selftest-avatar-mail" or "--selftest-avatar" or "--selftest-dungeon-mission" or "--selftest-extraction" or "--selftest-secret-shop" or "--selftest-marble-finish" or "--selftest-war-rooms" or "--selftest-war-finish" or "--selftest-war-points" or "--selftest-war-battle" or "--selftest-war-seats" or "--selftest-blood-battle" or "--selftest-blood-entry" or "--selftest-time-spiral" or "--selftest-dragon-ranking" or "--selftest-normal-hell-maps" or "--selftest-blood-settlement" or "--selftest-active-hell" or "--selftest-party-hell" or "--selftest-hell-picker" or "--selftest-party-spawns" or "--selftest-otherverse" or "--selftest-blood-route" or "--selftest-blood-waves" or "--selftest-tower-picker" or "--selftest-pvp-quest-actions" or "--selftest-town-quest-actions" or "--selftest-quest-dungeons" or "--selftest-marble-room" or "--selftest-selection-booster" or "--selftest-open-cera-package" or "--selftest-cera-package" or "--selftest-limited-avatar" or "--selftest-limited-shop" or "--selftest-dimension-rental" or "--selftest-crane" or "--selftest-vending" or "--selftest-sealed-drop" or "--selftest-kiri-cargo" or "--selftest-option-give" or "--selftest-tournament-wire" or "--selftest-escort-settlement" or "--selftest-escort-cargo" or "--selftest-escort-rooms" or "--selftest-entry-counts" or "--selftest-tournament-bracket" or "--selftest-chronicle-ticket" or "--selftest-pvp-buddies" or "--selftest-attendance-panel" or "--selftest-attendance" or "--selftest-avatar-compound" or "--selftest-creature-evolution" or "--selftest-premium-contract" or "--selftest-limit-cube" or "--selftest-lottery-pot" or "--selftest-growth-equipment" or "--selftest-expert-modifiers" or "--selftest-commission-enchant" or "--selftest-altar-gauge" or "--selftest-altar-clear" or "--selftest-altar-waves" or "--selftest-altar-room" or "--selftest-altar-entry" or "--selftest-altar-stages" or "--selftest-daily-coins" or "--selftest-daily-schedule" or "--selftest-shusia" or "--selftest-booster" or "--selftest-pvp-room-settings" or "--selftest-effect-bonuses" or "--selftest-altar-reward" or "--selftest-altar-slots" or "--selftest-altar-upgrades" or "--selftest-fair-skill-reset" or "--selftest-skill-reset" or "--selftest-combo-skills" or "--selftest-global-effects" or "--selftest-quick-pvp" or "--selftest-manual-pvp" or "--selftest-option-reset" or "--selftest-card-bind" or "--selftest-guild-roles" or "--selftest-guild-departure" or "--selftest-guild-applications" or "--selftest-guild-growth" or "--selftest-guild-messages" or "--selftest-guild-info" or "--selftest-guild-books" or "--selftest-guild-attendance" or "--selftest-guild-community" or "--selftest-guild-roster" or "--selftest-capacity-ticket" or "--selftest-character-link" or "--selftest-npc-gift" or "--selftest-rename" or "--selftest-equipment-set" or "--selftest-item-dictionary" or "--selftest-bead" or "--selftest-disassembly" or "--selftest-object-drops" or "--selftest-inventory" or "--serve" or "--recover-tutorial-reward" or "--recover-dungeon-clears" or "--grant-initial-quest"))
        {
            Console.Error.WriteLine("未知命令；请使用 --help。不会回退启动旧 A21 实验端。");
            return 2;
        }
        try
        {
            if (args[0] == "--recover-dungeon-clears")
            {
                if (args.Length != 2) throw new InvalidDataException("结算恢复须明确指定已有85A数据库路径。");
                var backup = LocalStore.BackupBeforeDungeonRecovery(args[1]);
                var recovery = backup.Pending == 0 ? new NativeDungeonRecoveryResult([], [])
                    : new NativeDungeonRecovery(new LocalStore(Path.GetFullPath(args[1])))
                        .RecoverDue(includedRoundVersions: backup.PendingRoundVersions);
                Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {
                    backup = backup.Path, pending = backup.Pending,
                    advanced = recovery.CardCommits.Count,
                    paid = recovery.Rounds.Count(round => round.Payout?.Applied == true),
                    rounds = recovery.Rounds.Select(round => new { runId = round.RunId, phase = round.Phase, settled = round.Settled }),
                    errors = recovery.Failures
                }));
                return recovery.Failures.Count == 0 ? 0 : 1;
            }
            int optionStart = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? 2 : 1;
            string path = args[0] == "--serve" && optionStart == 1
                ? PortableInstallation.FindArchive() ?? throw new FileNotFoundException("未找到 Script.pvf。请检查同级 Run 或 Server/Data/Pvf。")
                : args.Length > 1 ? Path.GetFullPath(args[1]) : DefaultArchive();
            using var archive = new NativePvfArchive(path);
            var channels = args[0] is "--inspect-pvf" or "--selftest" ? ChannelCatalog.Load(archive) : LocalChannelTable.Channels;
            Console.WriteLine($"原生 PVF：{path}");
            Console.WriteLine($"GUID={archive.Guid} version={archive.Version} files={archive.Entries.Count} bytes={archive.Length}");
            foreach (var group in channels.GroupBy(c => c.ServerGroup))
                Console.WriteLine($"服务器组 {group.Key}：{group.Count()} 个频道");
            foreach (var channel in channels.Where(c => c.ServerGroup == 1).Take(5))
                Console.WriteLine($"频道 {channel.ChannelId}：{channel.NameKey}，环境={channel.Environment}，地下城组={channel.DungeonGroup}");
            if (args[0] == "--verify-pvf")
            {
                int verified = archive.VerifyAllEntries();
                Console.WriteLine($"PVF_VERIFY：全部 {verified:N0} 个条目通过原生文件 CRC 校验。");
            }
            if (args[0] == "--selftest-pvf-runtime")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativePvfRuntimeSelfTest.Run(archive, Path.Combine(workspace.Root, "pvf-runtime"));
                workspace.Complete();
            }
            if (args[0] == "--selftest-wire")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var channel = ChannelCatalog.Enabled(archive).Single(value =>
                    value.ServerGroup == ChannelCatalog.ActiveServerGroup && value.ChannelId == 11);
                Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(workspace.Root, "wire"), templates, channel)
                    .GetAwaiter().GetResult();
                Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(workspace.Root, "wire-pvp-skill-tree"),
                    templates, channel with { Environment = 14 }, questActionGateOnly: true).GetAwaiter().GetResult();
                Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(workspace.Root, "wire-pvp-ordinary"),
                    templates, channel with { Environment = 13 }, questActionGateOnly: true).GetAwaiter().GetResult();
                Verification.NativeNetworkDungeonReturnSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-dungeon-return"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeNetworkGlobalTutorialSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-global-tutorial"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeEquipmentUseWireSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-equipment-use"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeGlobalOverlayMutationSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-global-overlay"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeCharacterOptionWireSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-character-options"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeOpeningQuestWireSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-opening-quests"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeTownDirectionWireSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-town-direction"), templates, channel).GetAwaiter().GetResult();
                workspace.Complete();
                Console.WriteLine("NATIVE85_WIRE_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-stamina")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var channel = ChannelCatalog.Enabled(archive).Single(value =>
                    value.ServerGroup == ChannelCatalog.ActiveServerGroup && value.ChannelId == 11);
                Verification.NativeNetworkRecoverySelfTest.RunStaminaTimer(archive,
                    Path.Combine(workspace.Root, "stamina-timer"), templates, channel).GetAwaiter().GetResult();
                workspace.Complete();
            }
            if (args[0] == "--selftest-equipment-wire")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var channel = ChannelCatalog.Enabled(archive).Single(value =>
                    value.ServerGroup == ChannelCatalog.ActiveServerGroup && value.ChannelId == 11);
                await Verification.NativeNetworkEquipmentPickupSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "wire-equipment-pickup"), templates, channel);
                workspace.Complete();
                Console.WriteLine("NATIVE85_EQUIPMENT_WIRE_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-town-wire")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var channel = ChannelCatalog.Enabled(archive).Single(value =>
                    value.ServerGroup == ChannelCatalog.ActiveServerGroup && value.ChannelId == 11);
                Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(workspace.Root, "town-wire"),
                    templates, channel, townOnly: true).GetAwaiter().GetResult();
                Verification.NativeNetworkRecoverySelfTest.RunNpcCashPurchase(archive,
                    Path.Combine(workspace.Root, "npc-cash-purchase"), templates, channel).GetAwaiter().GetResult();
                Verification.NativeNetworkRecoverySelfTest.RunLimitedNpcPurchase(archive,
                    Path.Combine(workspace.Root, "limited-npc-purchase"), templates[0], channel).GetAwaiter().GetResult();
                Verification.NativeEquipmentUpgradeWireSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "equipment-upgrade-wire"), templates, channel).GetAwaiter().GetResult();
                workspace.Complete();
                Console.WriteLine("NATIVE85_TOWN_WIRE_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-inventory")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                await Verification.NativeLevelTicketSelfTest.Run(archive,Path.Combine(workspace.Root,"level-tickets"));
                await Verification.NativeInventorySelfTest.Mileage(archive,Path.Combine(workspace.Root,"mileage"));
                Verification.NativeInventorySelfTest.Run(archive, Path.Combine(workspace.Root, "inventory"), templates[11]);
                Verification.NativeDungeonSelfTest.VerifyClearStore(archive,Path.Combine(workspace.Root,"clear-store"),templates[0]);
                await Verification.NativePeriodExperienceSelfTest.Run(archive, Path.Combine(workspace.Root, "period-item"));
                await Verification.NativeRevivalPotionSelfTest.Run(archive,Path.Combine(workspace.Root,"revival-item"));
                workspace.Complete();
                Console.WriteLine("NATIVE85_INVENTORY_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-quest")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var questCatalog = NativeQuestCatalog.Load(archive);
                Verification.NativeQuestSelfTest.Run(archive, Path.Combine(workspace.Root, "quest"),
                    templates, questCatalog);
                Verification.NativeInitialQuestSelfTest.Run(archive, Path.Combine(workspace.Root, "initial-quest"),
                    templates, questCatalog);
                workspace.Complete();
                Console.WriteLine("NATIVE85_QUEST_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-town")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                Verification.NativeTownEconomySelfTest.Run(archive,
                    Path.Combine(workspace.Root, "town"), templates);
                await Verification.NativeEquipmentUpgradeSelfTest.Run(archive,
                    Path.Combine(workspace.Root, "equipment-upgrade"), templates);
                workspace.Complete();
                Console.WriteLine("NATIVE85_TOWN_SELFTEST：通过。");
            }
            if (args[0] is "--selftest-despair-tower" or "--selftest-tower-apc")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDespairTowerSelfTest.Run(archive, workspace.Root, namedFloor: args[0] == "--selftest-tower-apc");
                workspace.Complete();
            }
            if (args[0] is "--selftest-death-tower" or "--selftest-tower-settlement")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDeathTowerWireSelfTest.Run(archive, workspace.Root, args[0] == "--selftest-tower-settlement");
                workspace.Complete();
            }
            if (args[0] == "--selftest-member-relations")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeMemberRelationsSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-dungeon-metadata")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-map-apc")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeMapAiCharacterSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-quick-party")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeRecruitmentSelfTest.Run(archive, workspace.Root, quickPartyTest: true);
                workspace.Complete();
            }
            if (args[0] == "--selftest-collection-box")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCollectionBoxSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-striker")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeStrikerSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-pet-compound")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCreatureCompoundSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-disjoint-avatar")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAvatarEmblemSelfTest.Disassemble(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-emblem-compound")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAvatarEmblemSelfTest.Combine(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-avatar-emblems")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAvatarEmblemSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-avatar-sockets")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAvatarSocketSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-avatar" or "--selftest-avatar-mail")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAvatarSelfTest.Run(archive, workspace.Root, args[0] == "--selftest-avatar-mail");
                workspace.Complete();
            }
            if (args[0] == "--selftest-dungeon-mission")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDungeonMissionSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-extraction")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeExtractionSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-secret-shop")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeSecretShopSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-war-rooms" or "--selftest-war-seats" or "--selftest-war-battle" or "--selftest-war-points" or "--selftest-war-finish")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeWarRoomSelfTest.Run(archive, workspace.Root, args[0] != "--selftest-war-rooms", args[0] is "--selftest-war-battle" or "--selftest-war-points" or "--selftest-war-finish",args[0] == "--selftest-war-points",args[0] == "--selftest-war-finish");
                workspace.Complete();
            }
            if (args[0] is "--selftest-normal-hell-maps" or "--selftest-blood-entry" or "--selftest-blood-battle" or "--selftest-active-hell")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeOrdinaryHellMapSelfTest.Run(archive, workspace.Root,args[0] is "--selftest-blood-entry" or "--selftest-blood-battle",args[0] == "--selftest-blood-battle",args[0] == "--selftest-active-hell");
                workspace.Complete();
            }
            if (args[0]=="--selftest-dragon-ranking")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeOrdinaryHellMapSelfTest.DragonRanking(archive,workspace.Root);
                workspace.Complete();
            }
            if(args[0]=="--selftest-time-spiral")
            {
                using var workspace=new Verification.NativeSelfTestWorkspace();
                await Verification.NativeTimeSpiralSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-party-hell")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.PartyHell(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-hell-picker")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.HellQuestPicker(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-party-spawns")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.PartySpawns(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-otherverse")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.Dimensions(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-blood-route" or "--selftest-blood-settlement")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.BloodRooms(archive,workspace.Root,args[0] == "--selftest-blood-settlement");
                workspace.Complete();
            }
            if (args[0] == "--selftest-blood-waves")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.BloodWaves(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-tower-picker")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDungeonMetadataSelfTest.TowerPicker(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-town-quest-actions" or "--selftest-pvp-quest-actions")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeQuestDungeonSelfTest.TownActions(archive,workspace.Root,args[0] == "--selftest-pvp-quest-actions");
                workspace.Complete();
            }
            if (args[0] == "--selftest-quest-dungeons")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeQuestDungeonSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-marble-room" or "--selftest-marble-finish")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeMarbleSelfTest.Run(archive,workspace.Root,args[0]=="--selftest-marble-finish");
                workspace.Complete();
            }
            if (args[0] is "--selftest-open-cera-package" or "--selftest-selection-booster")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeLimitedShopSelfTest.OpenBox(archive,workspace.Root,args[0] == "--selftest-selection-booster");
                workspace.Complete();
            }
            if (args[0] == "--selftest-cera-package")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeLimitedShopSelfTest.Packages(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-limited-avatar")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeLimitedShopSelfTest.Avatars(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-limited-shop")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeLimitedShopSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-dimension-rental")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeRentalSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-crane")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeVendingSelfTest.Crane(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-vending")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeVendingSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-sealed-drop")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeNetworkEquipmentPickupSelfTest.IndependentSealed(archive,Path.Combine(workspace.Root,"independent"));
                Verification.NativeMonsterGroundPickupSelfTest.SealedDrop(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-kiri-cargo")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDailyScheduleSelfTest.KiriCargo(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-option-give")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeOptionResetSelfTest.FirstRoll(archive,workspace.Root);
                await Verification.NativeUnsealScrollSelfTest.Run(archive,Path.Combine(workspace.Root,"scrolls"));
                workspace.Complete();
            }
            if (args[0] == "--selftest-tournament-wire")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeTournamentSelfTest.Wire(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-escort-cargo" or "--selftest-escort-settlement")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeTournamentSelfTest.EscortCargo(archive,workspace.Root,args[0]=="--selftest-escort-settlement");
                workspace.Complete();
            }
            if (args[0] == "--selftest-escort-rooms")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeTournamentSelfTest.EscortRooms(archive,workspace.Root);
                await Verification.NativeTournamentSelfTest.EscortEntry(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-entry-counts")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeTournamentSelfTest.EntryCounts(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-tournament-bracket")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeTournamentSelfTest.Brackets(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-chronicle-ticket")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeGrowthEquipmentSelfTest.Ticket(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-pvp-buddies")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeManualPvpSelfTest.Buddies(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-attendance-panel")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDailyScheduleSelfTest.AttendancePanel(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-attendance")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeDailyScheduleSelfTest.Attendance(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-avatar-compound")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAvatarSelfTest.Compound(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-creature-evolution")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCreatureNameSelfTest.VerifyEvolution(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-premium-contract")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeCeraSelfTest.VerifyContracts(archive, workspace.Root);
                await Verification.NativeAwakeningContractSelfTest.Run(archive,Path.Combine(workspace.Root,"awakening"));
                await Verification.NativeGrowthContractSelfTest.Run(archive,Path.Combine(workspace.Root,"growth"));
                workspace.Complete();
            }
            if (args[0] == "--selftest-limit-cube")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeLimitCubeSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-lottery-pot")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeLotteryPotSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-growth-equipment")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeGrowthEquipmentSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-commission-enchant" or "--selftest-expert-modifiers")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCommissionEnchantSelfTest.Run(archive, workspace.Root, args[0] == "--selftest-expert-modifiers");
                workspace.Complete();
            }
            if (args[0] is "--selftest-altar-gauge" or "--selftest-altar-clear" or "--selftest-altar-waves" or "--selftest-altar-room" or "--selftest-altar-entry")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAltarEntrySelfTest.Run(archive, workspace.Root, args[0] == "--selftest-altar-room", args[0] == "--selftest-altar-waves", args[0] == "--selftest-altar-clear", args[0] == "--selftest-altar-gauge");
                workspace.Complete();
            }
            if (args[0] == "--selftest-altar-stages")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeAltarStageSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-daily-schedule")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDailyScheduleSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-daily-coins")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDailyCoinSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-shusia")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeShusiaSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-booster")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeBoosterSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-pvp-room-settings")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeManualPvpSelfTest.ChangeSettings(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-effect-bonuses")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeVendingSelfTest.EffectBonuses(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-altar-reward")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAltarEntrySelfTest.Reward(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-altar-slots")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAltarEntrySelfTest.Slots(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-altar-upgrades")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAltarEntrySelfTest.Upgrades(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-fair-skill-reset")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeComboSkillSelfTest.Fair(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-skill-reset")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeComboSkillSelfTest.Reset(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-combo-skills")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeComboSkillSelfTest.Run(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-global-effects")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeVendingSelfTest.GlobalEffects(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-daily-stacks")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDailyScheduleSelfTest.RefillStacks(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-initial-quest")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var quests = NativeQuestCatalog.Load(archive);
                Verification.NativeInitialQuestSelfTest.Run(archive, workspace.Root, templates, quests);
                workspace.Complete();
            }
            if (args[0] == "--selftest-zombie-channel")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeChannelReadinessSelfTest.Zombie(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-quick-pvp")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeManualPvpSelfTest.QuickRooms(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-manual-pvp")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeManualPvpSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-option-reset")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeOptionResetSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-card-bind")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCardBindSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-guild-roles" or "--selftest-guild-departure" or "--selftest-guild-applications" or "--selftest-guild-growth" or "--selftest-guild-messages" or "--selftest-guild-info" or "--selftest-guild-books" or "--selftest-guild-attendance" or "--selftest-guild-community" or "--selftest-guild-roster")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeGuildCommunitySelfTest.Run(archive, workspace.Root, args[0] == "--selftest-guild-roster", args[0] == "--selftest-guild-growth", args[0] == "--selftest-guild-applications", args[0] == "--selftest-guild-departure", args[0] == "--selftest-guild-roles", args[0] == "--selftest-guild-attendance", args[0] == "--selftest-guild-books", args[0] == "--selftest-guild-info", args[0] == "--selftest-guild-messages");
                workspace.Complete();
            }
            if (args[0] == "--selftest-capacity-ticket")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCapacityTicketSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-character-link")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCharacterLinkSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-npc-gift")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeNpcGiftSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-rename")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCharacterRenameSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-equipment-set")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeEquipmentSetSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-item-dictionary")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeItemDictionarySelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-bead")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeBeadSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-disassembly")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeDisassemblySelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-creature-name" or "--selftest-creature-feed")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCreatureNameSelfTest.Run(archive, workspace.Root, args[0] == "--selftest-creature-feed");
                workspace.Complete();
            }
            if (args[0] == "--selftest-pet-equipment")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativePetEquipmentSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-craft")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCraftSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-player-trade")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativePlayerTradeSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-acceleration")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAccelerationSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-mercenary")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeMercenarySelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-quest-shop")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeQuestShopSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-machine")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeMachineSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-achievement")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAchievementSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-growth-quest")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeGrowthQuestSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-profession")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeProfessionSelfTest.Run(archive, workspace.Root);
                await Verification.NativeScrollCraftSelfTest.Run(archive,Path.Combine(workspace.Root,"scroll-craft"));
                workspace.Complete();
            }
            if (args[0] == "--selftest-town-disguise")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeTitleBookSelfTest.Disguise(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-clone-title")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeTitleBookSelfTest.Clone(archive,workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-title-book")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeTitleBookSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-guild")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeGuildSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-private-store")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativePrivateStoreSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] is "--selftest-party-routing" or "--selftest-player-drop" or "--selftest-party-seats" or "--selftest-recruitment" or "--selftest-party-revival" or "--selftest-party-dungeon" or "--selftest-party-teleport" or "--selftest-item-links" or "--selftest-world-chat")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeRecruitmentSelfTest.Run(archive, workspace.Root, args[0] == "--selftest-party-dungeon", args[0] == "--selftest-world-chat", seatTest: args[0] == "--selftest-party-seats", playerDropTest: args[0] == "--selftest-player-drop", routingTest: args[0] == "--selftest-party-routing", linkTest: args[0] == "--selftest-item-links", teleportTest: args[0] == "--selftest-party-teleport", revivalTest: args[0] == "--selftest-party-revival");
                workspace.Complete();
            }
            if (args[0] == "--selftest-friends")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeFriendsSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-account-cargo")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeAccountCargoSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-cargo-transport")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                await Verification.NativeCargoTransportSelfTest.Run(archive, workspace.Root);
                workspace.Complete();
            }
            if (args[0] == "--selftest-services")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                var channel = ChannelCatalog.Enabled(archive).First(value => value.ChannelId == 11);
                Verification.NativeMailSelfTest.Run(archive, Path.Combine(workspace.Root, "mail"), templates);
                Verification.NativeCeraSelfTest.Run(archive, Path.Combine(workspace.Root, "cera"), templates);
                await Verification.NativeTownSlotWireSelfTest.Run(archive, Path.Combine(workspace.Root, "town-slots"), templates, channel);
                workspace.Complete();
                Console.WriteLine("NATIVE85_SERVICES_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-town-skills")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                var templates = CharacterTemplates.Load(archive);
                Verification.NativeSkillSelfTest.Run(archive, Path.Combine(workspace.Root, "skill-slots"), templates);
                Verification.NativeSkillBuySelfTest.Run(archive, Path.Combine(workspace.Root, "skill-learning"), templates);
                workspace.Complete();
                Console.WriteLine("NATIVE85_TOWN_SKILLS_SELFTEST：通过。");
            }
            if (args[0] == "--selftest-object-drops")
            {
                using var workspace = new Verification.NativeSelfTestWorkspace();
                Verification.NativeObjectDropSelfTest.Run(archive);
                workspace.Complete();
                Console.WriteLine("NATIVE85_OBJECT_DROP_SELFTEST：通过。");
            }
            if (args[0] == "--selftest") SelfTest(archive, channels);
            if (args[0] == "--recover-tutorial-reward")
            {
                if (args.Length != 5 || !int.TryParse(args[2], out int owner) || !int.TryParse(args[3], out int characterId)
                    || !uint.TryParse(args[4], out uint flag)) throw new InvalidDataException("补发参数无效。");
                var rewards = NativeTutorialRewards.Load(archive);
                if (rewards.ForFlag(flag).Count == 0) throw new InvalidDataException("该标志没有原生教程奖励配置。");
                string data = Directory.GetParent(Path.GetDirectoryName(path)!)!.FullName;
                var store = new LocalStore(Path.Combine(data, "native85.db"));
                var character = store.Characters(owner).SingleOrDefault(item => item.Id == characterId)
                    ?? throw new InvalidDataException("补发角色归属不符。");
                var templates = CharacterTemplates.Load(archive);
                _ = store.LoadCharacter(owner, characterId, templates[character.Job], archive);
                var recovered = store.SetTutorialFlag(owner, characterId, flag, rewards, 1, true);
                Console.WriteLine($"TUTORIAL_REWARD_RECOVERED account={owner} character={characterId} flag={flag} slots={recovered.RewardItems?.Count ?? 0}");
            }
            if (args[0] == "--grant-initial-quest")
            {
                if (args.Length != 4 || !int.TryParse(args[2], out int owner) || !int.TryParse(args[3], out int characterId))
                    throw new InvalidDataException("首任务补发参数无效：--grant-initial-quest <PVF> <账号> <角色>。");
                string data = Directory.GetParent(Path.GetDirectoryName(path)!)!.FullName;
                var store = new LocalStore(Path.Combine(data, "native85.db"));
                var character = store.Characters(owner).SingleOrDefault(item => item.Id == characterId)
                    ?? throw new InvalidDataException("补发角色归属不符。");
                var templates = CharacterTemplates.Load(archive);
                var quests = NativeQuestCatalog.Load(archive);
                var granted = store.GrantInitialQuestIfMissing(owner, characterId, templates[character.Job],
                    archive, quests, NativeInitialQuestCatalog.For(quests))
                    ?? throw new InvalidDataException("该角色当前不需要补发首任务（已有任务、已完成或仍在教程内）。");
                Console.WriteLine($"INITIAL_QUEST_GRANTED account={owner} character={characterId} quest={granted.QuestId} slot={granted.Slot} trigger={granted.Trigger}");
            }
            if (args[0] == "--serve")
            {
                int? checkoutResetHour = null;
                string? dataDirectory = null;
                for (int i = optionStart; i < args.Length; i += 2)
                {
                    if (i + 1 >= args.Length) throw new ArgumentException($"缺少 {args[i]} 的参数。");
                    if (args[i] == "--data-dir" && dataDirectory == null)
                        dataDirectory = Path.GetFullPath(args[i + 1]);
                    else if (args[i] == "--checkout-reset-hour" && checkoutResetHour == null)
                    {
                        if (!int.TryParse(args[i + 1], System.Globalization.NumberStyles.None,
                            System.Globalization.CultureInfo.InvariantCulture, out int hour) || hour is < 0 or > 23)
                            throw new InvalidDataException("周期限购重置小时必须为 0 到 23 的整数。");
                        checkoutResetHour = hour;
                    }
                    else throw new ArgumentException($"启动参数无效或重复：{args[i]}");
                }
                PortableInstallation.CheckCipher();
                string data = dataDirectory ?? (optionStart == 1 ? PortableInstallation.ServerData
                    : Directory.GetParent(Path.GetDirectoryName(path)!)?.FullName ?? Path.GetDirectoryName(path)!);
                Directory.CreateDirectory(data);
                string logs = Path.Combine(Directory.GetParent(data)?.FullName ?? data, "logs"); Directory.CreateDirectory(logs);
                await using var log = new StreamWriter(Path.Combine(logs, "server.log"), false, new UTF8Encoding(false)) { AutoFlush = true };
                var stunEndpoints = NativeChannelSchedule.Load(data).StunEndpoints;
                await using var stun = stunEndpoints.Count == 0 ? null : new NativeStunService(stunEndpoints);
                await using var host = new ServerHost(archive, data, log, checkoutResetHour: checkoutResetHour) { Stun = stun };
                archive.Dispose(); // runtime owns immutable generations; release the original path for PVF editors
                using var cancellation = new CancellationTokenSource();
                Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
                Console.WriteLine($"存档目录：{data}");
                Console.WriteLine($"服务端日志：{Path.Combine(logs, "server.log")}。按 Ctrl+C 停止。");
                try { await host.Run(cancellation.Token); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            }
            return 0;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or SqliteException
            or System.Net.Sockets.SocketException or DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            Console.Error.WriteLine(args[0] == "--selftest" ? e.ToString() : e.Message);
            return 1;
        }
    }

    private static string DefaultArchive()
    {
        if (PortableInstallation.FindArchive() is { } portable) return portable;
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, "runtime85", "Data", "Pvf", "Script.pvf");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("未找到 Script.pvf。请将完整客户端放在 Server 同级的 Run，或提供原生 85A PVF 路径。");
    }

    private static void SelfTest(NativePvfArchive archive, IReadOnlyList<ChannelDefinition> channels)
    {
        void Require(bool result, string name)
        {
            if (!result) throw new InvalidDataException($"自测失败：{name}");
            Console.WriteLine($"PASS {name}");
        }
        var bytes = new byte[13]; bytes[0] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1), (ushort)CommandType.ENUM_CMDPACKET_CREATE_CHARACTER);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(3), 13);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(11), 7);
        var header = ClientPacketHeader.Read(bytes);
        Require(header.Type == 5 && header.Sequence == 7 && header.Length == 13, "独立 85A C2S 包头");
        bool rejected = false;
        try { ClientPacketHeader.Read(bytes.AsSpan(0, 12)); } catch (InvalidDataException) { rejected = true; }
        Require(rejected, "拒绝截断包头");
        Require(archive.Entries.Count > 0 && archive.Entries.ContainsKey("stringtable.bin"), "读取原生 PVF 目录与字符串表");
        Require(archive.Tokens("etc/channel_info.etc").Count > 0, "读取原生频道编译脚本");
        var uidAllocator = new WorldUidAllocator();
        using (var firstUid = uidAllocator.Allocate())
        using (var secondUid = uidAllocator.Allocate())
        {
            Require(firstUid.Id == 1 && secondUid.Id == 2,
                "世界 UID 独立于账号 ID 并按频道会话分配");
            secondUid.Dispose();
            using var reusedUid = uidAllocator.Allocate();
            Require(reusedUid.Id == 2, "游戏会话关闭后归还世界 UID");
        }
        Require(channels.Any(c => c.ServerGroup == 1 && c.ChannelId == 11 && c.NameKey == "channel_info_cname_11"), "频道定义来自真实 85A 资源");
        Require(channels.All(c => c.Modifiers.Count == 10), "频道行字段完整");
        var localChannels = channels.Where(c => c.ServerGroup == 1).ToArray();
        Require(localChannels.Length == 31 && localChannels.Any(c => c.ChannelId == 1 && c.Environment == 11)
            && new[] { 6, 7 }.All(id => localChannels.Any(c => c.ChannelId == id && c.Environment == 3)),
            "本地服务器组包含死亡峡谷与全部交易频道");
        Require(channels.Count == 98 && channels.Select(c => c.Port).Distinct().Count() == 98
            && channels.All(c => c.Port is > 7001 and <= 65535 && ChannelCatalog.GroupName(c.ServerGroup).Length < 20)
            && channels.Any(c => c.ServerGroup == 3 && c.ChannelId == 52 && c.Environment == 13),
            "三个服务器组全部 98 频道及 PvP 端口无冲突");
        var enabledChannels = LocalChannelTable.Channels;
        string enabledScript = Encoding.ASCII.GetString(LocalChannelTable.Script);
        Require(enabledChannels.Count == 23 && enabledChannels.Any(c=>c.ChannelId==186 && c.Environment==19)
            && enabledChannels.Any(c=>c.ChannelId==161 && c.Environment==16 && c.Port==30161)
            && enabledChannels.All(channel => channel.ChannelId != 10) && enabledChannels.All(channel => channel.ServerGroup == 3)
            && enabledScript.Contains("[server]\n3\n") && !enabledScript.Contains("[server]\n1\n")
            && !enabledScript.Contains("[server]\n2\n"), "运行频道和脚本只发布真实希罗克大区");
        var templates = CharacterTemplates.Load(archive);
        Verification.NativeStackableUseCatalogSelfTest.Run(archive);
        Require(templates.Count == 12 && templates[0].StartingItems.Count == 3, "12 职业与初始装备来自原生 PVF");
        var emoticons = NativeChatEmoticonCatalog.Load(archive);
        var emptyEmoticons = new byte[NativeChatEmoticonPackets.ConfigurationBytes];
        var defaultEmoticons = emoticons.Recalculate(emptyEmoticons);
        var defaultEmoticonRows = NativeChatEmoticonPackets.ReadConfiguration(defaultEmoticons.Configuration);
        Require(emoticons.Entries.Count == 36
            && defaultEmoticons.Changed
            && defaultEmoticonRows.Skip(18).Select(row => row.IconId).SequenceEqual(new ushort[] { 42, 43, 44, 45, 46, 47 })
            && NativeChatEmoticonPackets.Notification(defaultEmoticons.Configuration).Length == 194,
            "快捷表情从原生 ChatEmoticon.lst/.emo 加载并按 24 槽、528 字节和 NOTI411 布局重算");
        using (var emoticonRequest = new PacketWriter())
        {
            emoticonRequest.U16(1); emoticonRequest.U16(18); emoticonRequest.I32(3); emoticonRequest.Bytes("Hi!"u8.ToArray());
            byte[] fields = emoticonRequest.ToArray();
            var changes = NativeChatEmoticonPackets.ReadChange(fields
                .Concat(Enumerable.Repeat((byte)0xA5, 3)).ToArray());
            byte[] customized = NativeChatEmoticonPackets.ApplyChange(defaultEmoticons.Configuration, changes);
            var recalc = emoticons.Recalculate(customized);
            var row = NativeChatEmoticonPackets.ReadConfiguration(recalc.Configuration)[18];
            Require(changes.Length == 1 && row.IconId == 42 && row.Text.AsSpan(0, 4).SequenceEqual(new byte[] { (byte)'H', (byte)'i', (byte)'!', 0 })
                && !recalc.Changed,
                "CMD470 仅写槽位文本，保留图标 ID；原生 level 表情重算保留已配文本");
            rejected = false;
            try { NativeChatEmoticonPackets.ReadChange(fields.Concat(Enumerable.Repeat((byte)0xA5, 19)).ToArray()); }
            catch (InvalidDataException) { rejected = true; }
            Require(rejected, "CMD470 cipher rounding that leaves more than 15 tail bytes is rejected");
        }
        byte[] femaleLevelThree = NativeCharacterInitialData.UnadvancedStatBytes(templates[11], 3);
        byte[] femaleLevelFifty = NativeCharacterInitialData.UnadvancedStatBytes(templates[11], 50);
        Require(BinaryPrimitives.ReadUInt32LittleEndian(femaleLevelThree) == 2500
            && BinaryPrimitives.ReadUInt16LittleEndian(femaleLevelThree.AsSpan(8)) == 162
            && BinaryPrimitives.ReadUInt32LittleEndian(femaleLevelFifty) == 21300
            && BinaryPrimitives.ReadUInt16LittleEndian(femaleLevelFifty.AsSpan(8)) == 2324,
            "原生成长按已舍入的0x52整数记录逐级相加，跨等级边界保持未转职角色成长");
        var slayerTutorial = NativeTutorial.Load(archive, 11);
        var rankRules = NativeDungeonRankRules.Load(archive);
        Require(rankRules.Grades.Take(8).SequenceEqual(new[] { 99, 90, 80, 60, 50, 30, 20, 10 })
            && rankRules.GradeScore(98) == 90 && rankRules.GradeOrdinal(98) == 1
            && rankRules.GradeScore(9) == 0 && rankRules.GradeOrdinal(9) == 8
            && rankRules.AverageTime(1, 1, 0) == 139000 && rankRules.AverageTime(1, 2, 1) == 105000
            && rankRules.AverageColumns(1, 1).Count == 5 && rankRules.TimeBonus(139000, 124000) == 0,
            "原生PVF结算阈值分数、评级序号、队伍/难度平均时间与原始时间奖励表分别读取");
        var tutorialInfo = NativeTutorialInfo.Load(archive, 11);
        var questDialogs = NativeQuestDialogCatalog.Load(archive);
        Require(slayerTutorial.DungeonId == 10003
            && slayerTutorial.MinimumRequiredLevel == 1
            && slayerTutorial.BasisLevel == 1
            && Math.Abs(slayerTutorial.ExperienceIncreasingPoint - 0.1f) < 0.0001f
            && slayerTutorial.NoFatigue
            && slayerTutorial.ChampionValues.SequenceEqual(new[] { 0, 0, 0, 0, 0 })
            && slayerTutorial.Width == 8
            && slayerTutorial.StartX == 0 && slayerTutorial.BossX == 7
            && slayerTutorial.Monsters[61022].Select(x => x.Id).SequenceEqual(new[] { 62246, 62246, 62525 })
            && slayerTutorial.Monsters[61022].Select(x => x.Team).SequenceEqual(new byte[] { 100, 100, 0 })
            && slayerTutorial.Monsters[61028].Count(x => x.Team == 100 && x.Kind == 3) == 1
            && slayerTutorial.Monsters.Count == 8,
            "女剑教程八个房间、怪物阵营与 Boss 分类完整来自原生 PVF");
        Require(tutorialInfo.Says.Select(s => s.TextKey).SequenceEqual(new[]
                {
                    "tutorial_atswordman_01", "tutorial_atswordman_02",
                    "tutorial_atswordman_03", "tutorial_atswordman_04",
                    "tutorial_atswordman_05", "tutorial_atswordman_06",
                    "tutorial_atswordman_07"
                })
            && tutorialInfo.Says.Select(s => s.Trigger).SequenceEqual(new[] { 0, 0, 2, 1042, 1043, 0, 0 })
            && tutorialInfo.Says.All(s => s.StringType == 4),
            "女剑首轮教程七条 [say] 对话来自 etc/tutorialinfo.etc");
        Require(slayerTutorial.PathGateObjectIds.SequenceEqual(Enumerable.Range(361, 10))
            && slayerTutorial.Geometry[61022].PathGatePositions.SequenceEqual(
                new[] { 15, 238, 908, 223, 458, 864, 205, 604 })
            && slayerTutorial.Geometry.Values.All(g => g.PathGatePositions.Length == 8
                && g.PathGateRecognizeRanges.Length == 8),
            "女剑教程路径门对象、位置和识别范围均来自原生 PVF");
        var gentStory = questDialogs.Dialogs.Single(dialog => dialog.QuestId == 4228);
        var slayerQuest = questDialogs.Dialogs.Single(dialog => dialog.QuestId == 4637);
        Require(questDialogs.Dialogs.Count == 159
            && gentStory.Raw00 == 0 && gentStory.Raw08 == 10003
            && slayerQuest.Raw00 == 1 && slayerQuest.Raw08 == 130
            && gentStory.Text == "nam_event_101",
            "全量 3,429 个原生 quest 中 159 条对话按 pair-string 格式读取，任务 4637 不匹配教程地下城");
        Require(templates[0].InitialStats["[HP MAX]"] == 180, "剑士初始 HP 使用原生资源");
        Require(templates[0].StatBytes.Length == 82 && BinaryPrimitives.ReadUInt32LittleEndian(templates[0].StatBytes) == 1800
            && BinaryPrimitives.ReadUInt16LittleEndian(templates[0].StatBytes.AsSpan(8)) == 75
            && BinaryPrimitives.ReadInt16LittleEndian(templates[0].StatBytes.AsSpan(22)) == -200,
            "原版 0x52 属性结构使用十分位整数与有符号抗性");
        Require(templates[11].Skills.Any(x => x.Id == 38 && x.Level == 1)
            && templates[11].Town.Id == 17 && templates[11].Town.GateArea == 3,
            "女剑初始技能与圣者之鸣号入口来自原生 PVF");
        Require(GameWire.Crc("123456789"u8) == 0xDEEFC303, "原版 CRC 已知向量");
        using (var wire = new GameWire())
        {
            // Original Encryption::Encrypt(seed=0), independently fixed vector.
            byte[] hello = wire.Encode(0, 1, [0x00, 0x01, 0x55, 0xFF]);
            Require(hello.AsSpan(15, 4).SequenceEqual(new byte[] { 0xD6, 0xD2, 0x83, 0x29 }),
                "初始握手原版已知向量：XOR B5，ROR 6");
            for (ushort i = 0; i < 14; i++)
            {
                byte[] plain = Enumerable.Range(0, 32).Select(x => (byte)(x + i)).ToArray();
                Require(wire.Transform(i, wire.Transform(i, plain, false), true).AsSpan().SequenceEqual(plain), $"原版加密算法 {i} 往返");
            }
        }
        using var workspace = new Verification.NativeSelfTestWorkspace();
        string testRoot = workspace.Root;
        string legacyAccountDb = Path.Combine(testRoot, "legacy-account-schema.db");
        using (var legacyDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = legacyAccountDb }.ToString()))
        {
            legacyDb.Open();
            using var legacySchema = legacyDb.CreateCommand();
            legacySchema.CommandText = """
                CREATE TABLE native_metadata(id INTEGER PRIMARY KEY CHECK(id=1), baseline TEXT NOT NULL);
                INSERT INTO native_metadata(id,baseline) VALUES(1,'native85-local-v1');
                CREATE TABLE accounts(id INTEGER PRIMARY KEY AUTOINCREMENT, login TEXT NOT NULL UNIQUE,
                    age INTEGER NOT NULL, sex INTEGER NOT NULL, slot_limit INTEGER NOT NULL DEFAULT 18);
                INSERT INTO accounts(id,login,age,sex,slot_limit) VALUES
                    (1,'legacy-with-character',20,1,18),(2,'legacy-no-character',20,1,18);
                CREATE TABLE characters(id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL,created_utc INTEGER NOT NULL);
                INSERT INTO characters(id,account_id,created_utc) VALUES(1,1,1700000000);
                """;
            legacySchema.ExecuteNonQuery();
        }
        using var migrationStart = new Barrier(2);
        var migrationStores = Task.WhenAll(
            Task.Run(OpenLegacyStore), Task.Run(OpenLegacyStore)).GetAwaiter().GetResult();
        LocalStore OpenLegacyStore()
        {
            if (!migrationStart.SignalAndWait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("Concurrent migration fixture did not start.");
            return new LocalStore(legacyAccountDb);
        }
        var migratedAccountStore = migrationStores[0];
        var migratedWithCharacter = migratedAccountStore.Login("legacy-with-character", 20, 1);
        var migratedWithoutCharacter = migratedAccountStore.Login("legacy-no-character", 20, 1);
        Require(migratedWithCharacter.CreatedUtc == 1700000000 && migratedWithoutCharacter.CreatedUtc > 0,
            "旧 native85-local-v1 账号表按最早角色时间回填并为无角色账号初始化注册时间");
        Require(migrationStores[1].Login("legacy-no-character", 20, 1).CreatedUtc == migratedWithoutCharacter.CreatedUtc
            && migrationStores[1].MonsterRewards.AtLevel(1) == migratedAccountStore.MonsterRewards.AtLevel(1),
            "concurrent database opens share one committed legacy migration and reward table initialization");
        string loginDb = Path.Combine(testRoot, "account-login.db");
        var firstLoginStore = new LocalStore(loginDb);
        var secondLoginStore = new LocalStore(loginDb);
        var originalLogin = firstLoginStore.Login("existing-account", 20, 1);
        Require(secondLoginStore.Login(originalLogin.Login, 25, 0) == originalLogin
            && firstLoginStore.Login(originalLogin.Login, 30, 0) == originalLogin,
            "existing logins preserve the saved account identity and registration metadata");
        using var concurrentLoginStart = new Barrier(2);
        var concurrentAccounts = Task.WhenAll(
            Task.Run(() => RegisterConcurrently(firstLoginStore, 20, 1)),
            Task.Run(() => RegisterConcurrently(secondLoginStore, 25, 0))).GetAwaiter().GetResult();
        LocalAccount RegisterConcurrently(LocalStore loginStore, byte age, byte sex)
        {
            if (!concurrentLoginStart.SignalAndWait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("Concurrent registration fixture did not start.");
            return loginStore.Login("concurrent-account", age, sex);
        }
        Require(concurrentAccounts[0] == concurrentAccounts[1]
            && concurrentAccounts[0].Id == originalLogin.Id + 1
            && firstLoginStore.Login("next-account", 20, 1).Id == originalLogin.Id + 2,
            "repeated logins and concurrent registration allocate only one ID per distinct account");
        Require(firstLoginStore.Create(originalLogin, "FutureTimeRole"u8.ToArray(), templates[0]) == 0,
            "create an isolated role for timestamp boundaries");
        const long futureRegistration = (long)int.MaxValue + 1;
        const long latestWireTime = uint.MaxValue;
        int futureRoleId = firstLoginStore.Characters(originalLogin.Id).Single().Id;
        using (var datesDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = loginDb }.ToString()))
        {
            datesDb.Open();
            using var dates = datesDb.CreateCommand();
            dates.CommandText = """
                UPDATE accounts SET created_utc=$registration WHERE id=$account;
                UPDATE characters SET created_utc=$creation WHERE id=$character;
                UPDATE character_world_state SET document=json_set(document,'$.CreatedUtc',$creation)
                    WHERE character_id=$character;
                """;
            dates.Parameters.AddWithValue("$registration", futureRegistration);
            dates.Parameters.AddWithValue("$creation", latestWireTime);
            dates.Parameters.AddWithValue("$account", originalLogin.Id);
            dates.Parameters.AddWithValue("$character", futureRoleId);
            Require(dates.ExecuteNonQuery() == 3, "seed both creation-time records and the account registration time");
        }
        var futureAccount = secondLoginStore.Login(originalLogin.Login, originalLogin.Age, originalLogin.Sex);
        var futureCharacter = secondLoginStore.LoadCharacter(futureAccount.Id, futureRoleId, templates[0], archive);
        byte[] futureSelect = LobbyPackets.SelectResult(futureCharacter, futureAccount.CreatedUtc, 42, 0);
        Require(futureAccount.CreatedUtc == futureRegistration && futureCharacter.State.CreatedUtc == latestWireTime
            && futureSelect.Length == 170
            && BinaryPrimitives.ReadUInt32LittleEndian(futureSelect.AsSpan(1)) == futureRegistration
            && BinaryPrimitives.ReadUInt32LittleEndian(futureSelect.AsSpan(5)) == latestWireTime
            && BinaryPrimitives.ReadUInt16LittleEndian(futureSelect.AsSpan(9)) == 42,
            "SQLite preserves dates beyond Int32 and CMD4 writes their original 32-bit values without shifting the UID");
        bool unrepresentableTimeRejected = false;
        try
        {
            _ = LobbyPackets.SelectResult(futureCharacter, latestWireTime + 1, 42, 0);
        }
        catch (InvalidDataException) { unrepresentableTimeRejected = true; }
        Require(unrepresentableTimeRejected, "CMD4 rejects dates beyond its four-byte fields without wrapping");
        var store = new LocalStore(Path.Combine(testRoot, "native85.db"));
        var account = store.Login("foundation-test", 20, 1);
        Require(account.Id > 0 && store.Characters(account.Id).Count == 0, "独立账号由合法本地登录创建，不预置角色");
        byte[] roleName = Encoding.ASCII.GetBytes("NativeTest");
        Require(store.Create(account, roleName, templates[0]) == 0, "角色与原生初始装备事务创建");
        Require(store.Create(account, roleName, templates[0]) == 24, "重复角色名被拒绝");
        var reopened = new LocalStore(Path.Combine(testRoot, "native85.db"));
        Require(reopened.Characters(account.Id).Count == 1, "角色重开数据库后持久存在");
        var worldRole = reopened.Characters(account.Id).Single();
        var worldChannel = enabledChannels.First(c => c.ChannelId == 11);
        var townCatalog = NativeTownCatalog.For(archive);
        var modernTowns = townCatalog.Towns.Values.Where(town => town.Id >= 12 && town.Areas.Count != 0).ToArray();
        Require(modernTowns.Length != 0
            && modernTowns.All(town => NativeTownCatalog.IsSeriaRoom(town, town.GateArea))
            && modernTowns.Where(town => !town.Areas.Values.Any(area => area.Type == "[gate]"))
                .All(town => NativeTownCatalog.IsSeriaRoom(town, 1) && !NativeTownCatalog.IsSeriaRoom(town, 0)),
            "native Seria-room owner uses first PVF gate or get_gate_area fallback index1 for every modern town");
        var loadedWorld = reopened.LoadCharacter(account.Id, worldRole.Id, templates[worldRole.Job], archive);
        Verification.NativeDungeonGeometrySelfTest.Run(archive);
        Verification.NativeGlobalTutorialSelfTest.Run(archive, Path.Combine(testRoot, "global-tutorial-pvf"));
        Verification.NativeTownTravelSelfTest.Run(archive, Path.Combine(testRoot, "town-travel-pvf"));
        Verification.NativeCharacterOptionSelfTest.Run(archive, Path.Combine(testRoot, "character-options"), templates);
        Verification.NativeDungeonSelfTest.Run(archive, loadedWorld, Path.Combine(testRoot, "dungeon-records"), templates[worldRole.Job]);
        Verification.NativeMonsterItemPickupSelfTest.Run();
        Verification.NativeMonsterRewardTableSelfTest.Run(Path.Combine(testRoot, "monster-reward-table"));
        Verification.NativeMonsterDropPacketSelfTest.Run(archive);
        Verification.NativeMonsterDropScriptSelfTest.Run(archive, Path.Combine(testRoot, "monster-drop-scripts"));
        Verification.NativeIndependentDropSelfTest.Run(archive);
        Verification.NativeMonsterDropRulesSelfTest.Run(archive, Path.Combine(testRoot, "monster-drops"));
        Verification.NativeMonsterDropPlannerSelfTest.Run(archive);
        Verification.NativeMonsterGroundPickupSelfTest.Run(archive, Path.Combine(testRoot, "monster-ground-pickup"));
        Verification.NativeItemDropSelfTest.Run(archive);
        Verification.NativeRandomOptionSelfTest.Run(archive);
        Verification.NativeClearRewardSelfTest.Run(archive);
        Verification.NativeItemFactorySelfTest.Run(archive, loadedWorld);
        Verification.NativeDungeonEconomySelfTest.Run(archive, Path.Combine(testRoot, "dungeon-economy"));
        Verification.NativePreparedInventorySelfTest.Run(archive, loadedWorld.State);
        Verification.NativeDungeonRewardPacketSelfTest.Run(archive, loadedWorld);
        Verification.NativeEquipSelfTest.Run(archive, loadedWorld, Path.Combine(testRoot, "equipment-jobs"), templates);
        const ushort worldUid = 42;
        var worldTown = NativeTownCatalog.For(archive).Towns[loadedWorld.State.Village];
        var worldPackets = WorldPackets.Enter(loadedWorld, worldUid, worldChannel, account,
            worldTown, NativeQuestCatalog.Load(archive), NativeSkillCatalog.For(archive), new NativePvpGrades(archive), [0, 0]);
        var selectSuccess = LobbyPackets.SelectResult(loadedWorld, account.CreatedUtc, worldUid, 0);
        Require(loadedWorld.State.Stats.Length == 82 && loadedWorld.State.Skills.Length > 0
            && loadedWorld.State.Items.Length == templates[worldRole.Job].StartingItems.Count
            && worldPackets.Count >= 8
            && worldPackets.Any(packet => packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST)
            && worldPackets.Any(packet => packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO),
            "选角成功 ACK 后，角色属性、技能、初始物品与世界入口通知由本地事务加载");
        var initialArea = worldPackets.Single(packet => packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS);
        Require(initialArea.Body.Length == 12
            && initialArea.Body[0] == loadedWorld.State.Village && initialArea.Body[1] == loadedWorld.State.Area
            && BinaryPrimitives.ReadUInt16LittleEndian(initialArea.Body.AsSpan(2)) == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(initialArea.Body.AsSpan(4)) == worldUid
            && worldUid != account.Id
            && BinaryPrimitives.ReadUInt16LittleEndian(initialArea.Body.AsSpan(6)) == loadedWorld.State.X
            && BinaryPrimitives.ReadUInt16LittleEndian(initialArea.Body.AsSpan(8)) == loadedWorld.State.Y
            && initialArea.Body[10] == 0 && initialArea.Body[11] == 1
            && worldPackets.ToList().IndexOf(initialArea) > worldPackets.ToList().FindLastIndex(packet =>
                packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO)
            && worldPackets[^1].Id == (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_GAMEWORLD_COMPLETE,
            "原生入口 NOTI24 在 USERINFO 后注册自身世界 UID 和真实坐标，再结束世界加载");
        bool invalidInitialAreaRejected = false;
        try
        {
            _ = WorldPackets.InitialAreaUsers(loadedWorld, worldUid,
                templates[worldRole.Job].Town with { GateArea = loadedWorld.State.Area + 1 });
        }
        catch (InvalidDataException) { invalidInitialAreaRejected = true; }
        Require(invalidInitialAreaRejected, "入口区域与原生 PVF 不符时拒绝生成 NOTI24，不伪造场景");
        byte visibleWithGrowAvatar = (byte)(NativeGameOptionPackets.CharacterBaseVisible
            | NativeGameOptionPackets.GrowAvatarVisibleFlag);
        byte[] visibleInitialArea = WorldPackets.InitialAreaUsers(loadedWorld, worldUid,
            templates[worldRole.Job].Town, visibleWithGrowAvatar);
        var normalTownArea = worldTown.Areas.Values.First(area => area.Type != "[gate]");
        var normalAreaCharacter = loadedWorld with
        { State = loadedWorld.State with { Area = normalTownArea.Id } };
        var normalAreaPackets = WorldPackets.TownAreaEntry(normalAreaCharacter, worldUid,
            worldTown, visibleWithGrowAvatar);
        byte[] normalAreaMovement = normalAreaPackets.Single(packet =>
            packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA).Body;
        byte[] normalAreaUsers = normalAreaPackets.Single(packet =>
            packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS).Body;
        Require(visibleInitialArea[^1] == visibleWithGrowAvatar
            && normalAreaMovement[^1] == visibleWithGrowAvatar
            && normalAreaUsers[^1] == visibleWithGrowAvatar,
            "原生 USER_AREA / AREA_USERS 发布当前角色完整可见位，包括成长外观 bit1");
        Require(selectSuccess.Length == 170 && selectSuccess[0] == 1
            && BinaryPrimitives.ReadInt32LittleEndian(selectSuccess.AsSpan(1)) == account.CreatedUtc
            && BinaryPrimitives.ReadUInt16LittleEndian(selectSuccess.AsSpan(9)) == worldUid
            && BinaryPrimitives.ReadUInt16LittleEndian(selectSuccess.AsSpan(11)) == loadedWorld.State.Fatigue
            && BinaryPrimitives.ReadUInt16LittleEndian(selectSuccess.AsSpan(15)) == loadedWorld.State.UsedFatigue
            && selectSuccess[17] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(selectSuccess.AsSpan(22)) == ushort.MaxValue
            && selectSuccess[162] == loadedWorld.State.Village
            && selectSuccess[164] == 0,
            "原生 Inter_LoadEtc CMD4 成功体 170 字节及世界 UID/疲劳/任务尾");
        var flaggedEscalade = new byte[16]; flaggedEscalade[0] = 1 << 6;
        var flaggedWorld = loadedWorld with
        {
            State = loadedWorld.State with { TutorialFlags = 1u, EscaladeTutorialFlags = flaggedEscalade }
        };
        var flaggedSelect = LobbyPackets.SelectResult(flaggedWorld, account.CreatedUtc, worldUid, 0);
        Require(flaggedSelect.Length == 172 && flaggedSelect[164] == 2
            && flaggedSelect.AsSpan(165, 2).SequenceEqual(new byte[] { 0, 38 }),
            "CMD4 按原生 getter 合并普通与 Escalade 标志，并发送全局 ID 0、38 而非相对位 6");
        var resumedTutorialBits = new byte[16]; resumedTutorialBits[0] = 1 << 4;
        var resumedTutorial = loadedWorld with
        {
            State = loadedWorld.State with
            {
                TutorialFlags = (1u << 1) | (1u << 2) | (1u << 3) | (1u << 30) | (1u << 31),
                EscaladeTutorialFlags = resumedTutorialBits
            }
        };
        var resumedSelect = LobbyPackets.SelectResult(resumedTutorial, account.CreatedUtc, worldUid, 0);
        Require(resumedSelect[164] == 6
            && resumedSelect.AsSpan(165, 6).SequenceEqual(new byte[] { 1, 2, 3, 30, 31, 36 })
            && resumedSelect.AsSpan(165, 6).ToArray().Max() == 36,
            "教程续接 CMD4 保留 flag 36，避免客户端误把最大标志 4 转为全跳过 CMD143(77)");
        var boundaryTutorialBits = new byte[16]; boundaryTutorialBits[11] = 0x80;
        boundaryTutorialBits[12] = 1; // retained storage beyond native accessor's global ID 127
        var boundaryTutorial = loadedWorld with
        {
            State = loadedWorld.State with { EscaladeTutorialFlags = boundaryTutorialBits }
        };
        var boundarySelect = LobbyPackets.SelectResult(boundaryTutorial, account.CreatedUtc, worldUid, 0);
        Require(boundarySelect.Length == 171 && boundarySelect[164] == 1 && boundarySelect[165] == 127,
            "CMD4 教程列表遵守原生全局 ID 127 上限，不发送保留存储中的 ID 128");
        Require(LobbyPackets.AvatarCoinResult(0x12345678).SequenceEqual(new byte[] { 1, 0x78, 0x56, 0x34, 0x12 }),
            "选角完成后按原生顺序发送 AvatarCoin 同步命令");
        byte[] minimum = WorldPackets.Minimum(loadedWorld, worldUid, worldChannel, account);
        // Independent field offsets from sub_736A10 and its child readers.
        // These nonzero fields catch a shifted prefix even when all absent
        // guild/creature/PC-room values happen to be zero.
        int nameLength = worldRole.Name.Length;
        Require(minimum.Length == 114 + nameLength
            && BinaryPrimitives.ReadUInt16LittleEndian(minimum.AsSpan(3)) == worldUid
            && minimum[15 + nameLength] == 1 && minimum[16 + nameLength] == 11
            && BinaryPrimitives.ReadInt32LittleEndian(minimum.AsSpan(17 + nameLength)) == equippedWeapon(loadedWorld)
            && BinaryPrimitives.ReadInt32LittleEndian(minimum.AsSpan(21 + nameLength)) == 4
            && minimum[76 + nameLength] == 1
            && minimum[87 + nameLength] == 1
            && minimum[100 + nameLength] == loadedWorld.State.Stamina
            && BinaryPrimitives.ReadUInt16LittleEndian(minimum.AsSpan(101 + nameLength)) == loadedWorld.State.UsedFatigue
            && minimum[103 + nameLength] == worldChannel.ServerGroup,
            "当前客户端最小 USERINFO reader 的年龄、可见位、体力、疲劳与服务器组偏移");
        static int equippedWeapon(LoadedCharacter loaded) => loaded.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11).ItemId;
        Native85Server.Verification.NativeInventorySelfTest.Run(archive, Path.Combine(testRoot, "inventory"), templates[11]);
        byte[] detail = WorldPackets.Detail(loadedWorld, worldUid);
        var equipped = loadedWorld.State.Items.Where(x => x.Location == "equipment").OrderBy(x => x.Slot).ToArray();
        Require(BinaryPrimitives.ReadUInt16LittleEndian(detail.AsSpan(3)) == worldUid
            && BinaryPrimitives.ReadInt32LittleEndian(detail.AsSpan(5)) == loadedWorld.State.Experience
            && BinaryPrimitives.ReadInt32LittleEndian(detail.AsSpan(9)) == loadedWorld.State.Stats.Length + 1
            && detail[95] == loadedWorld.State.Stamina
            && detail[97] == equipped.Length && equipped.Select((item, index) =>
        {
            int offset = 98 + index * 34; // sub_5A3610, ordinary equipment without options
            return detail[offset] == item.Slot
                && BinaryPrimitives.ReadInt32LittleEndian(detail.AsSpan(offset + 1)) == item.ItemId
                && BinaryPrimitives.ReadInt32LittleEndian(detail.AsSpan(offset + 5)) == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(detail.AsSpan(offset + 10)) == item.Durability;
        }).All(x => x), "详细装备记录保留 clear-avatar/enchant，耐久位于 avatar_select");
        var tutorialAccount = reopened.Login("tutorial-protocol-test", 20, 1);
        Require(reopened.Create(tutorialAccount, "TutorialTest"u8.ToArray(), templates[11]) == 0,
            "教程自测角色由原生女剑模板事务创建");
        var tutorialRole = reopened.Characters(tutorialAccount.Id).Single();
        var tutorialLoaded = reopened.LoadCharacter(tutorialAccount.Id, tutorialRole.Id, templates[11], archive);
        var questCatalog = NativeQuestCatalog.Load(archive);
        Verification.NativeQuestSelfTest.Run(archive, Path.Combine(testRoot, "quests"), templates, questCatalog);
        Verification.NativeInitialQuestSelfTest.Run(archive, Path.Combine(testRoot, "initial-quests"), templates, questCatalog);
        Verification.NativeTutorialCatalogSelfTest.Run(archive);
        Verification.NativeObjectDropSelfTest.Run(archive);
        Verification.NativeQuestDependSelfTest.Run(archive, Path.Combine(testRoot, "quest-dependencies"), templates[0], questCatalog);
        Verification.NativeSkillSelfTest.Run(archive, Path.Combine(testRoot, "skill-slots"), templates);
        Verification.NativeSkillBuySelfTest.Run(archive, Path.Combine(testRoot, "skill-learning"), templates);
        Verification.NativeSkillTokenRefundSelfTest.Run(archive, Path.Combine(testRoot, "skill-token-refund"), templates[11]);
        var firstQuest = questCatalog.Find(4634) ?? throw new InvalidDataException("缺少女剑原生起始任务。");
        var nextQuest = questCatalog.Find(4635) ?? throw new InvalidDataException("缺少女剑原生后续任务。");
        var clearedFirstQuest = (byte[])tutorialLoaded.State.ClearedQuests.Clone(); clearedFirstQuest[4634] = 1;
        Require(questCatalog.Quests.Count == 3429 && firstQuest.Resource == "n_quest/atswordman/sq_ats.qst"
            && firstQuest.TriggerType == "[meet npc]" && firstQuest.InitialTrigger() == 1
            && firstQuest.CanAccept(tutorialLoaded) && !nextQuest.CanAccept(tutorialLoaded)
            && nextQuest.CanAccept(tutorialLoaded with { State = tutorialLoaded.State with { ClearedQuests = clearedFirstQuest } }),
            "完整原生任务目录按职业、等级和真实前置进度连接女剑起始任务，未伪造前置完成");
        var tutorial = NativeTutorial.Load(archive, tutorialRole.Job);
        Require(tutorial.MonsterResources.Keys.Order().SequenceEqual(new[] { 62246, 62525, 64005 })
            && tutorial.PassiveObjectResources.Keys.Order().SequenceEqual(
                new[] { 5, 6, 243, 244, 273, 274 }.Concat(Enumerable.Range(361, 10)))
            && tutorial.MonsterResources.Values.All(path => path.StartsWith("monster/") && archive.Entries.ContainsKey(path))
            && tutorial.PassiveObjectResources.Values.All(path => path.StartsWith("passiveobject/") && archive.Entries.ContainsKey(path))
            && tutorial.Monsters[61027].Count(monster => monster.Id == 64005 && monster.Team == 100) == 2,
            "教程八房链接至三种真实怪物脚本、十六种装饰/门对象脚本，并按原生条目 CRC 读取");
        const ushort tutorialWorldUid = 41;
        byte[] tutorialEntryVanished = WorldPackets.TutorialEntryVanished(tutorialLoaded, tutorialWorldUid);
        byte[] tutorialEntryWithGrowAvatar = WorldPackets.TutorialEntryVanished(tutorialLoaded,
            tutorialWorldUid, visibleWithGrowAvatar);
        Require(tutorialEntryVanished.Length == 10
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialEntryVanished) == tutorialWorldUid
            && tutorialEntryVanished[2] == tutorialLoaded.State.Village
            && tutorialEntryVanished[3] == byte.MaxValue
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialEntryVanished.AsSpan(4)) == tutorialLoaded.State.X
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialEntryVanished.AsSpan(6)) == tutorialLoaded.State.Y
            && tutorialEntryVanished[9] == 1
            && tutorialEntryWithGrowAvatar[9] == visibleWithGrowAvatar,
            "CMD15 前的 USER_AREA 使用区域 255 哨兵并保留角色当前可见位");
        var tutorialSelect = WorldPackets.EnterDungeonSelection(tutorialLoaded, tutorialWorldUid);
        Require(tutorialSelect.Select(packet => packet.Id).SequenceEqual(new ushort[] { 3, 2, 26, 27 })
            && tutorialSelect[0].Body.SequenceEqual(new byte[]
                { 1, (byte)tutorialWorldUid, (byte)(tutorialWorldUid >> 8), 1 })
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialSelect[1].Body.AsSpan(3)) == tutorialWorldUid
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialSelect[^1].Body.AsSpan(7)) == tutorialWorldUid
            && tutorialWorldUid != tutorialAccount.Id
            && tutorialSelect[^1].Body.Length == 17,
            "首次教程 CMD15 以同一世界 UID 按原生 game_start 顺序发送 NOTI3、基本信息和副本选择流程");
        const ushort tutorialMonsterUidBase = 2000;
        var tutorialRun = new Native85Server.Runtime.TutorialRun(tutorial, tutorialMonsterUidBase);
        var firstTutorialRoom = tutorialRun.Current;
        tutorialRun.FinishLoading(); // model the client's accepted CMD37 load boundary
        var tutorialStart = WorldPackets.StartTutorialDungeon(tutorial, tutorialRun.Current);
        Require(tutorialStart.Select(packet => packet.Id).SequenceEqual(new ushort[] { 28, 487, 29 })
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialStart[0].Body) == 10003
            && tutorialStart[1].Body.SequenceEqual(new byte[] { 0, 0, 0 })
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialStart[2].Body.AsSpan(14)) == 61022
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialStart[2].Body.AsSpan(23)) == tutorialMonsterUidBase
            && BinaryPrimitives.ReadUInt16LittleEndian(tutorialStart[2].Body.AsSpan(25)) == tutorial.Monsters[61022][0].Id,
            "教程 CMD16 在 NOTI28 后按原生 NOTI487→NOTI29 顺序开始房间加载");
        var protectedNpc = tutorialRun.Current.Monsters.Single(x => x.Value.Team == 0);
        var firstEnemy = tutorialRun.Current.Monsters.First(x => x.Value.Team == 100);
        Require(!tutorialRun.TryKill(new TutorialDieMonsterRequest(protectedNpc.Key, 0, 0, 0, 0, 0, 0, 0), out _)
            && tutorialRun.TryKill(new TutorialDieMonsterRequest(firstEnemy.Key, 0, 0, 0, 0, 0, 0, 0), out _)
            && tutorialRun.Current.EnemiesRemaining == 1
            && tutorialRun.Move(new TutorialMoveMapRequest(1, 0, 0)) == 20,
            "教程击杀只移除存活的 PVF 阵营怪物，并在敌人仍存活时阻止换房");
        var lastEnemy = tutorialRun.Current.Monsters.Single(x => x.Value.Team == 100);
        Require(tutorialRun.TryKill(new TutorialDieMonsterRequest(lastEnemy.Key, 0, 0, 0, 0, 0, 0, 0), out _)
            && tutorialRun.Current.EnemiesRemaining == 0 && tutorialRun.Current.Cleared
            && tutorialRun.Move(new TutorialMoveMapRequest(1, 0, 0)) == 0
            && tutorialRun.Current.MapId == 61023 && !tutorialRun.Current.Loaded,
            "清空教程房间后按原生迷宫边进入下一房并等待加载确认");
        byte[] nextTutorialMap = WorldPackets.TutorialMap(tutorial, tutorialRun.Current);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(nextTutorialMap.AsSpan(14)) == 61023
            && nextTutorialMap[16] == 3
            && BinaryPrimitives.ReadUInt16LittleEndian(nextTutorialMap.AsSpan(23)) == tutorialRun.Current.Monsters.Keys.Min(),
            "后续教程房间按原生 PVF 生成 NOTI29 和独立怪物 UID");
        var movePacket = WorldPackets.MoveTutorialDungeon(tutorial, tutorialRun.Current);
        Require(movePacket.Id == (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP
            && movePacket.Body.SequenceEqual(nextTutorialMap),
            "教程 CMD45 换房成功只发送原生 START_MAP，不重复发送初次进图 NOTI487");
        var secondRoomEnemy = tutorialRun.Current.Monsters.First(x => x.Value.Team == 100);
        Require(!tutorialRun.TryKill(new TutorialDieMonsterRequest(secondRoomEnemy.Key, 0, 0, 0, 0, 0, 0, 0), out _)
            && tutorialRun.Current.EnemiesRemaining == 2
            && tutorialRun.Move(new TutorialMoveMapRequest(0, 0, 0)) == 19,
            "房间加载确认前拒绝击杀和换房且不修改活怪表");
        tutorialRun.FinishLoading();
        Require(!tutorialRun.TryKill(new TutorialDieMonsterRequest(secondRoomEnemy.Key, 0, 0, 0, 0, 0, 1, 0), out _)
            && tutorialRun.Current.EnemiesRemaining == 2,
            "被动对象请求不能删除教程怪物");
        foreach (var enemy in tutorialRun.Current.Monsters.Where(x => x.Value.Team == 100).ToArray())
        {
            var deathRequest = new TutorialDieMonsterRequest(enemy.Key, 0, 0, 0, 0, 0, 0, 0);
            Require(tutorialRun.TryKill(deathRequest, out _)
                && !tutorialRun.TryKill(deathRequest, out _), "同一怪物 UID 只接受一次死亡");
        }
        Require(tutorialRun.Move(new TutorialMoveMapRequest(0, 0, 0)) == 0
            && ReferenceEquals(tutorialRun.Current, firstTutorialRoom)
            && tutorialRun.Current.Monsters.Count == 1 && tutorialRun.Current.EnemiesRemaining == 0
            && tutorialRun.Current.Monsters.ContainsKey(protectedNpc.Key)
            && WorldPackets.TutorialMap(tutorial, tutorialRun.Current)[2] == 0,
            "回到已清房间保留原 seed 和 NPC UID，不复活怪物且不误选分层地图");
        tutorialRun.FinishLoading();
        Require(tutorialRun.Move(new TutorialMoveMapRequest(1, 0, 0)) == 0, "清房后可沿有效边重新进入相邻房间");
        tutorialRun.FinishLoading();
        Require(tutorialRun.Move(new TutorialMoveMapRequest(2, 0, 0)) == 0
            && tutorialRun.Current.MapId == 61024 && tutorialRun.Current.Cleared,
            "教程无敌人房间保留赛丽亚且不会由友方 NPC 阻止换房");
        tutorialRun.FinishLoading();
        Require(tutorialRun.Move(new TutorialMoveMapRequest(3, 0, 0)) == 0
            && tutorialRun.Current.EnemiesRemaining == 4,
            "空战斗房加载完成后允许进入下一个原生 PVF 房间");
        var completeTutorialRun = new TutorialRun(tutorial, 3000,
            monsterDrops: NativeTutorialMonsterDropGenerator.For(archive));
        int[] canonicalTutorialMaps = [61022, 61023, 61024, 61025, 61026, 61029, 61027, 61028];
        int[] canonicalEnemyCounts = [2, 2, 0, 4, 2, 2, 2, 2];
        var allTutorialMonsterUids = new HashSet<ushort>();
        for (int cell = 0; cell < canonicalTutorialMaps.Length; cell++)
        {
            var room = completeTutorialRun.Current;
            Require(room.MapId == canonicalTutorialMaps[cell] && room.X == cell && room.Y == 0
                && room.EnemiesRemaining == canonicalEnemyCounts[cell]
                && room.Monsters.All(pair => allTutorialMonsterUids.Add(pair.Key)),
                $"教程第 {cell + 1} 房使用原生地图/阵营和全副本独立怪物 UID");
            completeTutorialRun.FinishLoading();
            foreach (ushort enemyUid in room.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                Require(completeTutorialRun.TryKill(new TutorialDieMonsterRequest(enemyUid, 1, 0, 0, 0, 0, 0, 0), out _),
                    "完整教程换房 fixture 经实际击杀状态机移除敌人");
            Require(room.Cleared && room.Monsters.Count == 1 && room.Monsters.Single().Value.Id == 62525,
                "清房后保留原生赛丽亚 NPC，不把友方角色算作敌人");
            if (cell + 1 < canonicalTutorialMaps.Length)
            {
                Require(completeTutorialRun.Move(new TutorialMoveMapRequest(checked((byte)(cell + 1)), 0, 0)) == 0
                    && !completeTutorialRun.Current.Loaded
                    && BinaryPrimitives.ReadUInt16LittleEndian(WorldPackets.MoveTutorialDungeon(tutorial,
                        completeTutorialRun.Current).Body.AsSpan(14)) == canonicalTutorialMaps[cell + 1],
                    "CMD45 经真实房间状态切换并生成下一房原生 START_MAP");
            }
        }
        Require(completeTutorialRun.Move(new TutorialMoveMapRequest(8, 0, 0)) == 21
            && completeTutorialRun.Current.MapId == 61028,
            "最终房间拒绝越界目标且保持当前房间");
        using (var death = new PacketWriter())
        {
            death.U16(tutorialMonsterUidBase); death.U16(0); death.I32(0); death.I32(0);
            death.U32(42); death.U32(1); death.Byte(1);
            death.U16(273); death.U16(checked((ushort)tutorialAccount.Id)); death.U32(42); death.U16(1);
            death.U16(455); death.U16(237); death.Byte(0); death.Byte(0);
            death.Byte(0); death.Byte(0); death.U16(0); death.Byte(0);
            death.I32(0); death.I32(0); death.Zeros(14); death.Bytes([0xA5, 0x5A, 0xC3, 0x3C, 0x96, 0x69, 0xF0, 0x0F]);
            var parsedDeath = TutorialCombatPackets.ReadDieMonster(death.ToArray());
            byte[] dieNotice = TutorialCombatPackets.DieMonsterNotification(parsedDeath.MonsterUniqueId, 0);
            Require(parsedDeath.MonsterUniqueId == tutorialMonsterUidBase && parsedDeath.DamageHistory == 42
                && parsedDeath.HitHistory == 1 && parsedDeath.SuppressRewards == 0
                && dieNotice.AsSpan(0, 4).SequenceEqual(new byte[]
                    { unchecked((byte)tutorialMonsterUidBase), unchecked((byte)(tutorialMonsterUidBase >> 8)), 0, 0 })
                && dieNotice.AsSpan(4).SequenceEqual(new byte[] { 255, 0 }),
                "CMD39 命中记录与 NOTI38 怪物消失通知按 85A 结构解码和编码");
            Require(TutorialCombatPackets.DieMonsterNotification(parsedDeath.MonsterUniqueId, 3)
                    .AsSpan(4).SequenceEqual(new byte[] { 0, 0 }),
                "教程 Boss 死亡通知按原生非零角色类型发送当前钥匙数");
        }
        using (var move = new PacketWriter())
        {
            move.Byte(1); move.Byte(0); move.I32(0); move.I32(0); move.Byte(0); move.U16(0xA5B6);
            for (int i = 0; i < 8; i++) move.U16(checked((ushort)(i + 10)));
            for (int i = 0; i < 8; i++) move.U32(checked((uint)(0x1000 + i)));
            move.U16(0xCAFE); move.I32(0x12345678); move.Bytes([0xA5, 0x5A, 0xC3, 0x3C, 0x96]);
            var parsedMove = TutorialCombatPackets.ReadMoveMap(move.ToArray());
            Require(parsedMove.X == 1 && parsedMove.Y == 0 && parsedMove.LayeredMap == 0
                && parsedMove.TrapBits == 0xA5B6 && parsedMove.FirstClearCount == 10
                && parsedMove.FirstMapPlayTime == 0x1000 && parsedMove.MapClearCount == 0xCAFE
                && parsedMove.Dword4D == 0x12345678,
                "CMD45 原生房间移动消息 u16 trap bits、数组偏移与末尾字段");
        }
        Require(WorldPackets.TutorialStoryPause(tutorialWorldUid, 1, 2)
            .AsSpan().SequenceEqual(new byte[] { (byte)tutorialWorldUid, 0, 1, 2 }),
            "85A 教程故事暂停响应按 NOTI170 原生字段顺序编码");
        Require(WorldPackets.TutorialEntryVanished(tutorialLoaded, tutorialWorldUid)[3] == 255,
            "CMD15 离开城镇通知使用原生区域哨兵 255");
        short[] defaultGameOptions = NativeGameOptionPackets.Defaults();
        byte[] gameOptionNotice = NativeGameOptionPackets.LoginNotification(defaultGameOptions);
        Require(defaultGameOptions.Length == 38 && defaultGameOptions.All(value => value == short.MaxValue)
            && gameOptionNotice.Length == 688
            && BinaryPrimitives.ReadInt32LittleEndian(gameOptionNotice) == 76
            && BinaryPrimitives.ReadInt16LittleEndian(gameOptionNotice.AsSpan(6)) == short.MaxValue
            && BinaryPrimitives.ReadInt32LittleEndian(gameOptionNotice.AsSpan(80)) == 300
            && BinaryPrimitives.ReadInt32LittleEndian(gameOptionNotice.AsSpan(384)) == 300
            && NativeGameOptionPackets.GrowAvatarVisible(defaultGameOptions),
            "原生 NOTI173 initializes all 38 options to 0x7fff and includes two fixed quick-chat payloads");
        byte[] quickChatFixture = Enumerable.Range(0, NativeGameOptionPackets.QuickChatBytes * 2)
            .Select(index => unchecked((byte)index)).ToArray();
        byte[] populatedNotice = NativeGameOptionPackets.LoginNotification(defaultGameOptions, quickChatFixture);
        Require(populatedNotice.AsSpan(84, NativeGameOptionPackets.QuickChatBytes)
                .SequenceEqual(quickChatFixture.AsSpan(0, NativeGameOptionPackets.QuickChatBytes))
            && populatedNotice.AsSpan(388, NativeGameOptionPackets.QuickChatBytes)
                .SequenceEqual(quickChatFixture.AsSpan(NativeGameOptionPackets.QuickChatBytes)),
            "NOTI173 preserves both persisted quick-chat slots at their native offsets");
        var stagedQuickChat = NativeGameOptionPackets.ApplyQuickChat(new byte[600],
            new(0, quickChatFixture.AsSpan(0, 300).ToArray()), false);
        var flushedQuickChat = NativeGameOptionPackets.ApplyQuickChat(stagedQuickChat.Options,
            new(1, quickChatFixture.AsSpan(300, 300).ToArray()), stagedQuickChat.Changed);
        Require(stagedQuickChat.Changed && !stagedQuickChat.Flush && flushedQuickChat.Flush
            && flushedQuickChat.Options.SequenceEqual(quickChatFixture),
            "CMD365 stages quick-chat type0 and flushes the complete pair on final type1");
        byte[] visibleDetail = WorldPackets.Detail(tutorialLoaded, tutorialWorldUid,
            (byte)(NativeGameOptionPackets.CharacterBaseVisible | NativeGameOptionPackets.GrowAvatarVisibleFlag));
        Require(visibleDetail.AsSpan(^3).SequenceEqual(new byte[] { 0, 1, 0 }),
            "native USERINFO detail reflects the current grow-avatar visibility setting");
        byte[] BuildPlayResult(byte memberCount, ushort shots = 0)
        {
            using var writer = new PacketWriter();
            writer.Byte(0); writer.U16(shots); writer.Byte(memberCount);
            for (int i = 0; i < memberCount; i++)
            { writer.U16(checked((ushort)i)); writer.U32(checked((uint)(95 + i))); writer.Byte(0); }
            writer.Byte(95); writer.I32(0); writer.I32(0);
            for (int i = 0; i < 5; i++) writer.I32(0);
            writer.Byte(0);
            return writer.ToArray();
        }
        byte[] validPlayResult = BuildPlayResult(1, 321);
        var parsedPlayResult = SessionReports.PlayResult(validPlayResult);
        Require(parsedPlayResult.ReportKind == 0 && parsedPlayResult.ShotCount == 321
            && parsedPlayResult.Members.Length == 1 && parsedPlayResult.RankPoint == 95,
            "CMD46 原生报告头及单成员记录");
        Require(SessionReports.PlayResult(BuildPlayResult(0)).Members.Length == 0
            && SessionReports.PlayResult(BuildPlayResult(4)).Members.Length == 4,
            "CMD46 接受原生允许的零至四个成员槽");
        byte[] HotkeyRequest(byte[] text)
        {
            using var writer = new PacketWriter(); writer.I32(text.Length); writer.Bytes(text); return writer.ToArray();
        }
        byte[] hotkeyText = System.Text.Encoding.ASCII.GetBytes("I01\t42\nC00\t-1\n");
        var parsedHotkey = NativeHotkeyOptionPackets.Read(HotkeyRequest(hotkeyText));
        Require(parsedHotkey.Text.SequenceEqual(hotkeyText)
            && NativeHotkeyOptionPackets.KeyTypeForJob(10) == 1
            && NativeHotkeyOptionPackets.KeyTypeForJob(11) == 0
            && NativeHotkeyOptionPackets.Notification(1, hotkeyText).AsSpan()
                .SequenceEqual(new byte[] { 1, (byte)hotkeyText.Length, 0, 0, 0 }.Concat(hotkeyText).ToArray()),
            "CMD198 / NOTI452 preserve native key type and bounded hotkey records");
        foreach (byte[] invalidHotkey in new[]
        {
            System.Text.Encoding.ASCII.GetBytes("I01\t42\nI01\t43\n"),
            System.Text.Encoding.ASCII.GetBytes("I00\t42\n"),
            System.Text.Encoding.ASCII.GetBytes("I01\t32768\n")
        })
        {
            bool invalidHotkeyRejected = false;
            try { _ = NativeHotkeyOptionPackets.Read(HotkeyRequest(invalidHotkey)); }
            catch (InvalidDataException) { invalidHotkeyRejected = true; }
            Require(invalidHotkeyRejected, "原生热键解析拒绝重复键/非法索引/越界数值");
        }
        bool HotkeyRequestRejected(byte[] request)
        {
            try { _ = NativeHotkeyOptionPackets.Read(request); return false; }
            catch (InvalidDataException) { return true; }
        }
        Require(HotkeyRequestRejected([1, 0, 0, 0, (byte)'I'])
            && HotkeyRequestRejected([1, 5, 0, 0, 0])
            && HotkeyRequestRejected([0, 0, 0, 0, .. Enumerable.Repeat((byte)0xA5, 16)]),
            "CMD198 拒绝截断文本、超容量声明和过长密文尾部");
        foreach (byte[] malformedPlayResult in new[] { BuildPlayResult(5), validPlayResult[..2],
            validPlayResult[..9], validPlayResult[..^1] })
        {
            bool malformedRejected = false;
            try { _ = SessionReports.PlayResult(malformedPlayResult); }
            catch (InvalidDataException) { malformedRejected = true; }
            Require(malformedRejected, "CMD46 拒绝成员超限和字段截断的结算报告");
        }
        foreach (byte[] boundedCipherTail in new[]
        {
            new byte[] { 0xA5, 0x5A, 0xC3 },
            new byte[] { 0xA5, 0x5A, 0xC3, 0x3C, 0x96, 0x69 },
            Enumerable.Repeat((byte)0xF1, 11).ToArray()
        })
        {
            // Exercise the exact readers called by ServerHost, rather than
            // proving only that the generic PacketReader can skip a tail.
            var selectedDungeon = TutorialRequests.ReadSelectDungeon(
                new byte[] { 0x13, 0x27, 0, 0, 0 }.Concat(boundedCipherTail).ToArray());
            var changedFlag = TutorialRequests.ReadFlag(
                new byte[] { 38, 0, 0, 0, 1 }.Concat(boundedCipherTail).ToArray());
            var finishedLoading = TutorialRequests.ReadFinishLoading(
                new byte[] { 0x44, 0x33, 0x22, 0x11, 0x88, 0x77, 0x66, 0x55 }
                    .Concat(boundedCipherTail).ToArray());
            var pausedStory = TutorialRequests.ReadStoryPause(
                new byte[] { 0, 2 }.Concat(boundedCipherTail).ToArray());
            var eplp = TutorialRequests.ReadEplp(new byte[] { 1, 2 }.Concat(boundedCipherTail).ToArray());
            _ = TutorialRequests.ReadLevelUp(boundedCipherTail);
            Require(selectedDungeon.DungeonId == 10003 && selectedDungeon.Difficulty == 0
                && selectedDungeon.Mode == 0 && selectedDungeon.Flag == 0
                && changedFlag.Flag == 38 && changedFlag.Reward == 1
                && finishedLoading.InventoryChecksum == 0x11223344 && finishedLoading.SkillChecksum == 0x55667788
                && pausedStory.PauseState == 0 && pausedStory.StoryType == 2
                && eplp.Request == 1 && eplp.Command == 2,
                "实际 CMD16/37/143/191/481/72 reader 保留固定字段并忽略有界非零加密尾部");
        }
        var skillRequest = TutorialRequests.ReadSkill(new byte[]
        {
            0, 46, 0x6c, 0x07, 1, 0, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7, 0xA8, 0xA9
        });
        Require(skillRequest.Kind == 0 && skillRequest.SkillId == 46 && skillRequest.SkillValue == 1900 && skillRequest.Roll == 1,
            "实际 CMD38 reader 消费六字节技能字段并忽略十字节非零加密尾部");
        _ = TutorialRequests.ReadLevelUp([]);
        var fixedTutorialReaders = new (ushort Command, Func<byte[], object> Read, byte[] Fields)[]
        {
            (16, requestBytes => TutorialRequests.ReadSelectDungeon(requestBytes), [0x13, 0x27, 0, 0, 0]),
            (37, requestBytes => TutorialRequests.ReadFinishLoading(requestBytes), [1, 0, 0, 0, 2, 0, 0, 0]),
            (38, requestBytes => TutorialRequests.ReadSkill(requestBytes), [1, 0, 38, 0, 1, 0]),
            (143, requestBytes => TutorialRequests.ReadFlag(requestBytes), [38, 0, 0, 0, 1]),
            (191, requestBytes => TutorialRequests.ReadStoryPause(requestBytes), [0, 2]),
            (72, requestBytes => TutorialRequests.ReadEplp(requestBytes), [1, 2]),
            (481, requestBytes => TutorialRequests.ReadLevelUp(requestBytes), [])
        };
        foreach (var reader in fixedTutorialReaders)
        {
            if (reader.Fields.Length > 0)
            {
                bool truncatedRejected = false;
                try { _ = reader.Read(reader.Fields[..^1]); }
                catch (InvalidDataException) { truncatedRejected = true; }
                Require(truncatedRejected, $"CMD{reader.Command} 拒绝固定字段截断");
            }
            bool oversizedTailRejected = false;
            try { _ = reader.Read(reader.Fields.Concat(new byte[16]).ToArray()); }
            catch (InvalidDataException) { oversizedTailRejected = true; }
            Require(oversizedTailRejected, $"CMD{reader.Command} 拒绝超过加密填充上限的附加数据");
        }
        var lowFlag = reopened.SetTutorialFlag(tutorialAccount.Id, tutorialRole.Id, 30);
        Require(lowFlag.Changed && (lowFlag.State.TutorialFlags & (1u << 30)) != 0,
            "CMD143 低位教程标志按原生位图设置");
        var escaladeFlag = reopened.SetTutorialFlag(tutorialAccount.Id, tutorialRole.Id, 38);
        Require(escaladeFlag.Changed && escaladeFlag.State.EscaladeTutorialFlags[0] == (1 << 6),
            "CMD143 Escalade flag 38 映射到独立字节位图");
        var flagAfterReload = new LocalStore(Path.Combine(testRoot, "native85.db"))
            .LoadCharacter(tutorialAccount.Id, tutorialRole.Id, templates[11], archive);
        Require(flagAfterReload.State.EscaladeTutorialFlags[0] == (1 << 6),
            "CMD143 Escalade 位图跨数据库重载保留");
        var duplicateFlag = reopened.SetTutorialFlag(tutorialAccount.Id, tutorialRole.Id, 38);
        Require(!duplicateFlag.Changed && duplicateFlag.State.EscaladeTutorialFlags[0] == (1 << 6),
            "CMD143 重复教程标志幂等且不重复触发奖励");
        var allFlags = reopened.SetTutorialFlag(tutorialAccount.Id, tutorialRole.Id, 77);
        Require(allFlags.Changed && allFlags.State.TutorialFlags == uint.MaxValue
            && allFlags.State.EscaladeTutorialFlags.Take(5).All(value => value == byte.MaxValue)
            && allFlags.State.EscaladeTutorialFlags[5] == 0x3F
            && allFlags.State.EscaladeTutorialFlags.Skip(6).All(value => value == 0),
            "CMD143 flag 77 按原生语义置满 0..77");
        var duplicateAllFlags = reopened.SetTutorialFlag(tutorialAccount.Id, tutorialRole.Id, 77);
        Require(!duplicateAllFlags.Changed, "CMD143 flag 77 重复请求保持幂等");
        var tutorialPersisted = new LocalStore(Path.Combine(testRoot, "native85.db"))
            .LoadCharacter(tutorialAccount.Id, tutorialRole.Id, templates[11], archive);
        Require(tutorialPersisted.State.TutorialFlags == uint.MaxValue
            && tutorialPersisted.State.EscaladeTutorialFlags.Take(5).All(value => value == byte.MaxValue)
            && tutorialPersisted.State.EscaladeTutorialFlags[5] == 0x3F
            && tutorialPersisted.State.EscaladeTutorialFlags.Skip(6).All(value => value == 0),
            "CMD143 教程标志独立持久化，不伪造未被原生选角成功 ACK 证明的包字段");
        bool wrongLevelUpRoomRejected = false;
        try { reopened.TutorialLevelUp(tutorialAccount.Id, tutorialRole.Id, templates[11], archive, 61024); }
        catch (InvalidDataException) { wrongLevelUpRoomRejected = true; }
        Require(wrongLevelUpRoomRejected && NativeTutorial.LevelUpMapIdFor(11) == 61023
            && tutorial.Maps[(1, 0)].SequenceEqual(new[] { 61023 })
            && reopened.Characters(tutorialAccount.Id).Single().Level == 1,
            "CMD481 使用 IDA 0xEE5F 与 PVF 第二房 61023，错误房间不修改角色");
        var tutorialLevelTwo = reopened.TutorialLevelUp(tutorialAccount.Id, tutorialRole.Id,
            templates[11], archive, 61023);
        int levelTwoExp = NativeCharacterInitialData.LevelExperience(archive, 2);
        Require(tutorialLevelTwo.Character.Level == 2 && tutorialLevelTwo.State.Experience == levelTwoExp
            && tutorialLevelTwo.State.Sp == tutorialLoaded.State.Sp + NativeCharacterInitialData.SpAtLevelUp(archive, 2)
            && tutorialLevelTwo.State.Stats.AsSpan().SequenceEqual(NativeCharacterInitialData.LevelTwoStatBytes(templates[11]))
            && WorldPackets.Experience(tutorialLevelTwo).Length == 49
            && WorldPackets.Experience(tutorialLevelTwo)[0] == 2
            && BinaryPrimitives.ReadInt32LittleEndian(WorldPackets.Experience(tutorialLevelTwo).AsSpan(1)) == levelTwoExp,
            "CMD481 按原生经验/SP/职业成长表事务升至二级并生成 NOTI37");
        Require(NativeTutorial.MeetsEntryRequirements(tutorialLoaded, tutorial)
            && NativeTutorial.MeetsEntryRequirements(tutorialLevelTwo, tutorial)
            && !NativeTutorial.MeetsEntryRequirements(loadedWorld, tutorial),
            "教程入口按 PVF 最低等级接受一级及已升级的同职业角色，不把最低等级误作唯一等级");
        var tutorialReloaded = new LocalStore(Path.Combine(testRoot, "native85.db"))
            .LoadCharacter(tutorialAccount.Id, tutorialRole.Id, templates[11], archive);
        Require(tutorialReloaded.Character.Level == 2 && tutorialReloaded.State.Experience == levelTwoExp
            && tutorialReloaded.State.Sp == tutorialLevelTwo.State.Sp,
            "CMD481 等级、经验和 SP 原子持久化且重载不重复发放");
        rejected = false;
        try { reopened.TutorialLevelUp(tutorialAccount.Id, tutorialRole.Id, templates[11], archive, 61023); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected, "CMD481 已升级角色不得重复领取升级经验或 SP");

        var genericTutorialAccount = reopened.Login("generic-tutorial-level-test", 20, 1);
        Require(reopened.Create(genericTutorialAccount, "GenericTutorial"u8.ToArray(), templates[0]) == 0,
            "create generic-tutorial male-swordsman fixture");
        var genericTutorialRole = reopened.Characters(genericTutorialAccount.Id).Single();
        var genericTutorialLoaded = reopened.LoadCharacter(genericTutorialAccount.Id, genericTutorialRole.Id,
            templates[0], archive);
        bool wrongGenericRoomRejected = false;
        try { reopened.TutorialLevelUp(genericTutorialAccount.Id, genericTutorialRole.Id, templates[0], archive, 61023); }
        catch (InvalidDataException) { wrongGenericRoomRejected = true; }
        Require(wrongGenericRoomRejected && genericTutorialLoaded.Character.Level == 1,
            "generic tutorial rejects another class family’s upgrade room without changing the role");
        var genericTutorialLevelTwo = reopened.TutorialLevelUp(genericTutorialAccount.Id, genericTutorialRole.Id,
            templates[0], archive, 61001);
        int genericLevelTwoExp = NativeCharacterInitialData.LevelExperience(archive, 2);
        Require(genericTutorialLevelTwo.Character.Level == 2 && genericTutorialLevelTwo.State.Experience == genericLevelTwoExp
            && genericTutorialLevelTwo.State.Sp == genericTutorialLoaded.State.Sp + NativeCharacterInitialData.SpAtLevelUp(archive, 2),
            "generic tutorial room 61001 grants the native level-2 EXP and SP transaction");
        var reopenedWorld = new LocalStore(Path.Combine(testRoot, "native85.db"))
            .LoadCharacter(account.Id, worldRole.Id, templates[worldRole.Job], archive);
        Require(reopenedWorld.State.Items.Length == loadedWorld.State.Items.Length
            && reopenedWorld.State.Skills.Length == loadedWorld.State.Skills.Length,
            "世界入口状态重开后保持持久化，不重复发放初始数据");
        byte[] login = LobbyPackets.Login(account, worldChannel);
        var loginReader = new PacketReader(login); Require(loginReader.Byte() == 1, "登录成功状态");
        Require(int.Parse(loginReader.Ascii(20)) == account.Id, "客户端收到非零数字 UID，非账号显示名");
        Require(loginReader.Byte() == 0 && loginReader.Byte() == 0 && loginReader.Byte() == 1,
            "希罗克登录 ACK 使用原生移动认证豁免位");
        loginReader.Bytes(5); Require(loginReader.I32() == account.Id, "账号 ID 与数字身份一致");
        Require(loginReader.Ascii(15) == "127.0.0.1", "Relay IP 使用实际 DSTR 长度");
        Require(loginReader.I32() == 0 && loginReader.I32() == 0, "未配置中继的端口字段对齐");
        var role = reopened.Characters(account.Id).Single();
        var other = reopened.Login("other-owner-test", 20, 1);
        var now = DateTimeOffset.UtcNow;
        Require(reopened.Delete(other.Id, role.Id, roleName, now.AddDays(1)) == 21
            && reopened.Delete(account.Id, role.Id, "WrongName"u8.ToArray(), now.AddDays(1)) == 21,
            "删除校验账号归属与名称，不能越权删除");
        Require(reopened.Delete(account.Id, role.Id, roleName, now) == 22
            && reopened.Characters(account.Id).Count == 1, "按原版拒绝当天建角当天删除，角色仍在");
        Require(reopened.Delete(account.Id, role.Id, roleName, now.AddDays(1)) == 0
            && reopened.Characters(account.Id).Count == 0, "允许删除后事务提交并移出角色列表");
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(testRoot, "native85.db")}"))
        {
            db.Open(); using var query = db.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM character_deletions d JOIN characters c ON c.id=d.character_id JOIN character_items i ON i.character_id=c.id WHERE c.slot<0";
            Require(Convert.ToInt32(query.ExecuteScalar()) == templates[0].StartingItems.Count,
                "软删除保留角色、删除时间与全部初始物品");
        }
        Require(reopened.Delete(account.Id, role.Id, roleName, now.AddDays(1)) == 21
            && reopened.Create(account, roleName, templates[0]) == 24, "重复删除被拒绝，已删角色名保持保留");
        Require(reopened.Create(account, "NextRole"u8.ToArray(), templates[0]) == 0
            && reopened.Characters(account.Id).Single().Slot == 0, "删除释放槽位，后续建角可复用");
        var persisted = new LocalStore(Path.Combine(testRoot, "native85.db")).Characters(account.Id);
        Require(persisted.Count == 1 && persisted[0].Id != role.Id, "重开后只发布活动角色，不复活删除记录");
        // Independent CMD6 fixture: slot 0, four CP950/ASCII bytes, cipher padding.
        var deleteRequest = LobbyPackets.ReadDelete([0, 4, 0, 0, 0, 84, 101, 115, 116, 0xA5, 0x5A, 0xC3, 0x3C, 0x96, 0x69, 0xF0]);
        Require(deleteRequest.Slot == 0 && deleteRequest.Name.AsSpan().SequenceEqual("Test"u8), "原版 CMD6 单字节索引与 DSTR 解析，忽略非零加密尾部");
        rejected = false;
        try { LobbyPackets.ReadDelete([0, 18, 0, 0, 0, 84]); } catch (InvalidDataException) { rejected = true; }
        Require(rejected, "拒绝 CMD6 截断名称");
        Require(LobbyPackets.DeleteResult(0).AsSpan().SequenceEqual(new byte[] { 1, 0 })
            && LobbyPackets.DeleteResult(22).AsSpan().SequenceEqual(new byte[] { 0, 22 }), "CMD6 成功附事件标记，失败附原版错误码");
        Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(testRoot, "wire"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(testRoot, "wire-pvp-skill-tree"), templates,
            worldChannel with { Environment = 14 }, questActionGateOnly: true).GetAwaiter().GetResult();
        Verification.NativeProtocolSelfTest.Run(archive, Path.Combine(testRoot, "wire-pvp-ordinary"), templates,
            worldChannel with { Environment = 13 }, questActionGateOnly: true).GetAwaiter().GetResult();
        Verification.NativeNetworkRecoverySelfTest.RunStaminaTimer(archive, Path.Combine(testRoot, "stamina-timer"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeNetworkRecoverySelfTest.Run(archive, Path.Combine(testRoot, "wire-clear-recovery"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeNetworkDropPickupSelfTest.Run(archive, Path.Combine(testRoot, "wire-drop-pickup"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeNetworkEquipmentPickupSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-equipment-pickup"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeNetworkTutorialModeSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-tutorial-initial-mode"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeNetworkDungeonReturnSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-dungeon-return"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeNetworkGlobalTutorialSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-global-tutorial"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeEquipmentUseWireSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-equipment-use"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeGlobalOverlayMutationSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-global-overlay"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeCharacterOptionWireSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-character-options"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeOpeningQuestWireSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-opening-quests"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativeTownDirectionWireSelfTest.Run(archive,
            Path.Combine(testRoot, "wire-town-direction"), templates, worldChannel)
            .GetAwaiter().GetResult();
        Verification.NativePvfRuntimeSelfTest.Run(archive, Path.Combine(testRoot, "pvf-runtime"));
        workspace.Complete();
        Require(true, "真实加密 TCP 回环：重连选角、可见区域、异常包后续接、清怪换房、第二房升级与返回选角");
        Console.WriteLine("NATIVE85_FOUNDATION：通过；不代表客户端建角/进入世界实机验收通过。");
    }
}
