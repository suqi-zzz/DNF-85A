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
}

internal sealed partial class LocalStore
{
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
