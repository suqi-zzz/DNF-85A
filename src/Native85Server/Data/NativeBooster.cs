using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeBoosterPool(int Draws, int Weight, IReadOnlyList<(int End, NativeCeraOutput Item)> Rewards);
internal sealed record NativeBooster(bool Consume, int GrowType, IReadOnlyList<NativeBoosterPool> Pools)
{
    internal IEnumerable<NativeCeraOutput> Draw()
    {
        foreach (var pool in Pools)
            for (int n=0;n<pool.Draws;n++)
            {
                int roll=NativeLibcRandom.Shared.GetRandInt(pool.Weight);
                if (pool.Rewards.FirstOrDefault(e=>roll<e.End).Item is { } reward) yield return reward;
            }
    }
    internal static NativeBooster Read(NativePvfArchive archive, NativeItemDefinition item)
    {
        var tokens = archive.Tokens(item.Resource);
        var pools = new List<NativeBoosterPool>();
        bool consume = true, typed = false;
        int grow = -1;
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(item.Resource) : throw new InvalidDataException(item.Resource);
        while (at < tokens.Count)
        {
            var token = tokens[at++];
            if (token.Type != 5) continue;
            if (token.Text == "[stackable type]") typed = at < tokens.Count && tokens[at].Text == "[booster]";
            else if (token.Text == "[do not delete]" && typed) consume = false;
            else if (token.Text == "[usable first growtype]") grow = unchecked((sbyte)Number());
            else if (token.Text == "[booster info]")
            {
                while (at < tokens.Count && tokens[at].Text != "[/booster info]")
                {
                    string? category = tokens[at++].Text;
                    if (category is not ("[avatar]" or "[special avatar]" or "[cera]" or "[creature]" or
                        "[equipment]" or "[stackable]" or "[etc]" or "[special creature]" or "[emblem]"))
                        throw new InvalidDataException(item.Resource);
                    int draws = Number(), weight = 0;
                    var entries = new List<(int,NativeCeraOutput)>();
                    while (at < tokens.Count && tokens[at].Type != 5)
                    {
                        int id = Number(), chance = Number(), count = Number();
                        if (category is "[avatar]" or "[special avatar]") { Number(); Number(); }
                        if (chance < 0 || count is <= 0 or > ushort.MaxValue) throw new InvalidDataException(item.Resource);
                        weight = checked(weight + chance);
                        entries.Add((weight, new(id,count)));
                    }
                    if (at >= tokens.Count || tokens[at++].Text != "[/" + category[1..] || draws < 0 ||
                        draws > 0 && weight == 0) throw new InvalidDataException(item.Resource);
                    pools.Add(new(draws, weight, entries));
                }
                if (at >= tokens.Count) throw new InvalidDataException(item.Resource);
                at++;
            }
        }
        if (pools.Count == 0 || pools.Sum(p => (long)p.Draws) > ushort.MaxValue) throw new InvalidDataException(item.Resource);
        return new(consume, grow, pools);
    }
}

internal sealed record BoosterUseResult(byte Error, LoadedCharacter? Owner = null, int[]? Slots = null,
    byte[]? Reply = null, bool Mail = false, WorldCoolTimeItem? SessionCooldown = null)
{
    internal IReadOnlyList<NativePremiumTime> ActivatedContracts { get; init; } = [];
    internal List<int> CreatureSlots { get; init; } = [];
}

internal sealed partial class LocalStore
{
    internal BoosterUseResult OpenBooster(LocalCharacter role, NativePvfResources resources, ushort slot,
        bool inTown, IReadOnlyDictionary<int,long> sessionCooldowns, byte[] body)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var archive = resources.Archive;
            var loaded = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], archive);
            var state = loaded.State;
            var source = state.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == slot);
            if (source is not { Stackable: true }) return new(17);
            var items = NativeItemCatalog.For(archive);
            var definition = items.Get(source.ItemId);
            if (!inTown && source.ItemId != 2675649 || definition.StackableType is not ("[booster]" or "[booster selection]")) return new(19);
            NativeBoosterChoice[]? picked=null;
            NativeBooster booster;
            if (definition.StackableType=="[booster selection]")
            {
                var selection=new NativeBoosterSelection(archive,definition);
                var reader=new PacketReader(body); _=reader.U16();
                picked=selection.Choose(reader,items);
                if(picked==null) return new(17);
                booster=new(true,selection.GrowType,[]);
            }
            else booster=NativeBooster.Read(archive, definition);
            if (!definition.UsableJobs.Contains(NativeJobIds.AllTag) && !definition.UsableJobs.Contains(role.Job) ||
                booster.GrowType >= 0 && booster.GrowType != role.FirstGrowType) return new(23);
            if (role.Level < definition.MinimumLevel) return new(19);
            if (state.Items.Count(i => i.Location == "creature" && i.Slot < 140) >= 140) return new(203);
            var continuous = NativeStackableUseCatalog.For(archive).Get(source.ItemId);
            long now = _clock.GetUtcNow().ToUnixTimeSeconds();
            if (continuous.EffectItemEnabled || state.CoolTimeItems.Any(i => i.ItemId == source.ItemId && i.ExpireUtcSecond > now)
                || sessionCooldowns.GetValueOrDefault(source.ItemId) > now) return new(19);
            var cera = NativeCeraCatalog.For(archive);
            // Refuse an unsupported pool before rolling: a retry must not filter its outcomes.
            foreach (var reward in booster.Pools.SelectMany(p => p.Rewards).Select(e => e.Item).Distinct())
            {
                if (reward.ItemId == 1) continue;
                var candidate = items.Get(reward.ItemId);
                if (cera.Contracts.TryGetValue(candidate.Id, out var contract))
                {
                    if (!contract.SupportsCheckout) return new(19);
                    continue;
                }
                if (candidate.StackableType is "[booster]" or "[booster selection]") continue;
                if (candidate is { EquipmentSlot:23, CreatureSubtype:>0 }) continue;
                if (!candidate.Stackable && candidate.InventoryCategory == 1 && !cera.PremiumItems.Contains(candidate.Id)
                    && !NativeCeraSpecialIds.Contains(candidate.Id)) continue;
                if (!CanDeliverCeraItem(candidate) || cera.PremiumItems.Contains(candidate.Id) ||
                    candidate.Id is 193 or 29147 or 29392 or 29741 or 30038 or 30305) return new(19);
            }
            if (cera.RestrictedItems.Contains(source.ItemId)) return new(19);
            if (booster.Consume)
                state = state with { Items = state.Items.Where(i => i != source || source.Count > 1)
                    .Select(i => i == source ? source with { Count = source.Count - 1 } : i).ToArray() };
            WorldCoolTimeItem? overflow = null;
            if (continuous.CoolTimeEnabled)
            {
                var cool = new WorldCoolTimeItem(source.ItemId, checked(now + (uint)continuous.CoolTimeMilliseconds / 1000));
                var active = state.CoolTimeItems.Where(i => i.ExpireUtcSecond > now).ToArray();
                if (active.Length >= 50) overflow = cool;
                else state = state with { CoolTimeItems = [..active,cool] };
            }
            var changes = new Dictionary<int,ItemGrant>();
            var output = new List<NativeCeraOutput>();
            var contracts = new List<NativePremiumTime>();
            var creatureSlots = new List<int>();
            bool mail = false;
            foreach (var reward in picked?.Select(p=>new NativeCeraOutput(p.Item,p.Count)) ?? booster.Draw())
            {
                var choice=picked?.First(p=>p.Item==reward.ItemId);
                if (reward.ItemId!=1 && items.Get(reward.ItemId) is { EquipmentSlot:23, CreatureSubtype:>0 } egg)
                {
                    for (int n=0;n<reward.Count;n++)
                    {
                        var (next,petSlot)=InsertRewardCreature(db,tx,state,egg,role.Id,resources);
                        if (petSlot<0) return new(203);
                        state=next;
                        creatureSlots.Add(petSlot);
                        output.Add(new(egg.Id,1));
                    }
                    continue;
                }
                if (cera.Contracts.TryGetValue(reward.ItemId,out var contract))
                {
                    if (!contract.SupportsCheckout) return new(19);
                    ActivatePackageContract(db,tx,role.AccountId,cera,reward.ItemId,reward.Count,now,contracts);
                    output.Add(reward);
                    continue;
                }
                if(choice!=null && reward.ItemId!=1 && items.Get(reward.ItemId) is {Avatar:{ } suit} outfit)
                {
                    var option=choice.Period<suit.Options.Count ? suit.Options[choice.Period] :
                        new AvatarPurchaseOption(outfit.PeriodDays,0,0,0,choice.Period==255 ?
                            suit.Options.FirstOrDefault(o=>o.Sockets.Length>0)?.Sockets ?? [] : []);
                    for (int copy=0;copy<reward.Count;copy++)
                    {
                        int free=Enumerable.Range(0,105).FirstOrDefault(s=>!state.Items.Any(i=>i.Location=="avatar" && i.Slot==s),-1);
                        var granted=CreateAvatar(db,tx,outfit,role.Id,Math.Max(0,free),choice.Ability,option,now);
                        if(free>=0) state=state with {Items=[..state.Items,granted]};
                        else
                        {
                            InsertMail(db,tx,role.Id,role.Id,role.Name,CashShopMailText(archive),0,granted,now,0);
                            mail=true;
                        }
                        output.Add(new(outfit.Id,NativeLibcRandom.Shared.NextInt31()));
                    }
                    continue;
                }
                if (reward.ItemId != 1 && items.Get(reward.ItemId) is { Stackable: false, InventoryCategory: 1 } gear &&
                    !cera.PremiumItems.Contains(gear.Id) && !NativeCeraSpecialIds.Contains(gear.Id))
                {
                    for (int copy = 0; copy < reward.Count; copy++)
                    {
                        var instance = gear.RandomOption
                            ? NativeItemFactory.Standalone.CreateRandomOptionEquipment(gear, 0,
                                definition.UnsealsRewardOptions ? resources.OptionGive.Generate(gear) : null)
                            : NativeItemFactory.Standalone.CreateDefault(gear, 1, 0);
                        if (gear.Id is 29147 or 29392 or 29741 or 30038 or 30305)
                            instance = instance with { Attributes = 12 };
                        if (TryInsertPreparedItems(state, [instance], items, out var inserted))
                        {
                            state = inserted.State;
                            foreach (var changed in inserted.Changed) changes[changed.Slot] = changed;
                        }
                        else
                        {
                            InsertMail(db, tx, role.Id, role.Id, role.Name, CashShopMailText(archive), 0,
                                instance with { Location = "mail" }, now, 0);
                            mail = true;
                        }
                        output.Add(new(gear.Id, instance.WireAddInfo));
                    }
                    continue;
                }
                state = DeliverCeraBonus(db,tx,role,state,changes,archive,cera,reward,now,out bool mailed);
                mail |= mailed;
                if (reward.ItemId != 1 && !items.Get(reward.ItemId).Stackable)
                    for (int k = 0; k < reward.Count; k++) output.Add(reward);
                else output.Add(reward);
            }
            using var response = new PacketWriter();
            response.Byte(1); response.U16(slot);
            response.I32(booster.Consume ? source.Count - 1 : source.Count);
            response.U16(checked((ushort)output.Count));
            foreach (var reward in output) { response.I32(reward.ItemId); response.I32(reward.Count); }
            var changedSlots = changes.Keys.Append((int)slot);
            if (output.Any(i => i.ItemId == 1)) changedSlots = changedSlots.Append(1);
            if (contracts.Count > 0)
            {
                loaded = ReconcileContractSkills(db,tx,loaded with { State = state },archive);
                state = loaded.State;
            }
            ValidateWorldState(role, state);
            SaveWorldAndItems(db, tx, role.Id, state);
            tx.Commit();
            return new(0, loaded with { State = state }, changedSlots.Distinct().ToArray(), response.ToArray(), mail, overflow)
                { ActivatedContracts = contracts, CreatureSlots = creatureSlots };
        }
    }
}
