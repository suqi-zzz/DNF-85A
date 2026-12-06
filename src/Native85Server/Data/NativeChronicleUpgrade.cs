using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record ChronicleRequest(ushort TicketSlot,int Ticket,ushort TargetSlot,int Target,byte Grade)
{
    internal static ChronicleRequest Read(byte[] bytes)
    {
        var r=new PacketReader(bytes);
        var value=new ChronicleRequest(r.U16(),r.I32(),r.U16(),r.I32(),r.Byte());
        r.EndWithCipherTail();
        return value;
    }
}

internal sealed class NativeEquipmentGradeSamples
{
    private readonly List<int>[] _samples=Enumerable.Range(0,5).Select(_=>new List<int>()).ToArray();

    internal NativeEquipmentGradeSamples(NativePvfArchive archive)
    {
        const string path="etc/equipmentgradesample.etc";
        var tokens=archive.Tokens(path);
        for(int at=0;at<tokens.Count;at++)
            for(int grade=0;grade<_samples.Length;grade++)
                if(tokens[at] is {Type:5,Text:{ } tag} && tag==$"[grade_{grade}]")
                {
                    while(at+1<tokens.Count && tokens[at+1].Type!=5)
                        _samples[grade].Add(tokens[++at].ScanInt(path));
                    break;
                }
        if(_samples.Any(row=>row.Count<100)) throw new InvalidDataException(path);
    }
    internal int Roll(byte grade)
    {
        int index=NativeLibcRandom.Shared.GetRandInt(100);
        return grade<_samples.Length && (uint)index<100 ? _samples[grade][index] : 0;
    }
    internal int[] GradesForSeed(int seed) => Enumerable.Range(0,_samples.Length).Where(i=>_samples[i].Contains(seed)).ToArray();
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner,byte Error,byte[] Body) EnchantChronicle(LocalCharacter role,ChronicleRequest request,
        NativePvfResources settings,bool? forced)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var state=owner.State;
        (LoadedCharacter,byte,byte[]) Reject(byte error)=>(owner,error,[0,error]);
        var target=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.TargetSlot);
        var reagent=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.TicketSlot);
        if(target?.UnlockAtUtc!=null || reagent?.UnlockAtUtc!=null) return Reject(213);
        if(target==null || reagent==null || target.ItemId!=request.Target || reagent.ItemId!=request.Ticket ||
            target.Stackable || !reagent.Stackable || target.Slot<9 || request.Grade>31) return Reject(19);
        var catalog=NativeItemCatalog.For(settings.Archive);
        var equipment=catalog.Get(target.ItemId); var material=catalog.Get(reagent.ItemId);
        if(!target.Identified) return Reject(174);
        if(equipment.EquipmentSlot is <11 or >22 or 12 || target.Durability!=equipment.Durability) return Reject(7);
        var rules=NativeEquipmentUpgradeRules.For(settings.Archive,target.AmplifyType!=0);
        if(FreeUpgradeSlots(state)<rules.RequiredDestroyResultSlots(equipment.Rarity)+(target.AmplifyType!=0?1:0)) return Reject(21);
        var gear=settings.Archive.Tokens(equipment.Resource);
        int at=NativePvfSections.FindUnique(gear,equipment.Resource,"[character item check]",false);
        if(at<0) return Reject(19);
        bool jobAllowed=false;
        for(at++;at<gear.Count && gear[at].Type!=5;at+=3)
        {
            if(at+2>=gear.Count || gear[at+2].Type!=7) throw new InvalidDataException(equipment.Resource+" [character item check]");
            if(gear[at].ScanInt(equipment.Resource)==role.Job && gear[at+1].ScanInt(equipment.Resource)==role.FirstGrowType) jobAllowed=true;
        }
        if(!jobAllowed) return Reject(1);
        var t=settings.Archive.Tokens(material.Resource);
        int section=NativePvfSections.FindUnique(t,material.Resource,"[3choro enchant]",false);
        if(section<0) return Reject(19);
        int groupAt=NativePvfSections.FindUnique(t,material.Resource,"[type]")+1;
        if(groupAt>=t.Count || section+3>=t.Count || t[section+1].Text!="[probability]") throw new InvalidDataException(material.Resource);
        int group=t[groupAt].ScanInt(material.Resource);
        if(group is <0 or >3) throw new InvalidDataException(material.Resource+" [type]");
        byte flag=checked((byte)(1|group<<1|request.Grade<<3));
        if(target.ChronicleSkills>255 || target.ChronicleSkills==flag) return Reject(19);
        bool matching=false,valid=false;
        string part=equipment.EquipmentType.Trim('[',']');
        for(int i=section+4;i<t.Count && t[i].Text!="[/3choro enchant]";i++)
        {
            if(t[i].Text=="[check]")
            {
                if(i+3>=t.Count) throw new InvalidDataException(material.Resource+" [check]");
                matching=t[i+1].ScanInt(material.Resource)==role.Job && t[i+2].ScanInt(material.Resource)==role.FirstGrowType && t[i+3].Text==part;
            }
            else if(t[i].Text=="[skill]" && matching && i+1<t.Count && t[i+1].ScanInt(material.Resource)==request.Grade) {valid=true;break;}
        }
        if(!valid) return Reject(19);
        int rate=t[section+(target.ChronicleSkills==0?2:3)].ScanInt(material.Resource);
        bool success=forced??(Random.Shared.Next(101)<=rate);
        var items=state.Items.Where(i=>i!=target && i!=reagent).ToList();
        if(reagent.Count>1) items.Add(reagent with {Count=reagent.Count-1});
        IReadOnlyList<ItemGrant> results=[];
        if(success)
        {
            items.Add(target with {ChronicleSkills=target.ChronicleSkills==0?flag:(ushort)(target.ChronicleSkills|flag<<8),
                ChronicleJob=role.Job,ChronicleGrow=(byte)role.FirstGrowType,ChroniclePart=(byte)equipment.EquipmentSlot});
            state=state with {Items=items.ToArray()};
        }
        else
        {
            var rewards=rules.DisjointRewards(settings.Archive,equipment,equipment.Grade,target.Attributes&31,NativeLibcRandom.Shared.GetRandInt);
            if(target.AmplifyType!=0) NativeEquipmentUpgradeRules.For(settings.Archive).AddFailureBonus(rewards,settings.Archive,equipment,equipment.Grade,target.Attributes&31);
            if(!TryInsertPreparedItems(state with {Items=items.ToArray()},rewards,catalog,out var inserted)) return Reject(21);
            state=inserted.State; results=inserted.Changed;
        }
        using var w=new PacketWriter();w.Byte(1);w.U16(request.TicketSlot);w.U16(unchecked((ushort)(reagent.Count-1)));
        w.Byte(success?(byte)1:(byte)0);w.U16(request.TargetSlot);w.Byte(checked((byte)results.Count));
        foreach(var result in results) {w.U16(checked((ushort)result.Slot));w.I32(result.ItemId);w.I32(result.Count);}
        SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
        return (owner with {State=state},0,w.ToArray());
    }

    internal (LoadedCharacter? Owner, byte[] Reply) UpgradeChronicle(LocalCharacter role,ChronicleRequest request,
        NativePvfResources settings)
    {
        lock(_gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var state=owner.State;
            var ticket=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.TicketSlot);
            var target=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.TargetSlot);
            if(target?.UnlockAtUtc!=null || ticket?.UnlockAtUtc!=null) return (null,[0,213]);
            if(ticket==null || target==null || ticket.ItemId!=request.Ticket || target.ItemId!=request.Target ||
                target.Stackable || target==ticket) return (null,[0,1]);
            var items=NativeItemCatalog.For(settings.Archive);
            var source=items.Get(target.ItemId);
            var tool=items.Get(ticket.ItemId);
            if(!ticket.Stackable || !tool.Stackable) return (null,[0,17]);
            var script=settings.Archive.Tokens(tool.Resource);
            int modeAt=NativePvfSections.FindUnique(script,tool.Resource,"[emancipate ticket]",false);
            if(modeAt<0 || modeAt+1>=script.Count) return (null,[0,17]);
            int mode=script[modeAt+1].ScanInt(tool.Resource);
            var (cost,output)=ReadEquipmentConversion(settings.Archive,source);
            if(output.Count==0) return (null,[0,17]);
            if(request.TargetSlot is >=3 and <=8) return (null,[0,19]);
            if(target.Durability<source.Durability) return (null,[0,7]);
            if(!target.Identified || mode is <0 or >3 || mode%2==1 && target.Durability!=source.Durability ||
                !TicketAllowsGrowth(script,tool.Resource,source.GrowthStage)) return (null,[0,174]);
            if(output.Count!=1 || output[0].Count!=1 || !items.Contains(output[0].ItemId) ||
                items.Get(output[0].ItemId).InventoryCategory!=1 || !HasNativeEventItems(state,cost,items)) return (null,[0,174]);
            var removed=RemoveNativeEventItems(state,cost,items);
            if(!removed.Complete || removed.Removed.Any(r => state.Items.Any(i => i.ItemSpace==r.Space && i.Slot==r.Slot &&
                i.UnlockAtUtc.HasValue))) return (null,[0,174]);
            var updated=removed.State.Items.ToList();
            int sourceAt=updated.IndexOf(target);
            int toolAt=updated.FindIndex(i=>i.Location=="main" && i.Slot==ticket.Slot && i.ItemId==ticket.ItemId);
            if(sourceAt<0 || toolAt<0) return (null,[0,174]);
            var replacement=NativeItemFactory.Standalone.CreateDefault(source,1,target.Slot,settings.EquipmentGradeSamples.Roll(request.Grade))
                with { ItemId=output[0].ItemId };
            if(mode%2==1) replacement=replacement with {
                Attributes=(byte)((target.Attributes & 31)<=30 ? target.Attributes & 31 : 0),
                AmplifyType=target.AmplifyType,AmplifyValue=target.AmplifyValue,Enchantment=target.Enchantment };
            updated[sourceAt]=replacement;
            if(updated[toolAt].Count==1) updated.RemoveAt(toolAt);
            else updated[toolAt]=updated[toolAt] with { Count=updated[toolAt].Count-1 };
            var next=removed.State with { Items=updated.ToArray() };
            ValidateWorldState(role,next);
            SaveWorldAndItems(db,tx,role.Id,next);
            using var w=new PacketWriter(); w.Byte(1); w.Byte(checked((byte)(removed.Removed.Count+1)));
            w.Byte(0); w.U16(request.TicketSlot); w.I32(1);
            foreach(var change in removed.Removed) { w.Byte(change.Space); w.U16(checked((ushort)change.Slot)); w.I32(change.Count); }
            var body=w.ToArray();
            tx.Commit();
            return (owner with { State=next },body);
        }
    }

    private static bool TicketAllowsGrowth(IReadOnlyList<ScriptToken> tokens,string path,(byte Group,byte Stage)? target)
    {
        int start=NativePvfSections.FindUnique(tokens,path,"[emancipate grow apply]",false);
        if(start<0) return true;
        int at=start+1;
        bool match=false,hasGroups=false;
        int Number() => at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        while(at<tokens.Count && tokens[at] is {Type:5,Text:"[group]"})
        {
            at++;
            hasGroups=true;
            int group=Number(), count=Number();
            if(count is <=0 or >256) return false;
            for(int i=0;i<count;i++) { int stage=Number(); if(target?.Group==group && target?.Stage==stage) match=true; }
        }
        if(at>=tokens.Count || tokens[at].Text!="[/emancipate grow apply]") throw new InvalidDataException(path);
        return !hasGroups || match;
    }
}
