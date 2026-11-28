using System.Runtime.CompilerServices;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed class NativeQuestShop
{
    private sealed record Status(string Attribute, int Price, List<(int Level,int Count)> Levels);
    private readonly Dictionary<int,Status> _statuses = [];
    private readonly Dictionary<string,int> _ids = new(StringComparer.Ordinal);
    private readonly (int Initial,int Increase,int Maximum) _reset;
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeQuestShop> Catalogs = new();
    internal static NativeQuestShop For(NativePvfArchive archive) => Catalogs.GetValue(archive,a=>new(a));

    private NativeQuestShop(NativePvfArchive archive)
    {
        const string path="etc/questshop.etc";
        var t=archive.Tokens(path);
        int Read(ref int i) => ++i<t.Count ? t[i].ScanInt(path) : throw new InvalidDataException(path);
        for (int i=0;i<t.Count;i++)
        {
            if (t[i].Type!=5) continue;
            if (t[i].Text=="[initialization costs]") _reset=(Read(ref i),Read(ref i),Read(ref i));
            else if (t[i].Text=="[quest status]")
            {
                int id=Read(ref i), price=0;
                string? attribute=null;
                var levels=new List<(int,int)>();
                while (++i<t.Count && t[i].Text!="[/quest status]")
                {
                    if(t[i].Type!=5)continue;
                    switch(t[i].Text)
                    {
                        case "[quest status info]":
                            if(++i>=t.Count || t[i].Type!=7)throw new InvalidDataException(path);
                            attribute=t[i].Text;
                            break;
                        case "[quest point]": price=unchecked((byte)Read(ref i)); break;
                        case "[level info]":
                            while(i+1<t.Count && t[i+1].Type is 2 or 3 or 4)
                                levels.Add((unchecked((byte)Read(ref i)),unchecked((byte)Read(ref i))));
                            break;
                    }
                }
                if(attribute==null || i==t.Count)throw new InvalidDataException($"QP 属性定义截断：{id}");
                _statuses.TryAdd(id,new(attribute,price,levels)); _ids[attribute]=id;
            }
        }
    }
    internal void WritePurchases(PacketWriter w, WorldState state)
    {
        var rows=state.QuestShopPurchases.Where(row=>_ids.ContainsKey(row.Key)).OrderBy(row=>_ids[row.Key]).ToArray();
        w.Byte(checked((byte)rows.Length));
        foreach(var row in rows){w.Byte(checked((byte)_ids[row.Key]));w.U16(row.Value);}
    }
    internal (ushort Error,WorldState State,ushort Total) Buy(WorldState state,byte level,byte id,byte count)
    {
        if (!_statuses.TryGetValue(id,out var status)) return (1,state,0);
        int total=state.QuestShopPurchases.GetValueOrDefault(status.Attribute)+count;
        if(total>status.Levels.Where(r=>r.Level<=level).Sum(r=>r.Count))return (14,state,0);
        if(status.Price<=0)return (1,state,0);
        int cost=checked(count*status.Price);
        if(cost>state.QuestPoints)return (22,state,0);
        var updated=state with { QuestPoints=state.QuestPoints-cost,QuestShopPurchases=new(state.QuestShopPurchases)
            { [status.Attribute]=checked((ushort)total) } };
        return (0,updated,(ushort)total);
    }
    internal int ResetCost(ushort count) => count==0 ? _reset.Initial : checked((int)Math.Min(_reset.Maximum,
        _reset.Initial+(long)_reset.Increase*count));
}

internal sealed partial class LocalStore
{
    internal (ushort Error,LoadedCharacter Owner,ushort Count) ChangeQuestShop(LocalCharacter role, NativePvfResources settings,
        bool reset,byte id,byte count)
    {
        lock(_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var state=owner.State;
            ushort total=0;
            if (reset)
            {
                int cost=settings.QuestShop.ResetCost(state.QuestShopResets);
                if(cost<0 || state.Money<cost)return (10,owner,0);
                state=settings.Quests.ResetQuestPoints(state) with { Money=state.Money-cost,
                    QuestShopResets=unchecked((ushort)(state.QuestShopResets+1)) };
            }
            else
            {
                var change=settings.QuestShop.Buy(state,owner.Character.Level,id,count);
                if(change.Error!=0)return (change.Error,owner,0);
                state=change.State;total=change.Total;
            }
            ValidateWorldState(role,state);
            SaveWorldDocument(db,tx,role.Id,state); tx.Commit();
            return (0,owner with { State=state },total);
        }
    }
}
