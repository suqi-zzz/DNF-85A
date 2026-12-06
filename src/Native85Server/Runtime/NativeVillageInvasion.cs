using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record VillageFatigueChanged(Guid Selection):NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    internal sealed record VillageMobRule(ushort Monster,ushort X,ushort Y,int Dungeon,int FightSeconds,int Weight);
    internal sealed record VillageFight(Guid Round,ushort Uid,int Village,int Area,VillageMobRule Rule,long Deadline);
    private sealed record VillageMob(VillageMobRule Rule,Guid? Fighter);
    private sealed class InvasionArea(int limit,int interval,List<VillageMobRule> rules)
    {
        internal readonly Dictionary<ushort,VillageMob> Mobs=[];
        internal long Next;
        internal void Spawn(long now,ref ushort uid)
        {
            Next=now+interval*1000L;
            if(Mobs.Count==limit) return;
            int roll=Random.Shared.Next(rules.Sum(r=>r.Weight));
            var chosen=rules.First(r=>(roll-=r.Weight)<0);
            while(Mobs.ContainsKey(++uid)) { }
            Mobs.Add(uid,new(chosen,null));
        }
        internal byte[] List()
        {
            using var w=new PacketWriter(); w.Byte(checked((byte)Mobs.Count));
            foreach(var (uid,mob) in Mobs)
            {
                w.U16(uid);w.U16(mob.Rule.Monster);w.Byte(mob.Fighter.HasValue?(byte)1:(byte)0);
                w.U16(mob.Rule.X);w.U16(mob.Rule.Y);
            }
            return w.ToArray();
        }
    }
    private sealed class VillageInvasion(NativePvfResources resources,long now,int seconds)
    {
        internal readonly Guid Id=Guid.NewGuid();
        internal readonly long Ends=now+seconds*1000L;
        internal ushort Uid;
        internal int Clears;
        internal readonly Dictionary<(int Village,int Area),InvasionArea> Areas=Load(resources);

        private static Dictionary<(int,int),InvasionArea> Load(NativePvfResources resources)
        {
            const string path="etc/villageattacked.etc";
            var t=resources.Archive.Tokens(path);
            int start=NativePvfSections.FindUnique(t,path,"[attacked map info]")+1;
            int end=NativePvfSections.FindUnique(t,path,"[/attacked map info]");
            if(end<=start || (end-start)%4!=0) throw new InvalidDataException(path);
            var result=new Dictionary<(int,int),InvasionArea>();
            for(int i=start;i<end;i+=4)
            {
                int village=t[i].ScanInt(path), area=t[i+1].ScanInt(path), limit=t[i+2].ScanInt(path), interval=t[i+3].ScanInt(path);
                if(limit is <1 or >255 || interval<1 || !resources.TownTravel.TryGetArea(village,area,out var town))
                    throw new InvalidDataException($"{path} 区域 {village}/{area} 的配置无效。");
                var file=town.ServerMap.Resource;var map=resources.Archive.Tokens(file);
                int a=NativePvfSections.FindUnique(map,file,"[attacked monster info]")+1;
                int b=NativePvfSections.FindUnique(map,file,"[/attacked monster info]");
                if(b<=a || (b-a)%7!=0) throw new InvalidDataException(file+" [attacked monster info]");
                var rules=new List<VillageMobRule>();
                for(int n=a;n<b;n+=7)
                {
                    int weight=map[n+4].ScanInt(file), dungeon=map[n+5].ScanInt(file), duration=map[n+6].ScanInt(file);
                    if(weight<0 || duration<=0 || !resources.Dungeons.Index.ContainsKey(dungeon)) throw new InvalidDataException(file+" 入侵怪物配置无效。");
                    rules.Add(new(checked((ushort)map[n].ScanInt(file)),checked((ushort)map[n+1].ScanInt(file)),
                        checked((ushort)map[n+2].ScanInt(file)),dungeon,duration,weight));
                }
                if(rules.Sum(r=>r.Weight)<=0) throw new InvalidDataException(file+" 入侵怪物权重无效。");
                result.Add((village,area),new(limit,interval,rules));
            }
            return result;
        }
    }
    private readonly Dictionary<(int,int),VillageInvasion> _invasions=[];
    private readonly Dictionary<(int,int),byte> _invasionResults=[];

    internal sealed partial class Selection
    {
        private (int,int) InvasionChannel=>(serverGroup,channelId);
        internal VillageFight? CurrentInvasionFight {get;private set;}
        internal long? InvasionDue
        {
            get {lock(owner._worldGate) return owner._invasions.TryGetValue(InvasionChannel,out var e)
                ? Math.Min(e.Ends,e.Areas.Values.Min(a=>a.Next)) : null;}
        }
        private void VillageList(Binding member)
        {
            if(!member.InDungeon && owner._invasions.TryGetValue(InvasionChannel,out var e) && e.Areas.TryGetValue((member.Village,member.Area),out var area))
                Notify(member,NotificationType.ENUM_NOTIPACKET_VILLAGE_MONSTER_LIST,area.List());
        }
        private void RefreshArea(int village,int zone,InvasionArea area)
        {
            byte[] list=area.List();
            foreach(var v in owner._inWorld.Values)
                if(v.Member.ServerGroup==serverGroup && v.Member.ChannelId==channelId && !v.Member.InDungeon && v.Member.Village==village && v.Member.Area==zone)
                    Notify(v.Member,NotificationType.ENUM_NOTIPACKET_VILLAGE_MONSTER_LIST,list);
        }
        private void InvasionResult(byte result,byte stage)
        {
            using var w=new PacketWriter();w.Byte(result);w.Byte(stage);w.I32(0);w.I32(0);
            owner.PublishChannel(InvasionChannel,NotificationType.ENUM_NOTIPACKET_VILLAGE_ATTACKED_COMBINE,w.ToArray());
        }
        private void StopInvasion(bool success)
        {
            if(success)
            {
                var participants=owner._inWorld.Values.Select(v=>v.Member).Where(b=>b.ServerGroup==serverGroup && b.ChannelId==channelId).ToArray();
                owner.DungeonStore.RefundInvasionFatigue(participants.Select(b=>b.CharacterId));
                foreach(var b in participants) b.Queue.TryWrite(new VillageFatigueChanged(b.SelectionId));
            }
            owner._invasions.Remove(InvasionChannel);
            byte outcome=success?(byte)0:(byte)1;
            owner._invasionResults[InvasionChannel]=outcome;
            owner.PublishChannel(InvasionChannel,NotificationType.ENUM_NOTIPACKET_END_VILLAGE_ATTACKED,[]);
            InvasionResult(outcome,0);
        }
        internal string GmVillageInvasion(NativeGmOperation op,int seconds,NativePvfResources resources)
        {
            lock(owner._worldGate)
            {
                if(op==NativeGmOperation.InvasionReset)
                {
                    if(!owner._invasionResults.Remove(InvasionChannel,out byte result)) return "No village invasion result to clear";
                    InvasionResult(result,2);
                    return "Village invasion result cleared";
                }
                if(op==NativeGmOperation.InvasionStart)
                {
                    if(owner._invasions.ContainsKey(InvasionChannel)) return "Village invasion already active";
                    long now=owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds();
                    var e=new VillageInvasion(resources,now,seconds);
                    owner._invasionResults.Remove(InvasionChannel);
                    owner._invasions.Add(InvasionChannel,e);
                    using var w=new PacketWriter();w.I32(0);w.I32(seconds);w.I32(0);w.I32(0);w.I32(0);
                    owner.PublishChannel(InvasionChannel,NotificationType.ENUM_NOTIPACKET_START_VILLAGE_ATTACKED,w.ToArray());
                    TickInvasion(now);
                    return "Village invasion started";
                }
                if(!owner._invasions.ContainsKey(InvasionChannel)) return "Village invasion is closed";
                StopInvasion(op==NativeGmOperation.InvasionSuccess);
                return "Village invasion ended";
            }
        }
        internal void TickInvasion(long now)
        {
            lock(owner._worldGate)
            {
                if(!owner._invasions.TryGetValue(InvasionChannel,out var e)) return;
                if(now>=e.Ends) {StopInvasion(e.Clears>0);return;}
                foreach(var (zone,area) in e.Areas)
                {
                    if(now<area.Next) continue;
                    int count=area.Mobs.Count;
                    area.Spawn(now,ref e.Uid);
                    if(count!=area.Mobs.Count) RefreshArea(zone.Village,zone.Area,area);
                }
            }
        }
        internal (VillageFight? Fight,byte Error) FightVillageMob(ushort uid,WorldState role)
        {
            lock(owner._worldGate)
            {
                long now=owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds();
                if(!owner._invasions.TryGetValue(InvasionChannel,out var e) || now>=e.Ends ||
                    !e.Areas.TryGetValue((role.Village,role.Area),out var zone) || !zone.Mobs.TryGetValue(uid,out var m)) return (null,21);
                if(m.Fighter.HasValue) return (null,19);
                if(Math.Abs(role.X-m.Rule.X)>300 || Math.Abs(role.Y-m.Rule.Y)>300) return (null,99);
                zone.Mobs[uid]=m with {Fighter=_binding!.SelectionId};
                RefreshArea(role.Village,role.Area,zone);
                CurrentInvasionFight=new(e.Id,uid,role.Village,role.Area,m.Rule,now+m.Rule.FightSeconds*1000L);
                return (CurrentInvasionFight,0);
            }
        }
        internal void FinishVillageFight(VillageFight fight,bool cleared)
        {
            lock(owner._worldGate)
            {
                CurrentInvasionFight=null;
                if(!owner._invasions.TryGetValue(InvasionChannel,out var e) || e.Id!=fight.Round) return;
                var area=e.Areas[(fight.Village,fight.Area)];
                if(!area.Mobs.TryGetValue(fight.Uid,out var mob) || mob.Fighter!=_binding?.SelectionId) return;
                if(cleared) {area.Mobs.Remove(fight.Uid);e.Clears++;}
                else area.Mobs[fight.Uid]=mob with {Fighter=null};
                RefreshArea(fight.Village,fight.Area,area);
            }
        }
    }
}
