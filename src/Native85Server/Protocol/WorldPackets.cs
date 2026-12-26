using System.Buffers.Binary;
using Native85Server.Data;
using Native85Server.Runtime;

namespace Native85Server.Protocol;

internal sealed record NativePacket(byte Class, ushort Id, byte[] Body);

internal static class WorldPackets
{
    internal static byte[] ItemMakingPoints(WorldState state)
    {
        using var w=new PacketWriter();
        w.Byte((byte)state.ItemMakingPoints.Length);
        for(byte category=0; category<state.ItemMakingPoints.Length; category++)
        {
            w.Byte(category);
            w.U16(state.ItemMakingPoints[category]);
        }
        return w.ToArray();
    }
    internal static IEnumerable<NativePacket> LetheTreeChanges(WorldState before, WorldState after)
    {
        int count = after.SkillTreeIndex == -1 ? 1 : 2;
        for (byte tree = 1; tree <= count; tree++)
        {
            byte prior = tree == 1 ? before.OneDayLetheState : before.OneDayLetheSecondState;
            byte current = tree == 1 ? after.OneDayLetheState : after.OneDayLetheSecondState;
            if (current == 1 && prior != 1)
                yield return new(0, (ushort)NotificationType.ENUM_NOTIPACKET_ONE_DAY_LETHE_INIT, [2, tree]);
            else if (prior == 1 && current == byte.MaxValue)
                yield return new(0, (ushort)NotificationType.ENUM_NOTIPACKET_ONE_DAY_LETHE_INIT, [1, tree]);
        }
    }

    internal static IReadOnlyList<NativePacket> Enter(LoadedCharacter loaded, ushort uid, ChannelDefinition channel,
        LocalAccount account, NativeTownDefinition town, NativeQuestCatalog quests, NativeSkillCatalog skills, NativePvpGrades grades,
        byte[]? pvpRooms,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, byte manageLevel = 0, CharacterDisplayRules display = default,
        NativePvfArchive? archive = null, NativeAccountCargo? accountCargo = null)
    {
        var s=loaded.State; var packets=new List<NativePacket>();
        void Noti(NotificationType type,byte[] bytes)=>packets.Add(new NativePacket(0,(ushort)type,bytes));
        if (accountCargo != null)
        {
            using var cargo = new PacketWriter();
            cargo.Byte(12); cargo.U16(checked((ushort)accountCargo.Capacity)); cargo.I32(accountCargo.Money);
            cargo.U16(checked((ushort)accountCargo.Items.Count));
            foreach (var item in accountCargo.Items) WriteInventoryItem(cargo, item);
            Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST, cargo.ToArray());
        }
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,Inventory(s));
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,AvatarList(s));
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,Cargo(s));
        Noti(NotificationType.ENUM_NOTIPACKET_CREATURE_ITEM_LIST,CreatureDetails(s, archive));
        Noti(NotificationType.ENUM_NOTIPACKET_ITEM_LIST,CreatureFeedList(s));
        Noti(NotificationType.ENUM_NOTIPACKET_USERINFO,Minimum(loaded,uid,channel,account,visibleValues,display));
        Noti(NotificationType.ENUM_NOTIPACKET_SKILLINFO,Skills(loaded, skills));
        Noti(NotificationType.ENUM_NOTIPACKET_USERINFO,Detail(loaded,uid,visibleValues,manageLevel,display,archive));
        // Area::insert_user's TOWN_AREA_GATE branch sends the area member
        // list with this user. USERINFO creates the user record; NOTI24's
        // sub_5A9EA0 attaches its actor to the actual town scene.
        foreach (var packet in TownAreaEntry(loaded, uid, town, visibleValues)) packets.Add(packet);
        Noti(NotificationType.ENUM_NOTIPACKET_EXPAND_EQUIPSLOT_INFO,ExpandedEquip(uid, s, display, archive));
        using(var w=new PacketWriter()){w.I32(s.ClearedQuests.Length);w.Bytes(s.ClearedQuests);Noti(NotificationType.ENUM_NOTIPACKET_CLEAR_QUEST_LIST,w.ToArray());}
        Noti(NotificationType.ENUM_NOTIPACKET_ACCEPTABLE_QUEST_LIST, QuestPackets.AcceptableList(loaded, quests));
        Noti(NotificationType.ENUM_NOTIPACKET_DUNGEON_PERMISSION, DungeonResultPackets.Permissions(s.DungeonPermissions ?? []));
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
            .Select(item => new EquipmentAppearance(item.Slot, item.ItemId, item.Attributes, item.AmplifyType != 0,
                item.Avatar?.Expansion ?? 0, item.Avatar?.FullOverlay == true, item.Forging, item.Avatar?.ClearAvatar ?? 0)), true, display.SuppressUpgrades);
        w.Byte(0);w.I32(s.GuildId);w.Byte(c.PrivateStorePermit ? (byte)1 : (byte)0);
        var pet = s.EquippedCreature;
        w.I32(pet?.ItemId ?? 0); w.Dstr(pet?.Creature?.NameBytes ?? []); w.Byte((byte)(pet?.Creature?.Stomach > 0 ? 1 : 0));
        w.Byte(display.PcRoom?(byte)1:(byte)0);w.I32(display.PcRoom?1:0);w.I32(c.BlacklistPoints);
        w.Byte(s.GuildLevel);w.Dstr(s.GuildName);
        w.I32(0);w.Byte(account.Age>14?(byte)1:(byte)0);w.Byte(display.PowerSide);w.Byte(display.JoinedPowerWar?(byte)1:(byte)0);
        w.Byte((byte)s.ExpertJobType);w.I32(s.ExpertJobExperience);
        w.Byte(display.Disguise?.Kind ?? 0);w.U16(display.Disguise?.Index ?? 0);w.Byte(visibleValues);
        w.I32(0);w.I32(0);w.I32(s.HelpControlRatio);w.Byte(s.Stamina);w.U16(s.UsedFatigue);w.Byte(checked((byte)channel.ServerGroup));
        w.U16(s.UserWarPoints);w.Byte(0);w.U16(0);w.Byte(unchecked((byte)s.SkillTreeIndex));w.Byte(0);w.Byte(0);w.Byte(0);w.Byte(0);
        return w.ToArray();
    }

    internal static byte[] Detail(LoadedCharacter loaded,ushort uid,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, byte manageLevel = 0, CharacterDisplayRules display = default,
        NativePvfArchive? archive = null)
    {
        using var w=new PacketWriter();
        w.Byte(1); w.U16(1);
        WriteDetail(w, loaded, uid, visibleValues, manageLevel, display, archive);
        return w.ToArray();
    }

    private static void WriteDetail(PacketWriter w, LoadedCharacter loaded, ushort uid, byte visibleValues,
        byte manageLevel, CharacterDisplayRules display, NativePvfArchive? archive)
    {
        var s = loaded.State;
        // USERINFO mode=1's packet wrapper is emitted before the native
        // make_basic_info(mode=1) record: mode byte, member count, then UID.
        // The record itself starts with the u16 unique id.
        w.U16(uid);w.I32(display.RevisedExperience ?? s.Experience);
        var stats=s.Stats;
        if(!display.RevisedExperience.HasValue && loaded.Character.InventoryPercent>0)
        {
            // CUser::make_charac_stat adds premium weight only to the outgoing snapshot.
            stats=stats.ToArray();
            uint basis=BinaryPrimitives.ReadUInt32LittleEndian(stats.AsSpan(58));
            uint extra=unchecked(basis*(uint)loaded.Character.InventoryPercent)/100;
            BinaryPrimitives.WriteUInt32LittleEndian(stats.AsSpan(58),unchecked(basis+extra));
        }
        w.I32(stats.Length+1);w.Bytes(stats);w.Byte(s.Stamina);w.Byte(s.ExpandedEquipmentSlots);
        WriteEquipmentList(w, s, "equipment", display);
        w.I32(s.VisibleCloneTitle(archive));w.Byte(unchecked((byte)s.SkillTreeIndex));
        for (int tree = 0; tree < 2; tree++)
        {
            var skills = s.GetSkillTree(tree).Skills;
            w.Byte(checked((byte)skills.Length));
            foreach (var skill in skills) { w.Byte(skill.Id); w.Byte(skill.Level); }
        }
        byte creatureLevel = 0;
        if (s.EquippedCreature is { } pet)
        {
            if (archive == null) throw new InvalidDataException("已穿戴宠物的详情需要当前 PVF。");
            var creatures = NativeCreatureCatalog.For(archive);
            creatureLevel = creatures.Level(creatures.Get(NativeItemCatalog.For(archive).Get(pet.ItemId).CreatureSpecies), pet.Creature!.Experience);
        }
        w.Byte(creatureLevel);
        if (archive == null) w.Byte(0);
        else NativeDungeonEntryCounts.For(archive).Write(w,s);
        w.Byte(0);w.Byte((byte)Math.Min(255,s.Despair.Entries));
        if (s.QuestShopPurchases.Count == 0) w.Byte(0);
        else NativeQuestShop.For(archive ?? throw new InvalidDataException("QP 属性列表需要当前 PVF。")).WritePurchases(w,s);
        w.Byte((byte)((visibleValues & NativeGameOptionPackets.GrowAvatarVisibleFlag) != 0 ? 1 : 0));w.Byte(manageLevel);
    }

    internal static byte[] Experience(LoadedCharacter loaded, NativeHuntingExperience hunting = default)
    {
        // CUser::SendNotiPacket(EXP); current client sub_5990C0 reads the
        // complete 49-byte body, including the final two bonus categories.
        var s = loaded.State;
        using var w = new PacketWriter();
        w.Byte(loaded.Character.Level); w.I32(s.Experience);
        w.I32(hunting.PartyBonus); w.I32(0);
        var first = s.GetSkillTree(0); var second = s.GetSkillTree(1);
        w.U16(unchecked((ushort)first.Sp)); w.U16(unchecked((ushort)second.Sp));
        w.U16(unchecked((ushort)first.Sfp)); w.U16(unchecked((ushort)second.Sfp));
        w.I32(s.WinPoints); w.I32(hunting.AccelerationBonus); w.I32(0); // Win point balance, fatigue acceleration, Seria
        w.I32(hunting.WeekendBonus); w.I32(hunting.PremiumBonus); w.I32(0); w.I32(0);
        return w.ToArray();
    }

    private static void WriteEquipmentList(PacketWriter w, WorldState state, string location, CharacterDisplayRules display)
    {
        var equipped = state.Items.Where(item => item.Location == location).OrderBy(item => item.Slot).ToArray();
        w.Byte(checked((byte)equipped.Length));
        foreach(var item in equipped)
        {
            // ParseEquippedItemDetailList (IDA sub_5A3610) consumes the
            // complete ordinary-equipment header before Chronicle data:
            // slot, item, add-info, attr, avatar-select, clear-avatar,
            // enchant, amplify type/value, then third-Chronicle count.
            w.Byte(checked((byte)item.Slot));
            w.I32(item.ItemId);
            w.I32(item.Avatar?.Remaining(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) ?? item.WireAddInfo);
            w.Byte(InventoryPackets.AppearanceAttributes(item.Slot, item.Attributes, display.SuppressUpgrades));
            w.U16(checked((ushort)item.Durability)); // avatar_select
            w.I32(item.Avatar?.ClearAvatar ?? 0);
            w.I32(item.Enchantment);
            w.Byte(item.DisplayAmplifyType);
            w.U16(item.DisplayAmplifyValue);
            if (item.Avatar is { } avatar) WriteAvatarData(w,avatar);
            if (item.Creature != null) w.I32(item.Creature.RemainingSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            WriteChronicle(w,item);
            ItemTail(w, item);
        }
    }
    private static void WriteStrikerSkills(PacketWriter w,WorldState state)
    {
        var skills=state.Skills.OrderBy(s=>s.Slot).ToArray();
        w.Byte(checked((byte)skills.Length));
        foreach(var skill in skills) { w.Byte(skill.Slot);w.Byte(skill.Id);w.Byte(skill.Level); }
    }
    internal static byte[] StrikerSkills(byte slot,LoadedCharacter role)
    {
        using var w=new PacketWriter();w.Byte(1);w.Byte(slot);w.Byte(role.Character.Job);
        w.Byte(unchecked((byte)role.Character.FirstGrowType)); WriteStrikerSkills(w,role.State);return w.ToArray();
    }
    internal static byte[] Strikers(IEnumerable<(ushort Uid,SelectedStriker Striker)> candidates,
        CharacterDisplayRules display,NativePvfResources resources)
    {
        var members=candidates.ToArray();using var w=new PacketWriter();w.U16(checked((ushort)members.Length));
        foreach(var (uid,selection) in members)
        {
            var partner=selection.Partner;var role=partner.Character;
            w.U16(uid);w.Dstr(role.Name);w.Byte(role.Level);w.Byte(role.Job);w.Byte(role.GrowType);w.Byte(selection.Skill);
            w.I32(partner.State.Stats.Length);w.Bytes(partner.State.Stats);
            WriteEquipmentList(w,partner.State,"equipment",display);w.I32(partner.State.VisibleCloneTitle(resources.Archive));
            WriteStrikerSkills(w,partner.State);resources.QuestShop.WritePurchases(w,partner.State);
        }
        return w.ToArray();
    }

    internal static byte[] ExpandedEquip(ushort uid, WorldState state, CharacterDisplayRules display, NativePvfArchive? archive)
    {
        using var w = new PacketWriter();
        w.U16(uid);
        w.Byte(state.ChannelEquipmentSet == 1 ? (byte)0 : (byte)1);
        WriteEquipmentList(w, state, "reserve_equipment", display);
        // Each full list updates the same client-side clone title, including empty sets.
        int title = state.VisibleCloneTitle(archive);
        w.I32(title);
        for (byte slot = 2; slot <= 3; slot++)
        {
            w.Byte(slot);
            w.Byte(0);
            w.I32(title);
        }
        return w.ToArray();
    }

    internal static IReadOnlyList<NativePacket> EnterDungeonSelection(LoadedCharacter loaded, ushort uid,
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, byte manageLevel = 0, CharacterDisplayRules display = default,
        NativePvfArchive? archive = null,int? bloodJackpot=null) =>
        EnterDungeonSelection([new(loaded, uid, visibleValues, manageLevel)], 0, display, archive,bloodJackpot,loaded);

    internal readonly record struct DungeonMember(LoadedCharacter Character, ushort Uid, byte Visibility, byte ManageLevel,byte Seat=0);

    internal static IReadOnlyList<NativePacket> EnterDungeonSelection(IReadOnlyList<DungeonMember> members,
        byte hostSeat, CharacterDisplayRules display, NativePvfArchive? archive,int? bloodJackpot=null,LoadedCharacter? manager=null,
        int hellPercent=0)
    {
        var packets = new List<NativePacket>();
        void Noti(NotificationType type, byte[] body) => packets.Add(new NativePacket(0, (ushort)type, body));

        // Native CMD15 enters CParty::game_start.  goto_dungeon changes the
        // member state first, then the party broadcasts NOTI3 before the
        // basic-info and dungeon-picker packets.
        using (var state = new PacketWriter())
        {
            state.Byte(checked((byte)members.Count));
            foreach (var member in members) { state.U16(member.Uid); state.Byte(1); }
            Noti(NotificationType.ENUM_NOTIPACKET_USER_STATE, state.ToArray());
        }

        using (var details = new PacketWriter())
        {
            details.Byte(1); details.U16(checked((ushort)members.Count));
            foreach (var member in members)
                WriteDetail(details, member.Character, member.Uid, member.Visibility, member.ManageLevel, display, archive);
            Noti(NotificationType.ENUM_NOTIPACKET_USERINFO, details.ToArray());
        }
        Noti(NotificationType.ENUM_NOTIPACKET_UDP_HOST, [hostSeat]);
        using (var w = new PacketWriter())
        {
            manager??=members[0].Character;
            var world=archive==null ? null : NativeWorldMapCatalog.For(archive).AtArea(NativeTownCatalog.For(archive),
                manager.State.Village,manager.State.Area);
            var dungeons=archive==null ? null : NativeDungeonCatalog.For(archive);
            bool tower=world!=null && world.ExistingDungeonIds.Any(id=>dungeons!.Get(id).DeathTowerMaps.Count!=0);
            var bloodMaps=tower ? world!.Dungeons.Where(r=>world.ExistingDungeonIds.Contains(r.DungeonId) &&
                dungeons!.Get(r.DungeonId).BloodDungeonType==1).Select(r=>r.DungeonId).ToArray() : [];
            var policy=tower ? NativeBloodAdmission.For(archive!) : null;
            w.I32(hellPercent);
            var missing=world?.HellEnabled==true ? members.Where(m=>world.HellQuests.Any(q=>
                (uint)q>=m.Character.State.ClearedQuests.Length || m.Character.State.ClearedQuests[q]!=1))
                .Select(m=>m.Seat).Order().ToArray() : [];
            w.Byte(checked((byte)missing.Length));
            foreach(byte seat in missing) w.U16(seat);
            w.Byte(0); // second NOTI27 member list
            w.Byte(checked((byte)members.Count));
            foreach (var member in members)
            {
                w.U16(member.Uid);w.Byte(checked((byte)bloodMaps.Length));
                foreach(int id in bloodMaps)
                {
                    int used=member.Character.State.UsedDungeonEntries.GetValueOrDefault(id);
                    w.U16(checked((ushort)id));w.I32(policy!.Fee(member.Character.Character.Level,used));w.I32(used);
                }
            }
            w.I32(tower ? bloodJackpot ?? policy!.Jackpot : 0);
            w.U16(tower ? checked((ushort)NativeDespairTower.For(archive!).Next(manager.State.Despair)) : (ushort)0); w.Byte(0);
            Noti(NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON, w.ToArray());
        }
        return packets;
    }

    internal static IReadOnlyList<NativePacket> StartTutorialDungeon(
        TutorialScene scene, TutorialRoom startRoom, DungeonMission? mission = null)
    {
        var packets = new List<NativePacket>();
        void Noti(NotificationType type, byte[] body) => packets.Add(new NativePacket(0, (ushort)type, body));

        // CBattle_Field::MakePacket(NOTI28): dungeon/mode/maze, boss and
        // quest-stage positions, ridable count, tower layer, random buff,
        // champion flag and the canonical absent mission descriptor.
        using (var w = new PacketWriter())
        {
            w.U16(checked((ushort)scene.DungeonId));
            w.Byte(scene.Difficulty);
            w.Byte(checked((byte)scene.MazeIndex));
            w.Byte(checked((byte)scene.BossX)); w.Byte(checked((byte)scene.BossY));
            w.Byte(unchecked((byte)(scene.SealCell?.X??-1))); w.Byte(unchecked((byte)(scene.SealCell?.Y??-1)));
            w.Byte(scene.Practice ? (byte)1 : (byte)0);
            w.Byte((byte)scene.Ridables.Length);
            foreach(var obj in scene.Ridables) {w.Byte(obj.MapX);w.Byte(obj.MapY);}
            w.U16(checked((ushort)scene.TowerFloor)); w.Byte(11);
            w.Byte(scene.ChampionBreak==null ? (byte)0 : (byte)1);
            if (mission == null) { w.I32(-1); w.Zeros(3); }
            else mission.Describe(w);
            Noti(NotificationType.ENUM_NOTIPACKET_DUNGEON_INFO, w.ToArray());
        }

        // Native CParty::dungeon_start publishes the fatigue-acceleration
        // state immediately before START_MAP.  The 85A client consumes the
        // fixed u16 threshold/u8 state body even when the event is disabled.
        Noti(NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE,
            TutorialFatigueAccelerationState());
        packets.Add(new NativePacket(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP,
            TutorialMap(scene, startRoom, mission)));
        return packets;
    }

    internal static NativePacket MoveTutorialDungeon(TutorialScene scene, TutorialRoom room, DungeonMission? mission = null)
    {
        // Native CParty::move_map sends only START_MAP after MoveMap succeeds.
        // Loading timers and finish-loading resets are server-side state; the
        // dungeon_start-only NOTI487 is not repeated between rooms.
        return new NativePacket(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP,
            TutorialMap(scene, room, mission));
    }

    internal static byte[] TutorialFatigueAccelerationState()
    {
        using var w = new PacketWriter();
        w.U16(0); // The recipient's session supplies its pinned event threshold and individual state before sending.
        w.Byte(0);
        return w.ToArray();
    }

    private static void WriteMapHeader(PacketWriter w, TutorialScene scene, TutorialRoom room, DungeonMission? mission)
    {
        w.Byte(checked((byte)room.X)); w.Byte(checked((byte)room.Y));
        w.Byte(room.Layer>0 ? (byte)1 : (byte)0); // completed_ selects the layered grid.
        w.I32(room.Seed);
        w.Byte(scene.HellDifficulty); w.Byte(scene.HellEvent); w.I32(mission?.Resource(room) ?? -1);
    }

    internal static NativePacket RevisitDungeonRoom(TutorialScene scene, TutorialRoom room, DungeonMission? mission)
    {
        using var w = new PacketWriter();
        WriteMapHeader(w, scene, room, mission);
        w.Byte(0); // Reuse the client's room, including passive objects and ground UIDs.
        WriteRidables(w,scene,room); w.Byte(255);
        return new NativePacket(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP, w.ToArray());
    }

    internal static byte[] TutorialMap(TutorialScene scene, TutorialRoom room, DungeonMission? mission = null)
    {
        int mapX = room.X; int mapY = room.Y; int mapId = room.MapId;
        var monsters = scene.RoomMonsters(mapX, mapY, mapId);
        var events = scene.EventActors(mapX, mapY, mapId, monsters.Length);
        var templates = monsters.Concat(events).ToHashSet();
        if(room.GmSummon!=null) templates.Add(room.GmSummon);
        bool IsConfigured(TutorialMonster live)
        {
            if (templates.Contains(live)) return true;
            if (live.Kind != 1 || live.SpecialObjectIndex.HasValue) return false;
            var ordinary = live with { Kind = 0 };
            return ordinary.SpawnOrder < 10000 && ordinary.ChampionCandidate && templates.Contains(ordinary);
        }
        if (room.Monsters.Count > monsters.Length + events.Length+(room.GmSummon==null?0:1) || room.Monsters.Values.Any(live => !IsConfigured(live)))
            throw new InvalidDataException($"Tutorial room {mapId} runtime monsters do not match their PVF table.");

        // CBattle_Field::MakePacket(NOTI29) serializes the exact PVF map and
        // monster rows. Map art, tiles, and NPC scripts remain client-owned.
        using (var w = new PacketWriter())
        {
            WriteMapHeader(w, scene, room, mission);
            w.Byte(1); // PVF MapInfo::map_clearable defaults true
            w.U16(checked((ushort)mapId)); w.Byte(checked((byte)room.Monsters.Count));
            foreach (var pair in room.Monsters.OrderBy(x => x.Key))
            {
                var monster = pair.Value;
                w.U16(monster.HellGroupOrder);
                w.I32(monster.SpawnOrder);
                w.U16(pair.Key);
                w.I32(monster.Id); w.Byte(monster.Level); w.Byte(monster.Kind);
                w.Byte(monster.IsSpecialMapActor ? (byte)1 : (byte)0);
                w.Byte(monster.SpecialObjectIndex.GetValueOrDefault());
            }
            var groundItems = room.GroundItems.Snapshot;
            if (groundItems.Count > byte.MaxValue)
                throw new InvalidDataException("Native tutorial map item count exceeds the START_MAP byte field.");
            w.Byte(checked((byte)groundItems.Count));
            foreach (var groundItem in groundItems)
            {
                if (!groundItem.AmplifierResolved || groundItem.AmplifyType != groundItem.Item.DisplayAmplifyType
                    || groundItem.AmplifyValue != groundItem.Item.DisplayAmplifyValue
                    || !groundItem.PlayerDropped && ((groundItem.Item.Attributes & 0xE0) != 0 ||
                        groundItem.Item.SealState > (groundItem.Item.Stackable ? 0 : 1))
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
            w.Byte(scene.HellDifficulty==0 ? (byte)0 : (byte)1);
            WriteRidables(w,scene,room);
            w.Byte(255); // ordinary single-member dungeon seat sentinel
            return w.ToArray();
        }
    }

    private static void WriteRidables(PacketWriter w,TutorialScene scene,TutorialRoom room)
    {
        var visible=room.Ridables.Where(o=>room.Visible(o,scene.RegenerateRidables)).ToArray();
        w.Byte((byte)visible.Length);
        foreach(var o in visible) { w.I32(o.X);w.I32(o.Y);w.I32(o.Id);w.I32(o.Team); }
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
        byte visibleValues = NativeGameOptionPackets.CharacterBaseVisible, CharacterDisplayRules display = default,
        bool giveupPenalty = false)
    {
        // Area::insert_user(TOWN_AREA_GATE), GameWorld::out_from_dungeon,
        // then CParty::giveup_game's final make_basic_info(mode0).
        using var state = new PacketWriter(); state.Byte(1); state.U16(uid); state.Byte(0);
        return [..TownAreaEntry(loaded, uid, town, visibleValues),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE, state.ToArray()),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_FATIGUE, Fatigue(loaded.State)),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USER_FATIGUE_ACCELERATION_STATE, TutorialFatigueAccelerationState()),
            ..(giveupPenalty ? new NativePacket[] { new(0, (ushort)NotificationType.ENUM_NOTIPACKET_FAIL_CLEAR_DUNGEON, [loaded.State.Stamina]) }
                : Array.Empty<NativePacket>()),
            new(0, (ushort)NotificationType.ENUM_NOTIPACKET_USERINFO,
                Minimum(loaded, uid, channel, account, visibleValues, display))];
    }

    internal static byte[] ItemDictionary(WorldState state)
    {
        var flags = state.ItemDictionaryFlags;
        if (flags == null || flags.Length > 5000)
            throw new InvalidDataException("物品词典标志超出角色存档范围。");
        int length = Array.FindLastIndex(flags, value => value != 0) + 1;
        using var writer = new PacketWriter();
        writer.I32(length);
        writer.Bytes(flags[..length]);
        return writer.ToArray();
    }

    internal static byte[] Fatigue(WorldState state)
    {
        using var w = new PacketWriter(); w.U16(state.Fatigue); w.U16(state.MaximumFatigue); w.U16(state.UsedFatigue); w.U16(state.GrowthBuff);
        return w.ToArray();
    }

    internal static byte[] Profession(WorldState state,NativeExpertJobCatalog jobs)
    {
        using var w = new PacketWriter();
        w.Byte(state.ExpertGiveups); w.Byte((byte)state.ExpertJobType);
        if (state.ExpertJobType == 3) { w.I32(state.DisjointGrade+1); w.I32(state.DisjointEndurance); }
        else if (state.ExpertJobType != 0)
        {
            var recipes = jobs.Recipes(state.ExpertJobType).Where(r => state.LearnedRecipeSlots.Contains(r.Index) && r.Book != 0).OrderBy(r => r.Index).ToArray();
            w.Byte(checked((byte)recipes.Length));
            foreach (var recipe in recipes) w.I32(recipe.Book);
        }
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

    internal static byte[] CreatureDetails(WorldState state, NativePvfArchive? archive, int? slot = null)
    {
        var pets = state.Items.Where(i => i.Creature is { Egg: false } && (slot == null || i.Location == "creature" && i.Slot == slot))
            .OrderBy(i => i.AdditionalInfo).ToArray();
        using var w = new PacketWriter();
        w.Byte(checked((byte)pets.Length));
        foreach (var item in pets)
        {
            if (archive == null) throw new InvalidDataException("宠物详情需要当前 PVF。");
            var def = NativeItemCatalog.For(archive).Get(item.ItemId);
            var catalog = NativeCreatureCatalog.For(archive);
            var script = catalog.Get(def.CreatureSpecies);
            var pet = item.Creature!;
            w.I32(item.AdditionalInfo); w.Byte(pet.Stomach); w.Byte(script.UsesGrowthItems ? (byte)1 : (byte)0);
            if (script.UsesGrowthItems)
            {
                w.I32((short)(pet.Experience >> 16)); w.Byte(10); w.Byte(unchecked((byte)pet.Experience));
            }
            else w.I32(pet.Experience);
            w.Byte(catalog.Level(script, pet.Experience)); w.Dstr(pet.NameBytes); w.Byte(0);
        }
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
            w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(item.WireAddInfo);
            w.Byte(item.Attributes); w.U16(checked((ushort)item.Durability)); w.Byte(item.SealState);
            w.I32(0); w.Byte(0); w.U16(0);
            if (item.Creature is { } creature)
            {
                w.I32(creature.RemainingSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
            }
            w.Byte(0); ItemTail(w, item);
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
    internal static void WriteAvatarData(PacketWriter w, AvatarInstance avatar)
    {
        w.I32(30); w.Bytes(avatar.Sockets); w.I32(4); w.U32(avatar.Expansion);
    }
    internal static byte[] AvatarList(WorldState state, int? slot = null)
    {
        var items = state.Items.Where(i=>i.Location=="avatar" && (!slot.HasValue || i.Slot==slot)).OrderBy(i=>i.Slot).ToArray();
        using var w = new PacketWriter();
        w.Byte(1); w.U16(checked((ushort)items.Length));
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var item in items)
        {
            var avatar = item.Avatar ?? throw new InvalidDataException("时装实例缺失。");
            w.U16((ushort)item.Slot); w.I32(item.ItemId); w.I32(avatar.Remaining(now));
            w.Byte(item.Attributes); w.U16((ushort)item.Durability); w.Byte(item.SealState); w.I32(item.Enchantment);
            w.Byte(0); w.U16(0); WriteAvatarData(w,avatar); w.Byte(0); ItemTail(w, item);
        }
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
        w.Byte(item.Attributes); w.U16(checked((ushort)item.Durability)); w.Byte(item.SealState); w.I32(item.Enchantment);
        w.Byte(item.DisplayAmplifyType); w.U16(item.DisplayAmplifyValue); WriteChronicle(w,item); ItemTail(w, item);
    }
    private static void Currency(PacketWriter w,ushort slot,int value)
    {
        w.U16(slot);w.I32(slot);w.I32(value);w.Byte(0);w.U16(0);w.Byte(0);w.I32(0);w.Byte(0);w.U16(0);w.Byte(0);ItemTail(w);
    }
    internal static void ItemTail(PacketWriter w, WorldItem? item = null)
    {
        w.I32(0); // Chronicle value
        if (item?.RandomOptions is { } options) options.Write(w);
        else w.Byte(0);
        w.Byte(item?.Forging ?? 0);w.Byte(0);w.U16(item?.GrowthProgress ?? 0);w.Byte(item?.GrowthFatigue ?? 0);
    }
    internal static void WriteChronicle(PacketWriter w,WorldItem? item)
    {
        if(item is not {ChronicleSkills:>0}) {w.Byte(0);return;}
        int count=item.ChronicleSkills>255 ? 2 : 1;
        w.Byte((byte)count);
        for(int i=0;i<count;i++)
        {
            int flags=(item.ChronicleSkills>>(i*8))&255;
            w.I32(1254+((flags>>1)&3));w.Byte(item.ChronicleJob);w.Byte(item.ChronicleGrow);
            w.Byte(item.ChroniclePart);w.Byte((byte)(flags>>3));
        }
    }
    internal static byte[] Skills(LoadedCharacter loaded, NativeSkillCatalog catalog)
    {
        var s = loaded.State;
        using var w=new PacketWriter();
        for(int tree=0;tree<2;tree++)
        {
            var saved = s.GetSkillTree(tree);
            w.U16(unchecked((ushort)saved.Sp));w.Byte(checked((byte)saved.Skills.Length));
            foreach(var skill in saved.Skills)
            {
                w.Byte(skill.Slot); w.Byte(skill.Id); w.Byte(skill.Level);
                var command = s.SkillCommands.GetValueOrDefault(skill.Id) ?? catalog.Find(loaded.Character.Job, skill.Id)?.DefaultCommand;
                SkillPackets.WriteCommand(w, command ?? []);
            }
        }
        w.U16(unchecked((ushort)s.GetSkillTree(0).Sfp));w.U16(unchecked((ushort)s.GetSkillTree(1).Sfp));return w.ToArray();
    }
}
