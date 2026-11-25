using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Protocol;

internal sealed record NativePacket(byte Class, ushort Id, byte[] Body);

internal static class WorldPackets
{
    internal static IReadOnlyList<NativePacket> Enter(LoadedCharacter loaded, ushort uid, ChannelDefinition channel,
        LocalAccount account, NativeTownDefinition town, NativeQuestCatalog quests, NativeSkillCatalog skills, NativePvpGrades grades,
        byte[]? pvpRooms,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, byte manageLevel = 0, CharacterDisplayRules display = default)
    {
        var s=loaded.State; var packets=new List<NativePacket>();
        void Noti(NotificationType type,byte[] bytes)=>packets.Add(new NativePacket(0,(ushort)type,bytes));
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,Inventory(s));
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,[1,0,0]);
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,Cargo(s));
        Noti(NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,[0]);
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,CreatureFeedList(s));
        Noti(NotificationType.ENUM_NOTIPACKET_USERINFO,Minimum(loaded,uid,channel,account,visibleValues,display));
        Noti(NotificationType.ENUM_NOTIPACKET_SKILLINFO,Skills(loaded, skills));
        Noti(NotificationType.ENUM_NOTIPACKET_USERINFO,Detail(loaded,uid,visibleValues,manageLevel,display));
        // Area::insert_user's TOWN_AREA_GATE branch sends the area member
        // list with this user. USERINFO creates the user record; NOTI24's
        // sub_5A9EA0 attaches its actor to the actual town scene.
        foreach (var packet in TownAreaEntry(loaded, uid, town, visibleValues)) packets.Add(packet);
        Noti(NotificationType.ENUM_NOTIPACKET_EXPAND_EQUIPSLOT_INFO,ExpandedEquip(uid));
        using(var w=new PacketWriter()){w.I32(s.ClearedQuests.Length);w.Bytes(s.ClearedQuests);Noti(NotificationType.ENUM_NOTIPACKET_CLEAR_QUEST_LIST,w.ToArray());}
        Noti(NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST, QuestPackets.AcceptableList(loaded, quests));
        if (pvpRooms != null) Noti(NotificationType.ENUM_NOTIPACKET_PVP_ROOM_INFO, pvpRooms);
        Noti(NotificationType.ENUM_NOTIPACKET_PVP_RECORD, loaded.Character.PvpRecord.Packet(grades));
        Noti(NotificationType.ENUM_NOTIPACKET_ENTER_GAMEWORLD_COMPLETE,[]);
        return packets;
    }

    internal static byte[] InitialAreaUsers(LoadedCharacter loaded, ushort uid, InitialTown town,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible)
    {
        var s = loaded.State;
        if (s.Village != town.Id || s.Area != town.GateArea)
            throw new InvalidDataException("当前世界入口只支持原生 PVF 定义的初始入口区域。");
        using var w = new PacketWriter();
        // Area::insert_user / Area_send_area_users_Noti24:
        // village:u8, area:u8, count:u16, (uid:u16,x:u16,y:u16,dir:u8,visible:u8).
        w.Byte(checked((byte)s.Village)); w.Byte(checked((byte)s.Area)); w.U16(1);
        w.U16(uid); w.U16(checked((ushort)s.X)); w.U16(checked((ushort)s.Y));
        w.Byte(s.Direction); w.Byte(visibleValues);
        return w.ToArray();
    }

    internal static IReadOnlyList<NativePacket> TownAreaEntry(LoadedCharacter loaded, ushort uid,
        NativeTownDefinition town, byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible)
    {
        var s = loaded.State;
        if (s.Village != town.Id || !town.Areas.TryGetValue(s.Area, out var area))
            throw new InvalidDataException("当前位置不属于原生 PVF 的城镇区域。");
        using var users = new PacketWriter();
        users.Byte(checked((byte)s.Village)); users.Byte(checked((byte)s.Area)); users.U16(1);
        users.U16(uid); users.U16(checked((ushort)s.X)); users.U16(checked((ushort)s.Y));
        users.Byte(s.Direction); users.Byte(visibleValues);
        var list = new List<NativePacket>();
        if (area.Type != "[gate]")
        {
            using var movement = new PacketWriter();
            movement.U16(uid); movement.Byte(checked((byte)s.Village)); movement.Byte(checked((byte)s.Area));
            movement.U16(checked((ushort)s.X)); movement.U16(checked((ushort)s.Y));
            movement.Byte(s.Direction); movement.Byte(visibleValues);
            list.Add(new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_AREA, movement.ToArray()));
        }
        list.Add(new(0, (ushort)NotificationType.ENUM_NOTIPACKET_AREA_USERS, users.ToArray()));
        return list;
    }

    internal static byte[] Minimum(LoadedCharacter loaded,ushort uid,ChannelDefinition channel,LocalAccount account,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, CharacterDisplayRules display = default)
    {
        var c=loaded.Character;var s=loaded.State;using var w=new PacketWriter();
        w.Byte(0);w.U16(1);w.U16(uid);w.Dstr(c.Name);w.Byte(c.Job);w.Byte(c.GrowType);w.Byte(display.RevisedExperience.HasValue ? CharacterDisplayRules.RevisedLevel : c.Level);
        w.Byte(c.PvpRecord.Grade);w.Byte(c.PvpRecord.Status);w.Byte(0);
        // MakeEquipList(false, mode=0) emits count, full-avatar overlay ID,
        // and UpgradeSeparate before the account byte and guild fields.
        InventoryPackets.CompactEquipment(w, s.Items.Where(item => item.Location == "equipment" && !item.Stackable)
            .Select(item => new EquipmentAppearance(item.Slot, item.ItemId, item.Attributes, item.AmplifyType != 0)), true, display.SuppressUpgrades);
        w.Byte(0);w.I32(0);w.Byte(0); // account flag, guild, private-store permission
        w.I32(0);w.Dstr([]);w.Byte(1); // creature id/name/alive
        w.Byte(0);w.I32(0);w.I32(c.BlacklistPoints); // premium12, PC-room, blacklist count
        w.Byte(0);w.Dstr([]); // guild level/name
        w.I32(0);w.Byte(account.Age>14?(byte)1:(byte)0);w.Byte(0);w.Byte(0);
        w.Byte(0);w.I32(0);w.Byte(0);w.U16(0);w.Byte(visibleValues); // expert/disguise/visible state
        w.I32(0);w.I32(0);w.I32(s.HelpControlRatio);w.Byte(s.Stamina);w.U16(s.UsedFatigue);w.Byte(checked((byte)channel.ServerGroup));
        w.U16(0);w.Byte(0);w.U16(0);w.Byte(unchecked((byte)s.SkillTreeIndex));w.Byte(0);w.Byte(0);w.Byte(0);w.Byte(0);
        return w.ToArray();
    }

    internal static byte[] Detail(LoadedCharacter loaded,ushort uid,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, byte manageLevel = 0, CharacterDisplayRules display = default)
    {
        var s=loaded.State;using var w=new PacketWriter();
        // USERINFO mode=1's packet wrapper is emitted before the native
        // make_basic_info(mode=1) record: mode byte, member count, then UID.
        // The record itself starts with the u16 unique id.
        w.Byte(1);w.U16(1);w.U16(uid);w.I32(display.RevisedExperience ?? s.Experience);
        w.I32(s.Stats.Length+1);w.Bytes(s.Stats);w.Byte(s.Stamina);w.Byte(0);
        var equipped=s.Items.Where(x=>x.Location=="equipment").OrderBy(x=>x.Slot).ToArray();
        w.Byte(checked((byte)equipped.Length));
        foreach(var item in equipped)
        {
            // ParseEquippedItemDetailList (IDA sub_5A3610) consumes the
            // complete ordinary-equipment header before Chronicle data:
            // slot, item, add-info, attr, avatar-select, clear-avatar,
            // enchant, amplify type/value, then third-Chronicle count.
            w.Byte(checked((byte)item.Slot));
            w.I32(item.ItemId);
            w.I32(item.WireAddInfo);
            w.Byte(InventoryPackets.AppearanceAttributes(item.Slot, item.Attributes, display.SuppressUpgrades));
            w.U16(checked((ushort)item.Durability)); // avatar_select
            w.I32(0); // clear-avatar
            w.I32(0); // enchant
            w.Byte(item.DisplayAmplifyType);
            w.U16(item.DisplayAmplifyValue);
            w.Byte(0); // third-Chronicle option count
            ItemTail(w);
        }
        w.I32(0);w.Byte(unchecked((byte)s.SkillTreeIndex)); // clone-title and selected skill tree
        for(int tree=0;tree<2;tree++){w.Byte(checked((byte)s.Skills.Length));foreach(var skill in s.Skills){w.Byte(skill.Id);w.Byte(skill.Level);}}
        w.Byte(0);w.Byte(0);w.Byte(0);w.Byte(0); // creature level, actor-entry counts, revenge, tower
        w.Byte(0); // CQuestShop::makePacket_BuyingStatusList: no saved purchases
        w.Byte((byte)((visibleValues & NativeGameOptionPackets.GrowAvatarVisibleFlag) != 0 ? 1 : 0));w.Byte(manageLevel);
        return w.ToArray();
    }

    internal static byte[] Experience(LoadedCharacter loaded)
    {
        // CUser::SendNotiPacket(EXP); current client sub_5990C0 reads the
        // complete 49-byte body, including the final two bonus categories.
        var s = loaded.State;
        using var w = new PacketWriter();
        w.Byte(loaded.Character.Level); w.I32(s.Experience);
        w.I32(0); w.I32(0); // no party/member bonus in the solo tutorial
        w.U16(checked((ushort)s.Sp)); w.U16(checked((ushort)s.Sp));
        w.U16(checked((ushort)s.Sfp)); w.U16(checked((ushort)s.Sfp));
        for (int i = 0; i < 7; i++) w.I32(0); // no PvP or optional EXP bonuses
        return w.ToArray();
    }

    private static byte[] ExpandedEquip(ushort uid)
    {
        using var w=new PacketWriter();
        w.U16(uid);
        for(byte slot=1;slot<=3;slot++){w.Byte(slot);w.Byte(0);w.I32(0);}
        return w.ToArray();
    }

    internal static IReadOnlyList<NativePacket> EnterDungeonSelection(LoadedCharacter loaded, ushort uid,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, byte manageLevel = 0, CharacterDisplayRules display = default)
    {
        var packets = new List<NativePacket>();
        void Noti(NotificationType type, byte[] body) => packets.Add(new NativePacket(0, (ushort)type, body));

        // Native CMD15 enters CParty::game_start.  goto_dungeon changes the
        // member state first, then the party broadcasts NOTI3 before the
        // basic-info and dungeon-picker packets.
        using (var state = new PacketWriter())
        {
            state.Byte(1); state.U16(uid); state.Byte(1);
            Noti(NotificationType.ENUM_NOTIPACKET_USER_STATE, state.ToArray());
        }

        Noti(NotificationType.ENUM_NOTIPACKET_USERINFO, Detail(loaded, uid, visibleValues, manageLevel, display));
        Noti(NotificationType.ENUM_NOTIPACKET_UDP_HOST, [0]);
        using (var w = new PacketWriter())
        {
            w.I32(0); // hell-party HP percent
            w.Byte(0); // no eligible hell quests
            w.Byte(0); // second NOTI27 member list
            w.Byte(1); w.U16(uid); w.Byte(0); w.I32(0); // native blank blood-dungeon block
            w.U16(0); w.Byte(0); // tower floor and notice
            Noti(NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON, w.ToArray());
        }
        return packets;
    }

    internal static IReadOnlyList<NativePacket> StartTutorialDungeon(
        TutorialScene scene, TutorialRoom startRoom)
    {
        var packets = new List<NativePacket>();
        void Noti(NotificationType type, byte[] body) => packets.Add(new NativePacket(0, (ushort)type, body));

        // CBattle_Field::MakePacket(NOTI28): dungeon/mode/maze, boss and
        // quest-stage positions, ridable count, tower layer, random buff,
        // champion flag and the canonical absent mission descriptor.
        using (var w = new PacketWriter())
        {
            w.U16(checked((ushort)scene.DungeonId));
            w.Byte(0); // normal difficulty
            w.Byte(checked((byte)scene.MazeIndex));
            w.Byte(checked((byte)scene.BossX)); w.Byte(checked((byte)scene.BossY));
            w.Byte(byte.MaxValue); w.Byte(byte.MaxValue); // PVF maze defaults: no quest-stage cell
            w.Byte(0); // normal dungeon mode
            w.Byte(0); // no ridable objects
            w.U16(0); w.Byte(11); // tower layer, native default random buff
            w.Byte(0); // champion-break disabled by this PVF entry
            w.I32(-1); w.Byte(0); w.Byte(0); w.Byte(0); // no optional mission
            Noti(NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO, w.ToArray());
        }

        // Native CParty::dungeon_start publishes the fatigue-acceleration
        // state immediately before START_MAP.  The 85A client consumes the
        // fixed u16 threshold/u8 state body even when the event is disabled.
        Noti(NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE,
            TutorialFatigueAccelerationState());
        packets.Add(new NativePacket(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP,
            TutorialMap(scene, startRoom)));
        return packets;
    }

    internal static NativePacket MoveTutorialDungeon(TutorialScene scene, TutorialRoom room)
    {
        // Native CParty::move_map sends only START_MAP after MoveMap succeeds.
        // Loading timers and finish-loading resets are server-side state; the
        // dungeon_start-only NOTI487 is not repeated between rooms.
        return new NativePacket(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP,
            TutorialMap(scene, room));
    }

    internal static byte[] TutorialFatigueAccelerationState()
    {
        using var w = new PacketWriter();
        w.U16(0); // native PVF event is disabled for this local 85A runtime
        w.Byte(0);
        return w.ToArray();
    }

    internal static byte[] TutorialMap(TutorialScene scene, TutorialRoom room)
    {
        int mapX = room.X; int mapY = room.Y; int mapId = room.MapId;
        if (!scene.Monsters.TryGetValue(mapId, out var monsters))
            throw new InvalidDataException($"The native tutorial map {mapId} has no PVF-owned monster table.");
        if (room.Monsters.Count > monsters.Length
            || room.Monsters.Values.Any(live => !monsters.Contains(live)))
            throw new InvalidDataException($"Tutorial room {mapId} runtime monsters do not match their PVF table.");

        // CBattle_Field::MakePacket(NOTI29) serializes the exact PVF map and
        // monster rows. Map art, tiles, and NPC scripts remain client-owned.
        using (var w = new PacketWriter())
        {
            w.Byte(checked((byte)mapX)); w.Byte(checked((byte)mapY));
            // MapInfo::completed_ selects a layered-map table, not the
            // cleared state. This tutorial uses only the ordinary map grid.
            // Client sub_58A7C0 @0x58AB71 branches on this byte.
            w.Byte(0);
            w.I32(room.Seed);
            w.Byte(0); w.Byte(0); w.I32(-1); // no hell mode, event, or mission resource
            w.Byte(1); // PVF MapInfo::map_clearable defaults true
            w.U16(checked((ushort)mapId)); w.Byte(checked((byte)room.Monsters.Count));
            foreach (var pair in room.Monsters.OrderBy(x => x.Value.SpawnOrder))
            {
                var monster = pair.Value;
                w.U16(0); // ordinary monsters have no hell-party group
                w.I32(monster.SpawnOrder);
                w.U16(pair.Key);
                w.I32(monster.Id); w.Byte(monster.Level); w.Byte(monster.Kind);
                w.Byte(0); w.Byte(0); // packet flag and stage type from the verified PVF rows
            }
            var groundItems = room.GroundItems.Snapshot;
            if (groundItems.Count > byte.MaxValue)
                throw new InvalidDataException("Native tutorial map item count exceeds the START_MAP byte field.");
            w.Byte(checked((byte)groundItems.Count));
            foreach (var groundItem in groundItems)
            {
                if (!groundItem.AmplifierResolved || groundItem.AmplifyType != groundItem.Item.DisplayAmplifyType
                    || groundItem.AmplifyValue != groundItem.Item.DisplayAmplifyValue
                    || (groundItem.Item.Attributes & 0xE0) != 0 || groundItem.Item.SealState != 0
                    || groundItem.Item.Count <= 0)
                    throw new InvalidDataException($"Tutorial ground item {groundItem.UniqueId} requires an unsupported START_MAP item owner.");
                w.Byte(unchecked((byte)groundItem.PacketValue01)); // object action index; monster drops keep the native zero
                w.U16(groundItem.UniqueId);
                w.I32(groundItem.Item.ItemId);
                w.I32(groundItem.Item.WireAddInfo);
                w.U16(checked((ushort)groundItem.Item.Durability));
                w.Byte(groundItem.AmplifyType);
                w.U16(groundItem.AmplifyValue);
            }
            w.Byte(0); // hell-party disabled
            w.Byte(0); // no currently visible ridable objects
            w.Byte(255); // ordinary single-member dungeon seat sentinel
            return w.ToArray();
        }
    }

    internal static int TutorialMapId(TutorialScene scene, int mapX, int mapY)
    {
        if ((mapX, mapY) == (scene.StartX, scene.StartY))
            return scene.StartMaps.Count == 1 ? scene.StartMaps[0] : throw new InvalidDataException("起始地图由副本会话从 PVF 候选项选定。");
        if (!scene.Maps.TryGetValue((mapX, mapY), out int[]? mapIds) || mapIds.Length != 1 || mapIds[0] <= 0)
            throw new InvalidDataException($"Native tutorial maze has no map at ({mapX},{mapY}).");
        return mapIds[0];
    }

    internal static byte[] TutorialEntryVanished(LoadedCharacter loaded, ushort uid,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible)
    {
        using var w = new PacketWriter();
        // GameWorld::goto_dungeon publishes the native area sentinel 255.
        w.U16(uid); w.Byte(checked((byte)loaded.State.Village)); w.Byte(255);
        w.U16(checked((ushort)loaded.State.X)); w.U16(checked((ushort)loaded.State.Y));
        w.Byte(loaded.State.Direction); w.Byte(visibleValues);
        return w.ToArray();
    }

    internal static byte[] TownPosition(ushort uid, TownPositionRequest request)
    {
        using var w = new PacketWriter(); w.U16(uid); w.U16(request.X); w.U16(request.Y);
        w.Byte(request.Direction); w.U16(request.Context); return w.ToArray();
    }

    internal static IReadOnlyList<NativePacket> ReturnFromTutorial(LoadedCharacter loaded, ushort uid,
        ChannelDefinition channel, LocalAccount account, NativeTownDefinition town,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, CharacterDisplayRules display = default)
    {
        // Area::insert_user(TOWN_AREA_GATE), GameWorld::out_from_dungeon,
        // then CParty::giveup_game's final make_basic_info(mode0).
        using var state = new PacketWriter(); state.Byte(1); state.U16(uid); state.Byte(0);
        return [..TownAreaEntry(loaded, uid, town, visibleValues),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE, state.ToArray()),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, Fatigue(loaded.State)),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE, TutorialFatigueAccelerationState()),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                Minimum(loaded, uid, channel, account, visibleValues, display))];
    }

    internal static byte[] Fatigue(WorldState state)
    {
        using var w = new PacketWriter(); w.U16(state.Fatigue); w.U16(state.MaximumFatigue); w.U16(state.UsedFatigue); w.U16(0);
        return w.ToArray();
    }

    internal static byte[] BossDeathChecked(TutorialBossCheckRequest request, TutorialBossCheckResult result)
    {
        using var w = new PacketWriter();
        if (result.Accepted) { w.Byte(1); w.Byte(result.Depleted ? (byte)1 : (byte)0); w.U16(request.MonsterUid); }
        else { w.Byte(0); w.Byte(21); }
        return w.ToArray();
    }

    internal static byte[] TutorialFinishLoading()
    {
        using var w = new PacketWriter(); w.I32(0); w.Byte(0); return w.ToArray();
    }

    internal static byte[] TutorialStoryPause(ushort uid, byte pauseState, byte storyType)
    {
        // Native Dispatcher_DungeonEventStoryPause response body:
        // unique ID, pause state and story type.
        using var w = new PacketWriter();
        w.U16(uid); w.Byte(pauseState); w.Byte(storyType);
        return w.ToArray();
    }

    internal static byte[] CreatureFeedList(WorldState state, int? slot = null)
    {
        using var w = new PacketWriter();
        var items = state.Items.Where(i => i.Location == "creature" && (slot == null || slot == i.Slot))
            .OrderBy(i => i.Slot).ToArray();
        w.Byte(7); w.U16(checked((ushort)items.Length));
        foreach (var item in items)
        {
            w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(item.Count);
            w.Byte(item.Attributes); w.U16(checked((ushort)item.Durability)); w.Byte(item.SealState);
            w.I32(0); w.Byte(0); w.U16(0); w.Byte(0); ItemTail(w);
        }
        return w.ToArray();
    }

    internal static byte[] Inventory(WorldState s)
    {
        using var w=new PacketWriter();var items=s.Items.Where(x=>x.Location=="main").OrderBy(x=>x.Slot).ToArray();
        w.Byte(0);w.U16(s.InventoryCapacity);w.U16(checked((ushort)(items.Length+3)));
        Currency(w,0,s.Money);Currency(w,1,s.Coins);Currency(w,2,s.WinPoints);
        foreach(var item in items) WriteInventoryItem(w, item);
        return w.ToArray();
    }
    internal static byte[] Cargo(WorldState state)
    {
        var items = state.Items.Where(item => item.Location == "cargo").OrderBy(item => item.Slot).ToArray();
        using var w = new PacketWriter();
        w.Byte(2); w.U16(state.CargoCapacity); w.U16(checked((ushort)items.Length));
        foreach (var item in items) WriteInventoryItem(w, item);
        return w.ToArray();
    }
    private static void WriteInventoryItem(PacketWriter w, WorldItem item)
    {
        w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(item.WireAddInfo);
        w.Byte(item.Attributes); w.U16(checked((ushort)item.Durability)); w.Byte(item.SealState); w.I32(0);
        w.Byte(item.DisplayAmplifyType); w.U16(item.DisplayAmplifyValue); w.Byte(0); ItemTail(w);
    }
    private static void Currency(PacketWriter w,ushort slot,int value)
    {
        w.U16(slot);w.I32(slot);w.I32(value);w.Byte(0);w.U16(0);w.Byte(0);w.I32(0);w.Byte(0);w.U16(0);w.Byte(0);ItemTail(w);
    }
    private static void ItemTail(PacketWriter w)
    {
        // PacketBuf::put_packet: no Chronicle/random options, upgrades, trade
        // restriction or equipment-growth state on these newly created items.
        w.I32(0);w.Byte(0);w.Byte(0);w.Byte(0);w.U16(0);w.Byte(0);
    }
    internal static byte[] Skills(LoadedCharacter loaded, NativeSkillCatalog catalog)
    {
        var s = loaded.State;
        using var w=new PacketWriter();
        for(int tree=0;tree<2;tree++)
        {
            w.U16(checked((ushort)s.Sp));w.Byte(checked((byte)s.Skills.Length));
            foreach(var skill in s.Skills)
            {
                w.Byte(skill.Slot); w.Byte(skill.Id); w.Byte(skill.Level);
                var command = s.SkillCommands.GetValueOrDefault(skill.Id) ?? catalog.Find(loaded.Character.Job, skill.Id)?.DefaultCommand;
                SkillPackets.WriteCommand(w, command ?? []);
            }
        }
        w.U16(checked((ushort)s.Sfp));w.U16(checked((ushort)s.Sfp));return w.ToArray();
    }
}
