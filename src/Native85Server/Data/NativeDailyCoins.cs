using Native85Server.Protocol;

namespace Native85Server.Data;

internal enum DailyCoinAction { Select, Reset, Claim }
internal sealed record DailyCoinResult(LoadedCharacter Owner,int Granted,int Missing,long NextReset)
{
    internal byte[] Notice()
    {
        using var packet=new PacketWriter();
        packet.Byte(Owner.State.DailyCoinClosed ? (byte)1 : (byte)0);
        packet.I32(Missing);
        return packet.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal void RecordWorldExit(int characterId)
    {
        using var db=Open();using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.LastWorldExitUtc',$now) WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$now",_clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$id",characterId);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidDataException($"保存离开世界时间失败：角色 {characterId} 缺少世界状态。");
    }

    internal DailyCoinResult DailyCoins(LocalCharacter role,NativePvfResources resources,DailyCoinAction action)
    {
        lock(_gate)
        {
            using var db=Open();using var tx=db.BeginTransaction(deferred:false);
            var local=_clock.GetUtcNow().ToOffset(TimeSpan.FromHours(8));long now=local.ToUnixTimeSeconds();
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state=owner.State;
            var window=CoinWindow(local,LoadEventWords(db,tx,13,now),action==DailyCoinAction.Select);
            var tiers=LoadEventWords(db,tx,4,now);
            int level=owner.Character.Level;
            int levelQuota=tiers is { } limits ? level<=17 ? limits.First&255 : level<=26 ? limits.First>>8 : limits.Second&255 : 1;
            int claimQuota=tiers is { } eventCoins ? eventCoins.First&255 : 1;
            int bonus=0;
            foreach(var active in ActiveContracts(db,tx,role.AccountId,now))
                if(NativeCeraCatalog.For(resources.Archive).ContractsByType.TryGetValue(active.Type,out var product) &&
                    (product.ApplyWeekdays.Length==0 || product.ApplyWeekdays.Contains((int)local.DayOfWeek)))
                    bonus=checked(bonus+product.AdvantageCoins);
            if(action!=DailyCoinAction.Claim && (state.DailyCoinResetUtc==null || state.DailyCoinResetUtc<window.Last))
            {
                bool due=true;
                if(action==DailyCoinAction.Select)
                {
                    using var previous=db.CreateCommand();previous.Transaction=tx;
                    previous.CommandText="SELECT json_extract(document,'$.LastWorldExitUtc') FROM character_world_state WHERE character_id=$id";
                    previous.Parameters.AddWithValue("$id",role.Id);
                    var lastExit=previous.ExecuteScalar();
                    due=lastExit is DBNull || (long)lastExit!<=window.Last;
                }
                if(due)state=state with {DailyCoinResetUtc=window.Last,DailyCoinClosed=state.OrdinaryCoins>=checked(levelQuota+bonus)};
            }
            int granted=0;
            if(action==DailyCoinAction.Claim && !state.DailyCoinClosed)
            {
                granted=Math.Max(0,checked(claimQuota+bonus)-state.OrdinaryCoins);
                state=state with {Coins=checked(state.Coins+granted),DailyCoinClosed=true};
            }
            if(state!=owner.State) SaveWorldDocument(db,tx,role.Id,state);
            tx.Commit();
            // SendOpenflag starts at zero outside event 4; the claim dispatcher itself starts at one.
            int missing=state.DailyCoinClosed ? 0 : Math.Max(0,checked((tiers.HasValue ? claimQuota : 0)+bonus)-state.OrdinaryCoins);
            return new(owner with {State=state},granted,missing,window.Next);
        }
    }

    private (long Last,long Next) CoinWindow(DateTimeOffset local,(int First,int Second)? extra,bool selection)
    {
        long midnight=new DateTimeOffset(local.Year,local.Month,local.Day,0,0,0,local.Offset).ToUnixTimeSeconds();
        var hours=new List<int>{_eventSchedule.ResetHour};
        if(extra is {First:<=23} configured)
        {
            hours.Add(configured.First);
            if(configured.Second<=23)hours.Add(configured.Second);
        }
        hours.Sort();
        int next=hours.FindIndex(hour=>hour>local.Hour);
        int previous=next switch {0=>hours[^1]-24,-1=>hours[^1],_=>hours[next-1]};
        // VM getLastEventTime (0x84EC120) returns the trailing -1 sentinel outside its sorted hours on selection.
        if(selection && extra.HasValue && next is -1 or 0) previous=-1;
        return (midnight+previous*3600L,midnight+(next<0 ? hours[0]+24 : hours[next])*3600L);
    }
}
