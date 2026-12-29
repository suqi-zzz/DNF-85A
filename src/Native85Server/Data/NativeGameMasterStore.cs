namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal void RefundInvasionFatigue(IEnumerable<int> characters)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Fatigue',MAX(0,json_extract(document,'$.Fatigue')-5)) WHERE character_id=$id";
        var id=cmd.Parameters.Add("$id",Microsoft.Data.Sqlite.SqliteType.Integer);
        foreach(int character in characters)
        {
            id.Value=character;
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException($"城镇防守疲劳返还缺少角色 {character}。");
        }
        tx.Commit();
    }
    internal LoadedCharacter GmPcRoomDay(LocalCharacter role,NativePvfResources resources)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        using var c=db.CreateCommand();c.Transaction=tx;
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        c.CommandText="""
            INSERT INTO native_account_contracts(account_id,realm,type,start_utc,end_utc,restrict_code)
            VALUES($account,$realm,12,$now,$end,0) ON CONFLICT(account_id,realm,type)
            DO UPDATE SET start_utc=$now,end_utc=MAX(end_utc,$end)
            """;
        c.Parameters.AddWithValue("$account",role.AccountId);c.Parameters.AddWithValue("$realm",ChannelCatalog.ActiveServerGroup);
        c.Parameters.AddWithValue("$now",now);c.Parameters.AddWithValue("$end",now+86400);c.ExecuteNonQuery();
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var limit=owner.Character.TotalFatigueLimit(resources.Fatigue.Maximum(MaximumFatigueFactor,WeekendFatigueEvent));
        owner=owner with {State=owner.State with {MaximumFatigue=limit}};
        SaveWorldDocument(db,tx,role.Id,owner.State);
        tx.Commit();return owner;
    }

    internal (LoadedCharacter Owner,int Parts,int[] AvatarSlots) GmGiveSet(LocalCharacter role,NativePvfResources resources,int top)
    {
        var gear=NativeEquipmentPartSets.For(resources.Archive).Resolve(top,role.Job);
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        if(gear==null) return (owner,0,[]);
        var state=owner.State;
        int[] slots=[];
        if(gear[0].Avatar!=null)
        {
            slots=Enumerable.Range(0,105).Except(state.Items.Where(i=>i.Location=="avatar").Select(i=>i.Slot)).Take(gear.Length).ToArray();
            if(slots.Length!=gear.Length) return (owner,0,[]);
            var result=state.Items.ToList();
            for(int i=0;i<gear.Length;i++)
            {
                var definition=gear[i].Avatar!;
                var option=definition.Options.FirstOrDefault(o=>o.Days is 0 or 365);
                if(option==null) return (owner,0,[]);
                byte ability=definition.AbilityKeys.Order().FirstOrDefault();
                result.Add(CreateAvatar(db,tx,gear[i],role.Id,slots[i],ability,option,_clock.GetUtcNow().ToUnixTimeSeconds()));
            }
            state=state with {Items=result.ToArray()};
        }
        else
        {
            var instances=new List<WorldItem>();
            foreach(var item in gear)
            {
                if(!item.RandomOption) instances.Add(NativeItemFactory.Standalone.CreateDefault(item,1,0));
                else if(resources.OptionGive.Generate(item) is { } options)
                    instances.Add(NativeItemFactory.Standalone.CreateRandomOptionEquipment(item,0,options));
                else return (owner,0,[]);
            }
            if(!TryInsertPreparedItems(state,instances,NativeItemCatalog.For(resources.Archive),out var inserted)) return (owner,0,[]);
            state=inserted.State;
        }
        SaveWorldAndItems(db,tx,role.Id,state); tx.Commit();
        return (owner with {State=state},gear.Length,slots);
    }

    internal LoadedCharacter? GmSetItemSkill(LocalCharacter role, NativePvfResources resources, int category, int points)
    {
        const string path = "etc/itemmakingskill.etc";
        var tokens = resources.Archive.Tokens(path);
        int first = NativePvfSections.FindUnique(tokens,path,"[itemmaking exp limit]")+1;
        int end = NativePvfSections.FindUnique(tokens,path,"[/itemmaking exp limit]");
        if (end <= first || (end-first)%2 != 0) throw new InvalidDataException(path+" [itemmaking exp limit]");
        int upper = tokens[end-2].ScanInt(path);
        if (points > upper) return null;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        for (int i=first; i<end && owner.Character.Level<NativeExperience.MaximumLevel; i+=2)
        {
            int limit=tokens[i].ScanInt(path), level=tokens[i+1].ScanInt(path);
            if (owner.Character.Level<level && points>limit) { points=limit; break; }
        }
        var skills=(ushort[])owner.State.ItemMakingPoints.Clone();
        skills[category]=checked((ushort)points);
        var state=owner.State with {ItemMakingPoints=skills};
        SaveWorldDocument(db,tx,role.Id,state); tx.Commit();
        return owner with {State=state};
    }

    internal LoadedCharacter GmChangeBalance(LocalCharacter role, NativePvfResources resources, NativeGmOperation op, int amount)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        var state = owner.State;
        if (op == NativeGmOperation.ConsumeFatigue)
        {
            owner = ChargeRoomFatigue(db, tx, owner, resources.Luck, resources.Fatigue, baseCost: amount).Owner;
        }
        else
        {
            state = op switch
            {
                NativeGmOperation.Coin when amount == 0 => state with { Coins = 0, PaidCoins = 0, EventCoins = 0 },
                NativeGmOperation.Coin => state with { Coins = state.Coins - Math.Min(amount, state.OrdinaryCoins) },
                NativeGmOperation.Luck => state with { LuckPoint = amount },
                NativeGmOperation.UserWarPoints => state with { UserWarPoints=(ushort)Math.Min(9999,state.UserWarPoints+amount) },
                NativeGmOperation.HelpRatio => state with { HelpControlRatio = checked(100 * amount) },
                NativeGmOperation.SetFatigue => state with { Fatigue = checked((ushort)(state.MaximumFatigue - amount)) },
                _ => throw new ArgumentOutOfRangeException(nameof(op))
            };
            SaveWorldDocument(db, tx, role.Id, state);
            owner = owner with { State = state };
        }
        tx.Commit();
        return owner;
    }

    internal (LoadedCharacter Owner, ExpertProgress Progress) GmExpertExperience(LocalCharacter role, NativePvfResources resources, int amount)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        if (owner.State.ExpertJobType == 0) return (owner, ExpertProgress.None);
        var state = resources.ExpertJobs.AwardExperience(owner.Character, owner.State, amount, out var progress);
        if (progress != ExpertProgress.None) SaveWorldDocument(db, tx, role.Id, state);
        tx.Commit();
        return (owner with { State = state }, progress);
    }

    internal LoadedCharacter GmChangeGrowth(LocalCharacter role, NativePvfResources rules, int kind, int value)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var template = rules.Templates[role.Job];
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, template, rules.Archive);
        int first = kind == 1 ? value : owner.Character.FirstGrowType;
        int second = kind == 1 ? 0 : value;
        var grants = NativeCharacterSkillGrants.For(rules.Archive);
        if (first is < 0 or > 5 || second is < 0 or > 2 || !grants.HasGrowthStage(role.Job, first, second)) return owner;
        byte growth = (byte)((owner.Character.GrowType & 128) | first | second << 4);
        if (growth == owner.Character.GrowType) return owner;
        var character = owner.Character with { GrowType = growth };
        var state = grants.ChangeGrowth(character, template, owner.State);
        state = state with { Stats=NativeCharacterInitialData.CharacterStatBytes(template, character.Level, first, second) };
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "UPDATE characters SET grow_type=$growth WHERE id=$role AND account_id=$account AND slot>=0";
        cmd.Parameters.AddWithValue("$growth", growth); cmd.Parameters.AddWithValue("$role", role.Id);
        cmd.Parameters.AddWithValue("$account", role.AccountId);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException($"GM 转职角色归属错误：{role.Id}。");
        SaveWorldAndItems(db, tx, role.Id, state); tx.Commit();
        return owner with {Character=character, State=state};
    }

    internal LoadedCharacter GmAchievement(LocalCharacter role, NativePvfResources rules, NativeGmOperation op, int id, int percent)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        var state = owner.State;
        bool posted = false;
        if (op is NativeGmOperation.ResetAchievements or NativeGmOperation.ResetBook)
        {
            state = state with { BookTitles = [], CloneTitle = 0 };
            if (op == NativeGmOperation.ResetAchievements) state = state with { Achievements = [] };
        }
        else
        {
            var progress = new Dictionary<int, WorldAchievement>(state.Achievements);
            var targets = op == NativeGmOperation.CompleteAchievements
                ? rules.Quests.Quests.Values.Where(q => q.Grade == 7).OrderBy(q => q.Id).ToArray()
                : rules.Quests.Find(id) is { Grade:7 } quest ? [quest] : Array.Empty<NativeQuestDefinition>();
            state = state with { Achievements = progress };
            foreach (var q in targets)
            {
                var before = progress.GetValueOrDefault(q.Id);
                if (before?.Complete == true) continue;
                ushort Left(int initial) => checked((ushort)(((long)initial * (100 - percent) + 99) / 100));
                var counts = q.AchievementCounts;
                var value = op == NativeGmOperation.BookProgress
                    ? new WorldAchievement(Left(before?.First ?? (counts.Length == 0 ? 1 : counts[0])), Left(before?.Second ?? counts.ElementAtOrDefault(1)),
                        Left(before?.Third ?? counts.ElementAtOrDefault(2))) : new WorldAchievement(0,0,0);
                progress[q.Id] = value;
                if (!value.Complete) continue;
                int title = q.RewardItems.FirstOrDefault()?.ItemId ?? 0;
                if (title > 0) state = rules.TitleBook.Award(state, title, rules.Archive);
                if (q.AchievementMail != null) posted |= PostQuestMail(db, tx, role.Id, q.AchievementMail, rules.Archive, _clock.GetUtcNow());
                if (rules.TitleBook.Find(title) is { } fit && rules.TitleBook.SectionMail(fit.Category, fit.Slot, progress) is { } mail)
                    posted |= PostQuestMail(db, tx, role.Id, mail, rules.Archive, _clock.GetUtcNow());
            }
        }
        SaveWorldDocument(db, tx, role.Id, state);
        tx.Commit();
        if (posted) QuestMailDelivered?.Invoke(role.AccountId, role.Id);
        return owner with {State=state};
    }

    internal (LoadedCharacter Owner, int Slot) GmGiveAvatar(LocalCharacter role, NativePvfResources rules, int id, int days, int ability)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        var catalog = NativeItemCatalog.For(rules.Archive);
        if (!catalog.Contains(id) || catalog.Get(id) is not { Avatar: { } avatar } def
            || ability > byte.MaxValue || ability != 0 && !avatar.AbilityKeys.Contains((byte)ability)) return (owner,-1);
        int slot = Enumerable.Range(0,105).FirstOrDefault(n => !owner.State.Items.Any(i => i.Location == "avatar" && i.Slot == n), -1);
        if (slot < 0) return (owner,-1);
        // The GM command selects duration only. A PVF can offer both plain and socketed versions at that duration.
        var option = avatar.Options.Where(o => o.Days == days || days is 0 or 365 && o.Days is 0 or 365)
            .MaxBy(o => o.Sockets.Length) ?? new AvatarPurchaseOption(days,0,0,0,[]);
        var item = CreateAvatar(db, tx, def, role.Id, slot, (byte)ability, option, _clock.GetUtcNow().ToUnixTimeSeconds());
        var updated = owner.State with { Items = [..owner.State.Items, item] };
        SaveWorldAndItems(db, tx, role.Id, updated); tx.Commit();
        return (owner with {State=updated},slot);
    }

    internal LoadedCharacter GmDungeonEntries(LocalCharacter role, NativePvfResources rules, NativeGmOperation op, int value)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        var state = owner.State;
        if (op == NativeGmOperation.DespairFloor)
        {
            if (value >= rules.Tower.Top) return owner;
            state = state with { Despair = state.Despair with { LastFloor = value } };
        }
        else
        {
            var remaining = new Dictionary<int,int>(state.UsedDungeonEntries);
            foreach (int dungeon in state.UsedDungeonEntries.Keys)
            {
                if (!rules.Dungeons.Index.ContainsKey(dungeon)) continue;
                var definition = rules.Dungeons.Get(dungeon);
                if (op == NativeGmOperation.ResetOtherverse ? definition.DeclaredTags.Contains("[dimension dungeon]")
                    : definition.BloodDungeonType == 2) remaining.Remove(dungeon);
            }
            state = state with { UsedDungeonEntries = remaining };
        }
        SaveWorldDocument(db, tx, role.Id, state); tx.Commit();
        return owner with { State=state };
    }

    internal (LoadedCharacter Owner,int EvolvedSpecies) GmSelectPet(LocalCharacter role, NativePvfResources rules, NativeGmOperation op, int id, int level)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        WorldState state;
        if (op == NativeGmOperation.EvolvePet)
        {
            var catalog = NativeCreatureCatalog.For(rules.Archive);
            if (id==0 && owner.State.EquippedCreature is { } equipped)
            {
                var script=catalog.Get(NativeItemCatalog.For(rules.Archive).Get(equipped.ItemId).CreatureSpecies);
                var choices=script.Alternatives.Append(script.EvolutionSpecies).Where(i=>i>0).Distinct().ToArray();
                if (choices.Length!=1) return (owner,0);
                id=choices[0];
                level=script.UsesGrowthItems ? script.SelectLevel : script.EvolutionLevel;
            }
            var evolved = catalog.Evolve(owner.State,id,level);
            if (evolved == null) return (owner,0);
            state = evolved;
        }
        else
        {
            var choice = owner.State.Items.Where(i => i.Location == "creature" && i.ItemId == id && i.Creature is { Egg:false })
                .MinBy(i => i.Slot);
            if (choice == null) return (owner,0);
            var selected = MoveCreature(owner, new(7,(short)choice.Slot,(uint)id,1,3,23,
                (uint)(owner.State.EquippedCreature?.ItemId ?? 0),0,0,0), rules.Archive);
            if (selected.Error != 0) return (owner,0);
            state = selected.Loaded.State;
        }
        SaveWorldAndItems(db, tx, role.Id, state); tx.Commit();
        return (owner with { State=state },op==NativeGmOperation.EvolvePet ? id : 0);
    }

    internal void GmClearGuildAttendance(int role)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = """
            DELETE FROM native_guild_attendance WHERE guild_id=(SELECT guild_id FROM native_guild_member WHERE character_id=$role)
            AND day=$day
            """;
        cmd.Parameters.AddWithValue("$role", role); cmd.Parameters.AddWithValue("$day", _eventSchedule.DayStart(_clock.GetUtcNow()));
        cmd.ExecuteNonQuery();
    }

    internal LoadedCharacter GmClearItemCooldowns(LocalCharacter role, NativePvfResources resources)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        var state = owner.State with { CoolTimeItems = [] };
        SaveWorldDocument(db, tx, role.Id, state);
        tx.Commit();
        return owner with { State = state };
    }

    internal bool GmSetEvent(int eventId,bool active,int parameter1,int parameter2)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            long now = _clock.GetUtcNow().ToUnixTimeSeconds();
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.Parameters.AddWithValue("$event", eventId); cmd.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
            cmd.Parameters.AddWithValue("$now", now);
            cmd.Parameters.AddWithValue("$param1",parameter1);
            cmd.Parameters.AddWithValue("$param2",parameter2);
            cmd.CommandText = active ? """
                INSERT INTO dnf_event_log(event_type,server_id,start_time,end_time,parameter1,parameter2)
                SELECT $event,$realm,$now,0,$param1,$param2 WHERE NOT EXISTS
                (SELECT 1 FROM dnf_event_log WHERE event_type=$event AND server_id IN (0,$realm) AND start_time<=$now AND end_time=0)
                """ : """
                UPDATE dnf_event_log SET end_time=$now WHERE event_type=$event AND server_id IN (0,$realm)
                    AND start_time<=$now AND end_time=0
                """;
            bool changed = cmd.ExecuteNonQuery() != 0;
            var next = ReadEventSettings(db, tx, now);
            tx.Commit(); _eventSettings = next;
            return changed;
        }
    }

    internal LoadedCharacter GmSkills(LocalCharacter role, NativePvfResources rules, int id, int rank)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,rules.Templates[role.Job],rules.Archive);
        var grants=new List<(byte Id,int Level)>();
        foreach(int candidate in id==-1 ? Enumerable.Range(1,255) : new[]{id})
        {
            if(candidate is <1 or >255 || rules.Skills.Find(role.Job,(byte)candidate) is not { } skill) continue;
            int cap=skill.Learning.OwnedMaximum(role.Level+role.ContractSkillLevels,role.FirstGrowType,role.SecondGrowType);
            if(cap>0) grants.Add((skill.Id,Math.Min(cap,rank)));
        }
        var state=owner.State with {Skills=NativeCharacterSkillGrants.For(rules.Archive).ApplyGrants(role,owner.State.Skills,grants)};
        ValidateWorldState(role,state); SaveWorldDocument(db,tx,role.Id,state); tx.Commit();
        return owner with {State=state};
    }

    internal (LoadedCharacter Owner,int[] Slots) GmRandomGear(LocalCharacter role,NativePvfResources rules,int id,NativeOptionField[] fields)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,rules.Templates[role.Job],rules.Archive);
        var catalog=NativeItemCatalog.For(rules.Archive);
        if(!catalog.Contains(id) || catalog.Get(id) is not {RandomOption:true,InventoryCategory:1} gear ||
            rules.OptionGive.ForGm(gear,fields) is not { } options) return (owner,[]);
        var item=NativeItemFactory.Standalone.CreateRandomOptionEquipment(gear,0,options);
        if(!TryInsertPreparedItems(owner.State,[item],catalog,out var result)) return (owner,[]);
        SaveWorldAndItems(db,tx,role.Id,result.State);tx.Commit();
        return (owner with {State=result.State},result.Changed.Select(c=>c.Slot).ToArray());
    }

    internal (LoadedCharacter Owner,int Changed) GmClearEpicLevels(LocalCharacter role,NativePvfResources rules,int low,int high)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,rules.Templates[role.Job],rules.Archive);
        var state=owner.State;
        // This GM operation marks epic progression; it does not claim selectable quest rewards.
        byte[] flags=(byte[])state.ClearedQuests.Clone();
        var ids=rules.Quests.Quests.Values.Where(q=>q.Grade==0 && !q.Repeatable && q.MinimumLevel>=low
            && q.MinimumLevel<=high && q.Id>0 && q.Id<flags.Length && flags[q.Id]==0).Select(q=>q.Id).ToHashSet();
        foreach(int quest in ids)flags[quest]=1;
        int changed=ids.Count;
        state=state with {ClearedQuests=flags,ActiveQuests=state.ActiveQuests.Where(q=>!ids.Contains(q.QuestId)).ToArray()};
        if(changed>0) SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit(); return (owner with {State=state},changed);
    }

    internal void GmSetAge(int account, int age)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE accounts SET age=$age WHERE id=$account";
        cmd.Parameters.AddWithValue("$account", account); cmd.Parameters.AddWithValue("$age", age);
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException($"GM 设置年龄缺少账号 {account}。");
    }

    internal LoadedCharacter GmSetPvpGrade(LocalCharacter role, NativePvfResources rules, byte grade)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id", role.Id);
        cmd.CommandText = "SELECT result FROM character_pvp_result WHERE character_id=$id";
        byte[] data = cmd.ExecuteScalar() is byte[] saved ? saved : new byte[132];
        var previous = NativePvpRecord.FromStorage(data);
        var range = rules.PvpGrades.Range(grade);
        if (grade != 0 && range.Next <= range.Current)
            throw new InvalidDataException($"GM 决斗等级 {grade} 缺少 PVF 积分区间。");
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12), previous.Points);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), grade == 0 ? 0 : range.Current + 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(20), grade);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(23*sizeof(int)),NativePvpGrades.RankBadge(grade));
        cmd.CommandText = """
            INSERT INTO character_pvp_result(character_id,result) VALUES($id,$data)
            ON CONFLICT(character_id) DO UPDATE SET result=excluded.result
            """;
        cmd.Parameters.AddWithValue("$data", data); cmd.ExecuteNonQuery();
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        tx.Commit(); return owner;
    }

    internal LoadedCharacter GmChangePet(LocalCharacter role, NativePvfResources rules, NativeGmOperation op, int value)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        var equipped = owner.State.EquippedCreature;
        if (equipped?.Creature is not { Egg:false } pet) return owner;
        pet = op == NativeGmOperation.PetFill ? pet with { Stomach = (byte)Math.Min(100, value) } : pet with { Experience = value };
        var state = owner.State with { Items = owner.State.Items.Select(i => i == equipped ? i with { Creature = pet } : i).ToArray() };
        SaveWorldAndItems(db, tx, role.Id, state); tx.Commit();
        return owner with { State = state };
    }

    internal (LoadedCharacter Owner, int[] Slots) GmRecipeMaterials(LocalCharacter role, NativePvfResources rules, int id)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, rules.Templates[role.Job], rules.Archive);
        var catalog = NativeItemCatalog.For(rules.Archive);
        if (!catalog.Contains(id) || catalog.Get(id) is not { StackableType:"[recipe]" } book) return (owner, []);
        var recipe = NativeRecipe.Read(rules.Archive, book);
        var state = owner.State;
        foreach (var (material, amount) in recipe.Materials)
            if (material == 0) state = state with { Money = checked(state.Money + Math.Min(amount,
                Math.Max(0, NativeGoldLimits.Load(rules.Archive).AtLevel(role.Level) - state.Money))) };
            else if (material == 2) state = state with { WinPoints = checked(state.WinPoints + amount) };
        if (!TryInsertNativeItems(state, recipe.Materials.Where(m => m.Id != 0 && m.Id != 2), catalog, out var inserted))
            return (owner, []);
        SaveWorldAndItems(db, tx, role.Id, inserted.State); tx.Commit();
        return (owner with { State = inserted.State }, inserted.Changed.Select(c => c.Slot)
            .Concat(recipe.Materials.Where(m => m.Id is 0 or 2).Select(m => m.Id)).Distinct().ToArray());
    }

    internal LoadedCharacter GmSetLevel(LocalCharacter role,int requested,NativePvfResources resources,
        (int Grow,int Awake)? profession=null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var template = resources.Templates[role.Job];
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, template, resources.Archive);
        int target = Math.Clamp(requested, 1, NativeExperience.MaximumLevel);
        if(profession is {} job)
        {
            byte grow=(byte)((role.GrowType&128)|job.Grow|(job.Awake<<4));
            var changed=owner.Character with {GrowType=grow};
            owner=new(changed,NativeCharacterSkillGrants.For(resources.Archive).ChangeGrowth(changed,template,owner.State));
            using var cmd=db.CreateCommand(); cmd.Transaction=tx;
            cmd.CommandText="UPDATE characters SET grow_type=$grow WHERE id=$role AND account_id=$account AND slot>=0";
            cmd.Parameters.AddWithValue("$grow",grow);cmd.Parameters.AddWithValue("$role",role.Id);cmd.Parameters.AddWithValue("$account",role.AccountId);
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException($"设置测试角色 {role.Id} 的职业失败。");
        }
        var state = owner.State;
        var local = _clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8));
        var premiums = NativeCeraCatalog.For(resources.Archive).ContractsByType;
        bool goldBonus = ActiveContracts(db, tx, role.AccountId, local.ToUnixTimeSeconds()).Any(row =>
            premiums.TryGetValue(row.Type, out var product) && product.LevelGoldBonus
            && (product.ApplyWeekdays.Length == 0 || product.ApplyWeekdays.Contains((int)local.DayOfWeek)));
        int level = owner.Character.Level;
        int direction = Math.Sign(target - level);
        while (level != target)
        {
            int next = level + direction;
            int gain = direction * NativeCharacterInitialData.SpAtLevelUp(resources.Archive, Math.Max(level, next));
            WorldSkillTree Adjust(WorldSkillTree tree) => tree with
            {
                Sp = (int)Math.Clamp((long)tree.Sp + gain, 0, 0x3fffffff),
                Sfp = next <= 49 ? 0 : level <= 50 ? next - 49 : Math.Max(0, tree.Sfp + direction)
            };
            var active = Adjust(state.ActiveSkillTree());
            state = state with
            {
                Sp = active.Sp, Sfp = active.Sfp,
                InactiveSkillTree = Adjust(state.InactiveSkillTree ?? state.ActiveSkillTree()),
                OneDayLetheBackup = state.OneDayLetheBackup is { } first ? Adjust(first) : null,
                OneDayLetheSecondBackup = state.OneDayLetheSecondBackup is { } second ? Adjust(second) : null
            };
            if (direction > 0 && goldBonus)
            {
                int room = Math.Max(0, NativeGoldLimits.Load(resources.Archive).AtLevel(next) - state.Money);
                state = state with { Money = checked(state.Money + Math.Min(room, 100 * next * next)) };
            }
            level = next;
        }
        var character = owner.Character with { Level = (byte)target };
        state = state with { Experience = NativeCharacterInitialData.LevelExperience(resources.Archive, target),
            Stats = NativeCharacterInitialData.CharacterStatBytes(template, target, character.FirstGrowType, character.SecondGrowType) };
        if (owner.Character.Level < 20 && target >= 20)
            state = RefillTowerInvitations(state, NativeItemCatalog.For(resources.Archive));
        state = NativeCharacterSkillGrants.For(resources.Archive).ReconcileAwakening(character, state);
        if (state.ExpertJobType != 0) state = resources.ExpertJobs.AwardExperience(character, state, 0, out _);
        var result = resources.Quests.ResetUrgentQuestWaitingList(new LoadedCharacter(character, state));
        SaveDungeonCharacter(db, tx, result);
        tx.Commit();
        return result;
    }

    internal (LoadedCharacter Owner, int Slot) GmTopUpMaterial(LocalCharacter role, NativePvfResources resources,
        NativeItemDefinition material, int requested)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        if(material.Id==2)
        {
            if(requested<=owner.State.WinPoints) return (owner,-1);
            var credited=owner.State with {WinPoints=requested};
            SaveWorldDocument(db,tx,role.Id,credited);
            tx.Commit();
            return (owner with {State=credited},2);
        }
        var held = owner.State.Items.Where(i => i.Location == "main" && i.ItemId == material.Id).ToArray();
        if (held.Length != 1 || !held[0].Stackable || held[0].UnlockAtUtc.HasValue ||
            requested <= held[0].Count || requested > material.StackLimit) return (owner,-1);
        var replenished = held[0] with { Count = requested, StackLimit = material.StackLimit };
        var state = owner.State with { Items = owner.State.Items.Select(i => i == held[0] ? replenished : i).ToArray() };
        SaveWorldAndItems(db, tx, role.Id, state);
        tx.Commit();
        return (owner with { State = state }, replenished.Slot);
    }

    internal sealed record GmItemGrant(LoadedCharacter Owner,byte Space,int[] Slots,bool Mailed=false,NativePremiumTime? Contract=null);
    internal GmItemGrant GmAddItem(LocalCharacter role,
        NativePvfResources resources, int itemId, bool dirty)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        var catalog = NativeItemCatalog.For(resources.Archive);
        if (!catalog.Contains(itemId)) return new(owner, 0, []);
        var item = catalog.Get(itemId);
        if (item.Avatar != null || dirty && (item.Stackable || item.InventoryCategory != 1)) return new(owner, 0, []);
        if(itemId==48)
        {
            var benefit=ActivateDiscountCard(db,tx,role.AccountId,resources.Archive,_clock.GetUtcNow().ToUnixTimeSeconds());
            tx.Commit();
            return new(owner,0,[],Contract:benefit);
        }
        int count = item.Stackable ? Math.Min(100, item.StackLimit) : 1;
        var state = owner.State;
        if(itemId==2)
        {
            if(state.WinPoints>int.MaxValue-count) return new(owner,0,[]);
            state=state with {WinPoints=state.WinPoints+count};
            SaveWorldDocument(db,tx,role.Id,state);
            tx.Commit();
            return new(owner with {State=state},0,[2]);
        }
        byte space = 7;
        int[] slots;
        if (item.EquipmentSlot == 23)
        {
            int slot;
            (state, slot) = InsertRewardCreature(db, tx, state, item, role.Id, resources);
            if (slot < 0) return new(owner, space, []);
            slots = [slot];
        }
        else if (item.IsCreatureArtifact)
        {
            int slot = Enumerable.Range(140, 49).FirstOrDefault(i => !state.Items.Any(x => x.Location == "creature" && x.Slot == i), -1);
            if (slot < 0) return new(owner, space, []);
            var artifact = NativeItemFactory.Standalone.CreateDefault(item, 1, slot) with { Location = "creature" };
            state = state with { Items = [..state.Items, artifact] };
            slots = [slot];
        }
        else if (item.InventoryCategory == 7)
        {
            if (!item.IsSupportedCreatureSupply) return new(owner, space, []);
            var supply = NativeItemFactory.Standalone.CreateDefault(item, count, 0);
            if (!TryInsertCreatureSupply(state, supply, item, out state, out int slot)) return new(owner, space, []);
            slots = [slot];
        }
        else
        {
            space = 0;
            WorldItem instance;
            if (item.RandomOption)
            {
                var options = resources.OptionGive.Generate(item);
                if (options == null) return new(owner, space, []);
                instance = NativeItemFactory.Standalone.CreateRandomOptionEquipment(item, 0, options);
            }
            else instance = NativeItemFactory.Standalone.CreateDefault(item, count, 0);
            if (dirty)
            {
                if(item.EquipmentSlot is <11 or 12 or >22) return new(owner,space,[]);
                instance = resources.Amplification.RollAbility(item, instance, true, limit => Runtime.NativeLibcRandom.Shared.Range(0, limit - 1));
                if (instance.AmplifyType == 0) return new(owner, space, []);
            }
            if (!TryInsertPreparedItems(state, [instance], catalog, out var result))
            {
                if(!instance.OverflowsStack(state,catalog)) return new(owner,space,[]);
                InsertGmMail(db,tx,role,resources,instance with {Location="mail"});
                tx.Commit();
                return new(owner,space,[],true);
            }
            state = result.State;
            slots = result.Changed.Select(change => change.Slot).ToArray();
        }
        SaveWorldAndItems(db, tx, role.Id, state);
        tx.Commit();
        return new(owner with { State = state }, space, slots);
    }

    internal IReadOnlyList<NativePremiumTime> GmExpireContracts(int account, long now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var types = new SortedSet<byte>();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE native_account_contracts SET start_utc=$now,end_utc=$end
            WHERE account_id=$account AND realm IN (0,$realm) AND type BETWEEN 1 AND 105
              AND start_utc<=$now AND end_utc>$now RETURNING type
            """;
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$end", checked(now + 1));
        using (var updated = cmd.ExecuteReader())
            while (updated.Read()) types.Add(checked((byte)updated.GetInt32(0)));
        tx.Commit();
        return types.Select(type => new NativePremiumTime(type, 1)).ToArray();
    }

    internal LoadedCharacter GmClearInventory(LocalCharacter role, NativePvfResources resources, bool avatars)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        bool Clear(WorldItem item) => avatars ? item.Location == "avatar" : item.Location == "main" && item.Slot >= 3;
        if (avatars)
        {
            using var remove = db.CreateCommand();
            remove.Transaction = tx;
            remove.CommandText = "DELETE FROM avatar_item_ids WHERE character_id=$role AND ui_id=$key";
            remove.Parameters.AddWithValue("$role", role.Id);
            var key = remove.Parameters.Add("$key", Microsoft.Data.Sqlite.SqliteType.Integer);
            foreach (var item in owner.State.Items.Where(Clear))
            {
                key.Value = item.AdditionalInfo;
                if (remove.ExecuteNonQuery() != 1)
                    throw new InvalidDataException($"GM 清理装扮时归属不符，角色 {role.Id}，装扮 {item.AdditionalInfo}。");
            }
        }
        var state = owner.State with { Items = owner.State.Items.Where(item => !Clear(item)).ToArray() };
        SaveWorldAndItems(db, tx, role.Id, state);
        tx.Commit();
        return owner with { State = state };
    }

    internal (LoadedCharacter Owner, bool Changed) GmSetNpcRelation(LocalCharacter role, NativePvfResources resources,
        int npcId, int value, bool trustDuration, long resetDay)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        var rules = resources.NpcFavor;
        if (value < 0 || !rules.Npcs.TryGetValue(npcId, out var npc)) return (owner, false);
        long now = _clock.GetUtcNow().ToUnixTimeSeconds();
        var relations = owner.State.NpcRelationships.ToDictionary(pair => pair.Key, pair => pair.Value.At(now, rules));
        if (!relations.TryGetValue(npcId, out var relation))
        {
            if (relations.Count >= 50) return (owner, false);
            relation = new(npc.InitialFavor, 0, resetDay);
        }
        int favor = trustDuration ? (value == 0 ? rules.ThirdTierLimit : rules.Maximum) : Math.Min(value, rules.Maximum);
        if (rules.Level(favor) == 4 && rules.MaxFavoriteNpcs > 0
            && relations.Count(pair => pair.Key != npcId && rules.Level(pair.Value.Favor) == 4) >= rules.MaxFavoriteNpcs)
            return (owner, false);
        long? until = trustDuration && value > 0 ? checked(now + (long)value * 86400)
            : rules.Level(favor) == 4 ? relation.TrustUntilUtc : null;
        relations[npcId] = relation with { Favor = favor, TrustUntilUtc = until };
        var state = owner.State with { NpcRelationships = relations };
        SaveWorldDocument(db, tx, role.Id, state);
        tx.Commit();
        return (owner with { State = state }, true);
    }

    internal bool GmMailItem(LocalCharacter role, NativePvfResources resources, int id)
    {
        var catalog = NativeItemCatalog.For(resources.Archive);
        if (!catalog.Contains(id)) return false;
        var def = catalog.Get(id);
        if (def.InventoryCategory is 5 or 8 || def.InventoryCategory == 7 && !def.IsSupportedCreatureSupply) return false;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        WorldItem? item = null;
        if (id != 0)
        {
            if (def.RandomOption)
            {
                var options = resources.OptionGive.Generate(def);
                if (options == null) return false;
                item = NativeItemFactory.Standalone.CreateRandomOptionEquipment(def, 0, options) with { AdditionalInfo = 1 };
            }
            else item = NativeItemFactory.Standalone.CreateDefault(def, 1, 0, 1);
            item = item with { Location = def.IsSupportedCreatureSupply || def.IsCreatureArtifact ? "creature" : "mail" };
        }
        InsertGmMail(db,tx,role,resources,item);
        tx.Commit();
        return true;
    }

    private void InsertGmMail(Microsoft.Data.Sqlite.SqliteConnection db,Microsoft.Data.Sqlite.SqliteTransaction tx,
        LocalCharacter role,NativePvfResources resources,WorldItem? item)
    {
        var strings = NativeScriptStrings.For(resources.Archive);
        var sender = strings.Lookup(4, "game_server_msg_143"u8, false);
        var text = strings.Lookup(4, "game_server_msg_144"u8, false);
        var now = _clock.GetUtcNow();
        InsertMail(db, tx, role.Id, 0, NativeScriptStrings.ClientText(sender.Span, 20),
            NativeScriptStrings.ClientText(text.Span, 255), item==null ? 1 : 0, item, now.ToUnixTimeSeconds(), MailExpiration(now));
    }

    internal LoadedCharacter GmSetTroublemaker(LocalCharacter role, NativePvfResources resources, bool enabled)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO charac_black_info(charac_no,black_point,problem_child_time) VALUES($id,$points,$time)
            ON CONFLICT(charac_no) DO UPDATE SET black_point=excluded.black_point,offset_point=0,
                problem_child_time=excluded.problem_child_time
            """;
        cmd.Parameters.AddWithValue("$id", role.Id);
        cmd.Parameters.AddWithValue("$points", enabled ? 100 : 0);
        cmd.Parameters.AddWithValue("$time", enabled ? _clock.GetUtcNow().ToUnixTimeSeconds() : 0);
        cmd.ExecuteNonQuery();
        var result = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        tx.Commit();
        return result;
    }

    internal LoadedCharacter GmWearEquipment(LocalCharacter role, NativePvfResources resources, int slot, int amount)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        var target = owner.State.Items.SingleOrDefault(item => item.Location == "equipment" && item.Slot == slot);
        if (target == null || target.Durability == 0) return owner;
        var worn = target with { Durability = target.Durability - Math.Min(target.Durability, amount) };
        var state = owner.State with { Items = owner.State.Items.Select(item => item == target ? worn : item).ToArray() };
        SaveWorldAndItems(db, tx, role.Id, state);
        tx.Commit();
        return owner with { State = state };
    }

    internal bool GmChangeGuildBalance(LocalCharacter role, NativeGmOperation op, int amount)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT guild_id FROM native_guild_member WHERE character_id=$role";
        cmd.Parameters.AddWithValue("$role", role.Id);
        if (cmd.ExecuteScalar() is not long guild) return false;
        cmd.Parameters.AddWithValue("$guild", guild); cmd.Parameters.AddWithValue("$amount", amount);
        cmd.CommandText = op == NativeGmOperation.GuildFund ? """
            INSERT INTO native_guild_finance(guild_id,fund) SELECT $guild,$amount
            WHERE $amount<=CASE WHEN COALESCE((SELECT level FROM native_guild_finance WHERE guild_id=$guild),1)<=15
                THEN 20000000 ELSE 10000000 END
            ON CONFLICT(guild_id) DO UPDATE SET fund=excluded.fund
            """ : op == NativeGmOperation.GuildWarPoints ? """
            INSERT INTO native_guild_war_points(guild_id,points) VALUES($guild,$amount)
            ON CONFLICT(guild_id) DO UPDATE SET points=excluded.points
            """ : """
            INSERT INTO native_guild_progress(guild_id,experience) VALUES($guild,$amount)
            ON CONFLICT(guild_id) DO UPDATE SET experience=experience+$amount WHERE experience<=4294967295-$amount
            """;
        bool changed = cmd.ExecuteNonQuery() == 1;
        tx.Commit();
        return changed;
    }

    internal void GmDeleteAccountCargo(int account)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "DELETE FROM account_cargo_items WHERE m_id=$id; DELETE FROM account_cargo WHERE m_id=$id";
        command.Parameters.AddWithValue("$id", account);
        command.ExecuteNonQuery();
        tx.Commit();
    }
}
