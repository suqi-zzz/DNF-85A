using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (byte Error,int Remaining,List<LoadedCharacter> Arrivals) PartyTeleport(IReadOnlyList<LocalCharacter> roles,
        int leader,TownAreaRequest place,NativePvfResources resources,bool move,bool gm,long now)
    {
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:!move);
        var players=roles.Select(role=>LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive)).ToList();
        var manager=players.Single(p=>p.Character.Id==leader);
        int remaining=checked((int)Math.Max(0,manager.State.PartyTeleportUntil-now));
        if(!resources.Towns.Towns.TryGetValue(place.Village,out var town) || town.GateArea==place.Area ||
            !resources.TownTravel.TryGetArea(place.Village,place.Area,out _) || !town.Areas.TryGetValue(place.Area,out var area) ||
            area.Type is "[fishing place]" or "[safe zone against a]" or "[safe zone against b]" || place.Village is 7 or 8 or 10)
            return (19,remaining,[]);
        var aura=manager.State.Items.SingleOrDefault(i=>i.Location=="equipment" && i.Slot==9 && i.Avatar!=null);
        int? seconds=aura==null ? null : NativeItemCatalog.For(resources.Archive).Get(aura.ItemId).Avatar?.PartyTeleportSeconds;
        if((!gm || move) && seconds==null) return (aura==null ? (byte)17 : (byte)23,remaining,[]);
        if(!gm && remaining>0) return (22,remaining,[]);
        foreach(var player in players)
        {
            if(!resources.TownTravel.TryGetArea(player.State.Village,player.State.Area,out _) ||
                (player.Character.Id==leader && player.State.Village==place.Village && player.State.Area==place.Area))
                return (19,remaining,[]);
            byte error=town.CheckMove(player,false);
            if(error!=0) return (error,remaining,[]);
        }
        if(!move) return (0,remaining,[]);
        for(int i=0;i<players.Count;i++)
        {
            var player=players[i];
            var state=player.State with {Village=place.Village,Area=place.Area,X=place.X,Y=place.Y,Direction=place.Direction,
                PartyTeleportUntil=player.Character.Id==leader ? checked(now+seconds!.Value) : player.State.PartyTeleportUntil};
            ValidateWorldState(player.Character,state);
            SaveWorldDocument(db,tx,player.Character.Id,state);
            players[i]=player with {State=state};
        }
        tx.Commit();
        return (0,0,players);
    }
}
