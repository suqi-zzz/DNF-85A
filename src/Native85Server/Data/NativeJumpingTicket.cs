using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,byte Error) UseJumpingTicket(LocalCharacter role,NativePvfResources resources,JumpingTicketRequest request)
    {
        if(request.Kind is not (1 or 2) || request.Growth is <1 or >4) return (null,17);
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var template=resources.Templates[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
        bool awakening=request.Kind==2;
        if(awakening && !Characters(db,tx,role.AccountId).Any(c=>c.Level>=60)) return (null,8);
        if(owner.Character.Level>17) return (null,18);
        int id=awakening ? 2675817 : 2675816;
        var stock=owner.State.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.Slot);
        if(stock is not {Stackable:true,Count:>0} || stock.ItemId!=id) return (null,17);
        var items=NativeItemCatalog.For(resources.Archive);
        var item=items.Get(id);
        if(stock.UnlockAtUtc.HasValue || IsExpiredDailyItem(stock,items,_clock.GetUtcNow().ToUnixTimeSeconds())) return (null,19);
        if(!item.UsableJobs.Contains(NativeJobIds.AllTag) && !item.UsableJobs.Contains(role.Job)) return (null,17);
        var skills=NativeCharacterSkillGrants.For(resources.Archive);
        if(!skills.HasGrowthStage(role.Job,request.Growth,0) || awakening && !skills.HasGrowthStage(role.Job,request.Growth,1))
            return (null,17);
        var updated=owner with {State=owner.State with {Items=owner.State.Items.Where(i=>i!=stock || i.Count>1)
            .Select(i=>i==stock ? i with {Count=i.Count-1}:i).ToArray()}};
        void Advance(int target)
        {
            int gain=NativeCharacterInitialData.LevelExperience(resources.Archive,target)-updated.State.Experience;
            updated=NativeExperience.Add(updated,gain,template,resources.Archive);
        }
        void Grow(int stage)
        {
            var changed=updated.Character with {GrowType=(byte)((role.GrowType&128)|request.Growth|(stage<<4))};
            updated=new(changed,skills.ChangeGrowth(changed,template,updated.State));
        }
        Advance(20);Grow(0);
        if(awakening) { Advance(50);Grow(1);Advance(55); }
        updated=resources.Quests.CompleteJumpingQuests(updated);
        using var cmd=db.CreateCommand();cmd.Transaction=tx;
        cmd.CommandText="UPDATE characters SET grow_type=$grow WHERE id=$id AND account_id=$account AND slot>=0";
        cmd.Parameters.AddWithValue("$grow",updated.Character.GrowType);
        cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$account",role.AccountId);
        if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("越级券写入职业时角色归属发生变化");
        SaveDungeonCharacter(db,tx,updated);
        tx.Commit();
        return (updated,0);
    }
}
