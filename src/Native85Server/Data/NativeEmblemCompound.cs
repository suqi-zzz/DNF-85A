using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeEmblemCompound
{
    internal sealed record Rule(int Fee,int[] Boosters);
    internal readonly Dictionary<int,Rule> Grades = [];
    internal NativeEmblemCompound(NativePvfArchive archive)
    {
        const string path="etc/serverparameter.etc";
        var tokens=archive.Tokens(path);
        int at=NativePvfSections.FindUnique(tokens,path,"[emblem compound info]")+1;
        while (at<tokens.Count && tokens[at].Type!=5)
        {
            if (at+6>=tokens.Count) throw new InvalidDataException(path);
            int grade=tokens[at++].ScanInt(path), fee=tokens[at++].ScanInt(path);
            if (grade is <0 or >6 || fee< -1) throw new InvalidDataException(path+" [emblem compound info]");
            int[] outputs=new int[5];
            for(int i=0;i<outputs.Length;i++) outputs[i]=tokens[at++].ScanInt(path);
            Grades[grade]=new(fee,outputs);
        }
        if(at>=tokens.Count || tokens[at].Text!="[/emblem compound info]") throw new InvalidDataException(path);
    }
    internal static int Choose(ushort first,ushort second)
    {
        int[] counts=new int[5];
        for(int i=0;i<counts.Length;i++) counts[i]=((first>>i)&1)+((second>>i)&1);
        int total=counts.Sum();
        if(total==0) return -1;
        int unit=10000/total, roll=NativeLibcRandom.Shared.GetRandInt(unit*total);
        for(int i=0;i<counts.Length;i++)
        {
            roll-=counts[i]*unit;
            if(roll<0) return i;
        }
        return -1;
    }
}

internal sealed record EmblemMaterial(int Item,ushort Slot);
internal sealed record EmblemPair(EmblemMaterial First,EmblemMaterial Second)
{
    internal static EmblemPair Read(byte[] bytes)
    {
        var r=new PacketReader(bytes);
        EmblemMaterial Next()=>new(r.I32(),r.U16());
        var pair=new EmblemPair(Next(),Next()); r.EndWithCipherTail(); return pair;
    }
}

internal sealed partial class LocalStore
{
    internal BoosterUseResult CombineEmblems(LocalCharacter role,NativePvfResources resources,EmblemPair request)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var archive=resources.Archive;
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],archive);
        var catalog=NativeItemCatalog.For(archive);
        var state=owner.State;
        var items=state.Items.ToList();
        var slots=new HashSet<int>();
        var definitions=new List<NativeItemDefinition>();
        foreach (var material in new[]{request.First,request.Second})
        {
            if (!catalog.Contains(material.Item)) return new(17);
            var def=catalog.Get(material.Item);
            if (def.StackableType!="[avatar emblem]") return new(23);
            var source=items.Find(i=>i.Location=="main" && i.Slot==material.Slot);
            if (source==null || source.ItemId!=material.Item || source.Count<1) return new(17);
            if (source.UnlockAtUtc.HasValue) return new(213);
            definitions.Add(def); slots.Add(material.Slot);
            if(source.Count==1) items.Remove(source);
            else items[items.IndexOf(source)]=source with {Count=source.Count-1};
        }
        int grade=definitions[0].Grade;
        if(grade!=definitions[1].Grade) return new(216);
        if(grade is <0 or >6) return new(17);
        if(!resources.EmblemCompound.Grades.TryGetValue(grade,out var rule) || rule.Fee<0) return new(7);
        int type=NativeEmblemCompound.Choose(definitions[0].EmblemTargetMask,definitions[1].EmblemTargetMask);
        if(type<0) return new(23);
        int id=rule.Boosters[type];
        if(!catalog.Contains(id) || catalog.Get(id).StackableType!="[booster]") return new(22);
        if(state.Money<rule.Fee) return new(10);
        var prizes=NativeBooster.Read(archive,catalog.Get(id)).Draw().ToArray();
        state=state with {Money=state.Money-rule.Fee,Items=items.ToArray()};
        slots.Add(0);
        bool mail=false;
        var now=_clock.GetUtcNow();
        using var response=new PacketWriter();
        response.Byte(1); response.Byte(checked((byte)prizes.Length));
        foreach(var prize in prizes)
        {
            response.I32(prize.ItemId); response.I32(prize.Count);
            if(!catalog.Contains(prize.ItemId)) continue;
            var def=catalog.Get(prize.ItemId);
            var item=NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(def,def.Stackable ? prize.Count : 1,prize.Count);
            if(TryInsertPreparedItems(state,[item],catalog,out var inserted))
            {
                state=inserted.State;
                foreach(var row in inserted.Changed) slots.Add(row.Slot);
            }
            else
            {
                var strings=NativeScriptStrings.For(archive);
                var sender=strings.Lookup(4,"game_server_msg_122"u8,false);
                var text=strings.Lookup(4,"game_server_msg_123"u8,false);
                InsertMail(db,tx,role.Id,0,sender[..Math.Min(29,sender.Length)].ToArray(),text[..Math.Min(255,text.Length)].ToArray(),
                    0,item with {Location="mail"},now.ToUnixTimeSeconds(),MailExpiration(now));
                mail=true;
            }
        }
        SaveWorldAndItems(db,tx,role.Id,state); tx.Commit();
        return new(0,owner with {State=state},slots.Order().ToArray(),response.ToArray(),mail);
    }
}
