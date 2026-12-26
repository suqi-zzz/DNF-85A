using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed record NativePremiumTime(byte Type, int Seconds);

internal sealed partial class LocalStore
{
    private LocalCharacter ApplyContractLevels(SqliteConnection db, SqliteTransaction tx, LocalCharacter role, NativePvfArchive archive)
    {
        long now = _clock.GetUtcNow().ToUnixTimeSeconds();
        var active = ActiveContracts(db, tx, role.AccountId, now);
        int weekday=(int)DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(8)).DayOfWeek;
        if (active.Count == 0) return role with { ContractSkillLevels = 0, ContractEquipmentLevels = null, GrowthContractUntil=0,PcRoomUntil=0,
            AdvantageExperience=0,FatiguePercent=0,InventoryPercent=0,PrivateStorePermit=false };
        var types = NativeCeraCatalog.For(archive).ContractsByType;
        int skillLevels = 0;
        int fatigue=0,experience=0,inventory=0;
        long growthEnd = 0;
        var equipment = new Dictionary<string,int>();
        foreach (var entitlement in active)
        {
            if (entitlement.Type==79) growthEnd=now+entitlement.Seconds;
            if (!types.TryGetValue(entitlement.Type,out var product)) continue;
            if(product.ApplyWeekdays.Length==0 || product.ApplyWeekdays.Contains(weekday))
            {
                fatigue=checked(fatigue+product.FatiguePercent);
                experience=checked(experience+product.AdvantageExperience);
                inventory=checked(inventory+product.InventoryPercent);
            }
            skillLevels = Math.Max(skillLevels,product.OverSkill);
            foreach (var (kind,levels) in product.OverEquip)
                equipment[kind] = Math.Max(equipment.GetValueOrDefault(kind),levels);
        }
        return role with { ContractSkillLevels=skillLevels, ContractEquipmentLevels=equipment, GrowthContractUntil=growthEnd,
            FatiguePercent=fatigue,AdvantageExperience=experience,InventoryPercent=inventory,
            PrivateStorePermit=active.Any(row=>row.Type==8),
            PcRoomUntil=active.FirstOrDefault(row=>row.Type==12) is {} pc ? now+pc.Seconds : 0 };
    }

    private LoadedCharacter ReconcileContractSkills(SqliteConnection db, SqliteTransaction tx, LoadedCharacter owner,
        NativePvfArchive archive)
    {
        var role = ApplyContractLevels(db,tx,owner.Character,archive);
        var state = ResolveLethe(db,tx,role,owner.State,archive);
        if(role.FatiguePercent!=owner.Character.FatiguePercent)
            state=state with {MaximumFatigue=role.TotalFatigueLimit(NativeFatigueRules.Load(archive).Maximum(MaximumFatigueFactor,WeekendFatigueEvent))};
        state = NativeCharacterSkillGrants.For(archive).ReconcileAwakening(role,state);
        return new(role,state);
    }

    private WorldState ResolveLethe(SqliteConnection db, SqliteTransaction tx, LocalCharacter role, WorldState state, NativePvfArchive archive)
    {
        if(state.DungeonSkillData!=null && role.PvpRecord.Grade<=9) return state;
        bool active = ActiveContracts(db,tx,role.AccountId,_clock.GetUtcNow().ToUnixTimeSeconds()).Any(row=>row.Type==33);
        if (active) return BeginLethe(state);
        bool recoverFirst = state.OneDayLetheState is 1 or 2;
        bool recoverSecond = state.OneDayLetheSecondState is 1 or 2;
        if (!recoverFirst && !recoverSecond && state.OneDayLetheBackup == null && state.OneDayLetheSecondBackup == null)
            return state;
        var grants = NativeCharacterSkillGrants.For(archive);
        WorldSkillTree first = grants.RestoreLetheTree(role,state,0);
        WorldSkillTree second = grants.RestoreLetheTree(role,state,1);
        WorldSkillTree activeTree = state.SkillTreeIndex == 1 ? second : first;
        WorldSkillTree inactiveTree = state.SkillTreeIndex == 1 ? first : second;
        return state with
        {
            Skills = activeTree.Skills, Sp = activeTree.Sp, Sfp = activeTree.Sfp, InactiveSkillTree = inactiveTree,
            OneDayLetheState = byte.MaxValue, OneDayLetheSecondState = byte.MaxValue,
            OneDayLetheBackup = null, OneDayLetheSecondBackup = null
        };
    }

    private static WorldState BeginLethe(WorldState state)
    {
        if (state.OneDayLetheState is byte.MaxValue or 2)
            state=state with {OneDayLetheBackup=state.GetSkillTree(0),OneDayLetheState=1};
        if (state.OneDayLetheSecondState is byte.MaxValue or 2)
            state=state with {OneDayLetheSecondBackup=state.GetSkillTree(1),OneDayLetheSecondState=1};
        return state;
    }

    internal (LoadedCharacter? Owner, byte Error, byte Tree) ResetLetheSkills(LocalCharacter role,
        NativePvfResources resources)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var template = resources.Templates[role.Job];
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
        if (!ActiveContracts(db,tx,role.AccountId,_clock.GetUtcNow().ToUnixTimeSeconds()).Any(row=>row.Type==33))
            return (null,1,0);
        var state=owner.State;
        bool fair=state.DungeonSkillData!=null;
        byte tree = state.SkillTreeIndex == 1 ? (byte)1 : (byte)0;
        byte flag = tree == 1 ? state.OneDayLetheSecondState : state.OneDayLetheState;
        if (flag != 1) return (null,1,tree);
        var reset = fair ? NativeFairSkillRules.For(resources.Archive).Tree(owner,resources.Archive,true)
            : NativeCharacterSkillGrants.For(resources.Archive).InitialDungeonTree(owner with {State=state},template);
        var current = state with
        {
            Skills = reset.Skills, Sp = reset.Sp,
            Sfp = !fair && owner.Character.Level > 49 ? reset.Sfp : state.Sfp
        };
        ValidateWorldState(owner.Character,current);
        SaveWorldDocument(db,tx,role.Id,current); tx.Commit();
        return (owner with {State=current},0,tree);
    }

    internal (LoadedCharacter? Owner, byte Error, byte Tree, byte ContractType) ConfirmLetheSkills(
        LocalCharacter role, NativePvfResources resources)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        if (!ActiveContracts(db,tx,role.AccountId,_clock.GetUtcNow().ToUnixTimeSeconds()).Any(row=>row.Type==33))
            return (null,1,0,33);
        byte tree = owner.State.SkillTreeIndex == 1 ? (byte)1 : (byte)0;
        byte flag=tree==1 ? owner.State.OneDayLetheSecondState : owner.State.OneDayLetheState;
        if (flag is not (1 or 2)) return (null,1,tree,33);
        using (var remove = db.CreateCommand())
        {
            remove.Transaction = tx;
            remove.CommandText = "DELETE FROM native_account_contracts WHERE account_id=$account AND type=33 AND realm IN (0,$realm)";
            remove.Parameters.AddWithValue("$account",role.AccountId);
            remove.Parameters.AddWithValue("$realm",ChannelCatalog.ActiveServerGroup);
            if (remove.ExecuteNonQuery()==0) return (null,1,tree,33);
        }
        var premiumCharacter=ApplyContractLevels(db,tx,owner.Character,resources.Archive);
        var state=NativeCharacterSkillGrants.For(resources.Archive).ReconcileAwakening(premiumCharacter,owner.State);
        var saved=state.ActiveSkillTree();
        state=tree==1
            ? state with {OneDayLetheSecondState=2,OneDayLetheSecondBackup=saved}
            : state with {OneDayLetheState=2,OneDayLetheBackup=saved};
        ValidateWorldState(premiumCharacter,state); SaveWorldDocument(db,tx,role.Id,state);
        tx.Commit();
        return (new LoadedCharacter(premiumCharacter,state),0,tree,33);
    }

    private LoadedCharacter ConfirmLethePurchase(SqliteConnection db,SqliteTransaction tx,int account,
        LoadedCharacter owner,NativePvfArchive archive)
    {
        if (!ActiveContracts(db,tx,account,_clock.GetUtcNow().ToUnixTimeSeconds()).Any(row=>row.Type==33))
            throw new InvalidDataException("确认技能契约尚未生效。");
        byte tree=owner.State.SkillTreeIndex==1 ? (byte)1 : (byte)0;
        byte stateFlag=tree==1 ? owner.State.OneDayLetheSecondState : owner.State.OneDayLetheState;
        if(stateFlag is not (1 or 2)) throw new InvalidDataException("确认技能契约没有可确认的技能树。");
        using(var remove=db.CreateCommand())
        {
            remove.Transaction=tx;
            remove.CommandText="DELETE FROM native_account_contracts WHERE account_id=$account AND type=33 AND realm IN (0,$realm)";
            remove.Parameters.AddWithValue("$account",account);
            remove.Parameters.AddWithValue("$realm",ChannelCatalog.ActiveServerGroup);
            if(remove.ExecuteNonQuery()==0) throw new InvalidDataException("遗忘契约权益已结束。");
        }
        var character=ApplyContractLevels(db,tx,owner.Character,archive);
        var current=NativeCharacterSkillGrants.For(archive).ReconcileAwakening(character,owner.State);
        var committed=current.ActiveSkillTree();
        var other=NativeCharacterSkillGrants.For(archive).RestoreLetheTree(character,current,1-tree);
        var updated=current with {Skills=committed.Skills,Sp=committed.Sp,Sfp=committed.Sfp,InactiveSkillTree=other};
        updated=updated with
        {
            OneDayLetheState=byte.MaxValue,OneDayLetheSecondState=byte.MaxValue,
            OneDayLetheBackup=null,OneDayLetheSecondBackup=null
        };
        ValidateWorldState(character,updated);
        return new LoadedCharacter(character,updated);
    }

    internal LoadedCharacter RefreshContractSkills(LocalCharacter role, NativePvfResources resources,bool realmPcRoom=false)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var state = ResolveLethe(db,tx,owner.Character,owner.State,resources.Archive);
        state = NativeCharacterSkillGrants.For(resources.Archive).ReconcileAwakening(owner.Character,state);
        var limit=owner.Character.TotalFatigueLimit(resources.Fatigue.Maximum(MaximumFatigueFactor,WeekendFatigueEvent));
        if(!realmPcRoom && owner.Character.PcRoomUntil==0) state=ReturnPcGear(state);
        state=state with {MaximumFatigue=limit};
        if (state != owner.State)
        {
            ValidateWorldState(owner.Character,state);
            if(state.Items!=owner.State.Items) SaveWorldAndItems(db,tx,role.Id,state);
            else SaveWorldDocument(db,tx,role.Id,state);
        }
        tx.Commit();
        return owner with { State = state };
    }
    internal IReadOnlyList<NativePremiumTime> ActiveContracts(int account, long now)
    {
        using var db = Open();
        return ActiveContracts(db, null, account, now);
    }

    private static List<NativePremiumTime> ActiveContracts(SqliteConnection db, SqliteTransaction? tx, int account, long now)
    {
        using var query = db.CreateCommand();
        query.Transaction = tx;
        query.CommandText = """
            SELECT type,MAX(end_utc)-$now FROM native_account_contracts
            WHERE account_id=$account AND realm IN (0,$realm) AND start_utc<=$now AND end_utc>$now
            GROUP BY type ORDER BY type
            """;
        query.Parameters.AddWithValue("$account", account);
        query.Parameters.AddWithValue("$realm", ChannelCatalog.ActiveServerGroup);
        query.Parameters.AddWithValue("$now", now);
        using var rows = query.ExecuteReader();
        var result = new List<NativePremiumTime>();
        while (rows.Read()) result.Add(new(checked((byte)rows.GetInt32(0)), checked((int)rows.GetInt64(1))));
        return result;
    }

    private static NativePremiumTime ActivateContract(SqliteConnection db, SqliteTransaction tx, int account,
        NativePremiumProduct contract, long now, int count, int restrictCode)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$realm", contract.LocalRealm ? ChannelCatalog.ActiveServerGroup : 0);
        cmd.Parameters.AddWithValue("$type", contract.Type);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.CommandText = """
            SELECT start_utc,end_utc FROM native_account_contracts
            WHERE account_id=$account AND realm=$realm AND type=$type AND start_utc<=$now AND end_utc>$now
            """;
        long start = now, previousEnd = now;
        using (var row = cmd.ExecuteReader())
            if (row.Read()) { start = row.GetInt64(0); previousEnd = row.GetInt64(1); }
        long end = contract.FixedExpiry > start ? contract.FixedExpiry : checked(previousEnd + count * 86400L * contract.Days);
        var remaining = new NativePremiumTime(checked((byte)contract.Type), checked((int)(end - now)));
        cmd.CommandText = """
            INSERT INTO native_account_contracts(account_id,realm,type,start_utc,end_utc,restrict_code)
            VALUES($account,$realm,$type,$start,$end,$code)
            ON CONFLICT(account_id,realm,type) DO UPDATE SET start_utc=excluded.start_utc,
                end_utc=excluded.end_utc, restrict_code=excluded.restrict_code
            """;
        cmd.Parameters.AddWithValue("$start", start);
        cmd.Parameters.AddWithValue("$end", end);
        cmd.Parameters.AddWithValue("$code", restrictCode);
        RequireCeraWrite(cmd, "account contract");
        return remaining;
    }

    private static bool ActivateContractReward(SqliteConnection db,SqliteTransaction tx,LocalCharacter role,
        NativePvfArchive archive,NativeItemDefinition item,int count,long now,List<NativePremiumTime> notices)
    {
        var catalog=NativeCeraCatalog.For(archive);
        if(catalog.Contracts.TryGetValue(item.Id,out var contract) && contract.SupportsCheckout)
        {
            ActivatePackageContract(db,tx,role.AccountId,catalog,item.Id,count,now,notices);
            return true;
        }
        if(item.StackableType!="[booster]") return false;
        // Only deterministic, consumable contract bundles can be redeemed without a player selection.
        var box=NativeBooster.Read(archive,item);
        if(!box.Consume || box.GrowType>=0 && box.GrowType!=role.FirstGrowType || role.Level<item.MinimumLevel ||
            !item.UsableJobs.Contains(role.Job) && !item.UsableJobs.Contains(NativeJobIds.AllTag) ||
            box.Pools.Any(p=>p.Draws==0 || p.Rewards.Count!=1 ||
                !catalog.Contracts.TryGetValue(p.Rewards[0].Item.ItemId,out var term) || !term.SupportsCheckout)) return false;
        foreach(var pool in box.Pools)
        {
            var reward=pool.Rewards[0].Item;
            ActivatePackageContract(db,tx,role.AccountId,catalog,reward.ItemId,checked(count*pool.Draws*reward.Count),now,notices);
        }
        return true;
    }

    private static void ActivatePackageContract(SqliteConnection db, SqliteTransaction tx, int account,
        NativeCeraCatalog catalog, int item, int count, long now, List<NativePremiumTime> notices)
    {
        var product = catalog.Contracts[item];
        notices.Add(ActivateContract(db,tx,account,product,now,count,catalog.RestrictCodes.GetValueOrDefault(product.TargetItem)));
        // CCeraShop::_processAdditionalItem grants a shop permit with the auction card inside a package.
        if (item == 193 && catalog.Contracts.TryGetValue(16,out var permit))
            notices.Add(ActivateContract(db,tx,account,permit,now,1,50002));
    }

    internal bool SetContractCube(int account, int character, bool enabled, byte cube, long now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        if (!ActiveContracts(db, tx, account, now).Any(row => row.Type == 92)) return false;
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO native_character_contract_cube(character_id,enabled,cube)
            SELECT id,$enabled,$cube FROM characters WHERE id=$character AND account_id=$account
            ON CONFLICT(character_id) DO UPDATE SET enabled=excluded.enabled,cube=excluded.cube
            """;
        cmd.Parameters.AddWithValue("$character", character);
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$cube", (int)cube);
        if (cmd.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        return true;
    }

    internal byte[] ContractCubeSelection(int character)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT enabled,cube FROM native_character_contract_cube WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id", character);
        using var row = cmd.ExecuteReader();
        return row.Read() ? [checked((byte)row.GetInt32(0)),checked((byte)row.GetInt32(1))] : [0,0];
    }
}
