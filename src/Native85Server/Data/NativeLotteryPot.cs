using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeLotteryPot
{
    private readonly NativeCeraOutput _fallback;
    private readonly List<(int End,NativeCeraOutput Reward)> _outcomes = [];

    internal NativeLotteryPot(NativePvfArchive archive,NativeItemDefinition item)
    {
        var tokens = archive.Tokens(item.Resource);
        var values = new List<int>();
        for (int i=0;i<tokens.Count;i++)
            if (tokens[i].Type==5 && tokens[i].Text=="[int data]")
                while (i+1<tokens.Count && tokens[i+1].Type is 2 or 3 or 4)
                    values.Add(tokens[++i].ScanInt(item.Resource));
        bool single = item.StackableType=="[legacy]";
        int prefix = single ? 1 : 2, width = single ? 2 : 3;
        if (values.Count < prefix || (values.Count-prefix)%width!=0) throw new InvalidDataException(item.Resource);
        _fallback = new(values[0],single ? 1 : values[1]);
        int total = 0;
        for (int i=prefix;i<values.Count;i+=width)
        {
            int count = single ? 1 : values[i+2];
            if (count<=0 || values[i+1]<0) throw new InvalidDataException(item.Resource);
            total = checked(total+values[i+1]);
            _outcomes.Add((total,new(values[i],count)));
        }
    }

    internal NativeCeraOutput Draw(NativeMt19937 random)
    {
        uint roll=random.NextInclusive(100000);
        return _outcomes.FirstOrDefault(o => roll < o.End).Reward is {ItemId: not -1} reward ? reward : _fallback;
    }
}

internal sealed record LotteryOutcome(byte Error, LoadedCharacter? Owner = null, byte[]? Packet = null, bool Charged = false,
    byte[]? Broadcast = null)
{
    internal (string Location,int Slot)[] BoxChanges { get; init; } = [];
    internal IReadOnlyList<byte[]> MailResults {get;init;}=[];
    internal IReadOnlyList<NativePremiumTime> ActivatedContracts {get;init;}=[];
}

internal sealed partial class LocalStore
{
    private readonly Dictionary<int,NativeMt19937> _lotteryRandom = [];
    internal LotteryOutcome OpenLotteryPot(LocalCharacter role, NativePvfResources settings, ushort slot, ushort worldUid)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var archive = settings.Archive;
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],archive);
            var state=owner.State;
            var source=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==slot);
            if (source==null) return new(21);
            var catalog=NativeItemCatalog.For(archive);
            var pot=catalog.Get(source.ItemId);
            if (pot.MinimumLevel > role.Level) return new(14);
            if (pot.StackableType is not ("[legacy]" or "[stackable legacy]" or "[upgradable legacy]")) return new(17);
            int costId=source.ItemId & 0xff;
            int cost=catalog.Contains(costId) ? catalog.Get(costId).LotteryCost : 0;
            if (state.Money < cost) return new(10);
            if (!_lotteryRandom.TryGetValue(source.ItemId,out var random))
                _lotteryRandom.Add(source.ItemId,random=new(unchecked((uint)_clock.GetUtcNow().ToUnixTimeSeconds())));
            var draw = new NativeLotteryPot(archive,pot).Draw(random);
            WorldState Debit(WorldState owned)
            {
                var original=owned.Items.Single(i=>i.Location=="main" && i.Slot==slot && i.ItemId==source.ItemId);
                return owned with {Items=owned.Items.Where(i=>i!=original || original.Count>1)
                    .Select(i=>i==original ? original with {Count=original.Count-1} : i).ToArray()};
            }
            int destination=0;
            WorldItem reward;
            byte[]? broadcast=null;
            if (draw.ItemId==0 && draw.Count>0)
            {
                if ((long)state.Money+draw.Count > settings.QuestRewards.MoneyLimit(role.Level)) return new(22);
                state=Debit(state) with {Money=state.Money+draw.Count};
                reward=new("main",0,0,draw.Count,0,true,int.MaxValue);
                if (pot.LotteryGoldAnnouncement > 0 && draw.Count>=pot.LotteryGoldAnnouncement)
                {
                    using var announce = new PacketWriter(); announce.Byte(9); announce.U16(worldUid);
                    announce.I32(source.ItemId); announce.I32(draw.Count); broadcast=announce.ToArray();
                }
            }
            else if (catalog.Contains(draw.ItemId) && catalog.Get(draw.ItemId) is { Avatar: { } avatar } outfit)
            {
                destination=Enumerable.Range(0,105).FirstOrDefault(s=>!state.Items.Any(i=>i.Location=="avatar" && i.Slot==s),-1);
                if (destination<0) return new(4);
                reward=CreateAvatar(db,tx,outfit,role.Id,destination,0,new(outfit.PeriodDays,0,0,0,[]),
                    _clock.GetUtcNow().ToUnixTimeSeconds());
                state=Debit(state);
                state=state with {Items=[..state.Items,reward], Money=state.Money-cost};
            }
            else if (catalog.Contains(draw.ItemId) && catalog.Get(draw.ItemId) is { EquipmentSlot:23, CreatureSubtype:>0 } egg)
            {
                (state,destination)=InsertRewardCreature(db,tx,state,egg,role.Id,settings);
                if (destination<0) return new(4);
                reward=state.Items.Single(i=>i.Location=="creature" && i.Slot==destination);
                state=Debit(state) with {Money=state.Money-cost};
            }
            else
            {
                if (!catalog.Contains(draw.ItemId)) return new(17);
                var item = catalog.Get(draw.ItemId);
                if (item.InventoryCategory is 5 or 6 or 7 or 8) return new(17);
                bool Free(int page) => NativeItemDefinition.StorageSlots(page,state.InventoryCapacity)
                    .Any(s => state.Items.All(i=>i.Location!="main" || i.Slot!=s));
                if (Enumerable.Range(3,6).All(s=>state.Items.Any(i=>i.Location=="main" && i.Slot==s)) &&
                    (!Free(1) || source.Count>1 && !Free(2) || !Free(3) || !Free(10))) return new(4);
                if (source.ItemId==2670497 && state.Items.Any(i=>i.Location=="main" && i.ItemId is >=2670493 and <=2670496 && i.Count>=10))
                    return new(4);
                if (source.ItemId!=2670283) state=Debit(state);
                if(item.RandomOption)
                {
                    var options=settings.OptionGive.Generate(item);
                    if(options==null) return new(17);
                    reward=NativeItemFactory.Standalone.CreateRandomOptionEquipment(item,0,options);
                }
                else reward=NativeItemFactory.Standalone.CreateDefault(item,item.Stackable ? draw.Count : 1,0);
                if (pot.StackableType=="[upgradable legacy]" && !item.Stackable && item.EquipmentSlot!=11)
                    reward=reward with {Attributes=settings.LotteryUpgrades.Roll()};
                if (!TryInsertPreparedItems(state,[reward],catalog,out var inserted)) return new(4);
                state=inserted.State;
                if (source.ItemId==2670283) state=Debit(state);
                destination=inserted.Changed.Single().Slot;
                state=state with {Money=state.Money-cost};
                if (pot.StackableType=="[upgradable legacy]" && settings.LotteryUpgrades.Announce(item,reward))
                {
                    using var announce=new PacketWriter(); announce.Byte(2); announce.Byte(1); announce.U16(worldUid);
                    announce.I32(item.Id); announce.Byte((byte)(reward.Attributes & 31)); broadcast=announce.ToArray();
                }
            }
            using var w=new PacketWriter(); w.Byte(1); w.U16(slot); w.U16(checked((ushort)destination)); w.I32(reward.ItemId);
            w.I32(reward.Avatar?.Remaining(_clock.GetUtcNow().ToUnixTimeSeconds()) ?? reward.WireAddInfo);
            w.U16((ushort)reward.Durability); w.Byte(reward.Attributes);
            w.Byte(reward.DisplayAmplifyType); w.U16(reward.DisplayAmplifyValue);
            if (reward.Avatar is {} appearance) WorldPackets.WriteAvatarData(w,appearance);
            WorldPackets.ItemTail(w,reward);
            ValidateWorldState(role,state); SaveWorldAndItems(db,tx,role.Id,state); tx.Commit();
            return new(0,owner with {State=state},w.ToArray(),draw.ItemId!=0 && cost>0,broadcast);
        }
    }
}

internal sealed class NativeLotteryUpgrades
{
    private readonly int[] _bands;
    private readonly int _rarity, _upgrade;
    internal NativeLotteryUpgrades(NativePvfArchive archive)
    {
        const string path="etc/serverparameter.etc"; var tokens=archive.Tokens(path);
        int[] Values(string tag,int count)
        {
            int at=NativePvfSections.FindUnique(tokens,path,tag)+1;
            if (tokens.Count-at<count) throw new InvalidDataException(path);
            return tokens.Skip(at).Take(count).Select(t=>t.ScanInt(path)).ToArray();
        }
        _bands=Values("[upgrade with legacy]",9);
        _rarity=Values("[notice legacy with rarity]",1)[0];
        _upgrade=Values("[notice legacy with upgrade]",1)[0];
    }
    internal byte Roll()
    {
        var random=NativeLibcRandom.Shared; int roll=random.GetRandInt(10000);
        int index=roll<_bands[2] ? 0 : roll<_bands[2]+_bands[5] ? 3 : 6;
        int value=_bands[index]+random.GetRandInt(checked(1000*(_bands[index+1]-_bands[index])+999))/1000;
        return value is >=0 and <32 ? (byte)value : (byte)0;
    }
    internal bool Announce(NativeItemDefinition item,WorldItem reward) => item.Rarity>=_rarity || (reward.Attributes&31)>=_upgrade;
}
