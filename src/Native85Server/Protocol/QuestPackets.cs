using Native85Server.Data;

namespace Native85Server.Protocol;

internal readonly record struct QuestActionRequest(ushort Command, ushort QuestId, byte TriggerFlags = 0, bool Add = false,
    short SelectedReward = -1, short Multiplier = 1);
internal static class QuestPackets
{
    internal static byte[] AcceptableList(LoadedCharacter loaded, NativeQuestCatalog catalog)
    {
        var quests = catalog.Available(loaded).ToList();
        var urgent = catalog.WaitingUrgentQuest(loaded.State);
        if (urgent != null && !quests.Any(quest => quest.Id == urgent.Id)) quests.Add(urgent);
        if (quests.Count > ushort.MaxValue) throw new InvalidDataException("可接任务数量超出原生通知范围。");
        using var w = new PacketWriter();
        w.Byte(loaded.Character.Level);
        w.U16(checked((ushort)quests.Count));
        foreach (var quest in quests)
        {
            if (quest.Id is < 0 or > ushort.MaxValue) throw new InvalidDataException("可接任务编号超出原生通知范围。");
            w.U16(checked((ushort)quest.Id));
        }
        return w.ToArray();
    }

    internal static byte[] ReadUrgentRequest(byte[] body)
    {
        // Dispatcher_Req_Urgent_Quest::read consumes no command body.
        new PacketReader(body).EndWithCipherTail();
        return [];
    }

    internal static byte[] UrgentResult(int? questId, byte error)
    {
        using var w = new PacketWriter();
        w.Byte(questId is null ? (byte)0 : (byte)1);
        if (questId is int id) w.U16(checked((ushort)id));
        else w.Byte(error);
        return w.ToArray();
    }

    internal static QuestActionRequest ReadAction(byte[] body)
    {
        var r = new PacketReader(body); ushort command = r.U16(), quest = r.U16();
        byte flags = 0; bool add = false; short selected = -1, multiplier = 1;
        if (command == 33) { flags = r.Byte(); if (flags is 16 or 32 or 64) add = r.Byte() != 0; }
        else if (command == 34) { selected = unchecked((short)r.U16()); multiplier = unchecked((short)r.U16()); }
        else if (command is not (31 or 32)) throw new InvalidDataException("任务动作嵌入编号无效。");
        var request = new QuestActionRequest(command, quest, flags, add, selected, multiplier);
        r.EndWithCipherTail(); return request;
    }
    internal static byte[] ActionResult(ushort command, ushort questId, int trigger, byte error,
        IReadOnlyList<ItemGrant>? granted = null, WorldState? state = null)
    {
        using var w = new PacketWriter();
        if (error != 0) { w.Byte(0); w.Byte(error); }
        else
        {
            w.Byte(1); w.U16(questId);
            if (command == 31)
            {
                granted ??= [];
                w.I32(trigger); w.Byte(checked((byte)granted.Count));
                foreach (var item in granted)
                {
                    var stored = item.ItemId == 0 ? null : state?.Items.Single(entry => entry.Location == "main"
                        && entry.Slot == item.Slot && entry.ItemId == item.ItemId);
                    if (item.ItemId != 0 && stored == null) throw new InvalidDataException("任务依赖回调缺少实际插入物品。");
                    w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(item.ItemId == 0 || stored!.Stackable ? item.Count : stored.AdditionalInfo);
                }
            }
            else if (command == 33) w.I32(trigger);
        }
        return w.ToArray();
    }
    internal static byte[] FinishResult(ushort questId, QuestFinishResult result)
    {
        if (result.Error != 0) return [0, result.Error];
        if (result.Definition == null) throw new InvalidDataException("领奖结果缺少原生任务定义。");
        byte type = result.Definition.TriggerType switch
        {
            "[seeking]" => 0, "[seek n meet npc]" => 25,
            "[condition under clear]" => 1, "[hunt monster]" => 2, "[clear map]" => 3, "[meet npc]" => 4,
            "[hunt enemy]" => 6, "[use item]" => 10, "[amplify item]" => 15,
            "[disjoint item]" => 16, "[custom quest]" => 19,
            "[pvp rank]" => 5,
            _ when result.Definition.ReportsPvpAction => 24,
            _ when result.Definition.ChecksOwnedItemIndex => 18,
            _ => throw new InvalidDataException("当前领奖回调尚未核验该任务类型。")
        };
        using var w = new PacketWriter(); w.Byte(1); w.U16(questId); w.Byte(type); w.I32(result.Experience);
        if (type is 0 or 25)
        {
            w.Byte(checked((byte)result.Consumed.Count));
            foreach (var consumed in result.Consumed) { w.Byte(consumed.Space); w.U16(checked((ushort)consumed.Slot)); w.I32(consumed.Count); }
        }
        if (result.Definition.EquipmentSlotReward is int requestedSlot)
        {
            w.Byte(22); w.Byte(result.Loaded.State.ExpandedEquipmentSlots); w.Byte(unchecked((byte)requestedSlot));
            return w.ToArray();
        }
        if (result.Definition.RewardType is "[expert job]" or "[grow type]" or "[awakening type]")
        {
            w.Byte(result.Definition.RewardType switch { "[grow type]" => (byte)1, "[awakening type]" => (byte)2, _ => (byte)20 });
            w.Byte(checked((byte)result.Definition.RewardData[0]));
            for (int index = 0; index < 2; index++)
            {
                var before = result.ProgressBeforeQuestCompletion!.State.GetSkillTree(index).Skills;
                var granted = result.Loaded.State.GetSkillTree(index).Skills.Where(skill => !before.Contains(skill)).ToArray();
                w.Byte(checked((byte)granted.Length));
                foreach (var skill in granted) { w.Byte(skill.Slot); w.Byte(skill.Id); w.Byte(skill.Level); }
            }
            return w.ToArray();
        }
        if (result.Definition.RewardType is "[ridable]" or "[hell challenge]" or "[title]" or "[creature evolution]")
        {
            // Both branches end at the reward type in the native finish reader.
            w.Byte(result.Definition.RewardType switch { "[ridable]" => (byte)23, "[title]" => (byte)26, "[creature evolution]" => (byte)10, _ => (byte)3 });
            return w.ToArray();
        }
        w.Byte(0); // native reward_type=[item]
        w.Byte(checked((byte)result.Granted.Count));
        foreach (var item in result.Granted)
        {
            var stored = item.ItemId == 0 ? null : result.Loaded.State.Items.Single(entry => entry.Location == "main"
                && entry.Slot == item.Slot && entry.ItemId == item.ItemId);
            bool stackable = item.ItemId == 0 || stored!.Stackable;
            w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(stackable ? item.Count : stored!.AdditionalInfo);
            w.Byte(0); w.U16(0); w.I32(stored?.Stackable == true ? stored.Durability : 0);
        }
        return w.ToArray();
    }
    internal static byte[] Completions(WorldState state)
    {
        using var w=new PacketWriter();w.I32(state.ClearedQuests.Length);w.Bytes(state.ClearedQuests);return w.ToArray();
    }
    internal static byte[] QuestPoints(WorldState state)
    {
        using var w = new PacketWriter(); w.I32(state.QuestPoints); w.U16(state.QuestShopResets); w.Byte(0); return w.ToArray();
    }
    internal static byte[] MoneyFullNotification(QuestMoneyFull money)
    {
        if (money.Requested <= money.Inserted || money.Inserted < 0)
            throw new ArgumentOutOfRangeException(nameof(money));
        using var w = new PacketWriter(); w.Byte(4); w.I32(money.Requested); w.I32(money.Inserted); return w.ToArray();
    }
}
