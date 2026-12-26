using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record PcRoomActivated(Guid Selection):NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private sealed record WarParticipant(byte Side,bool Joined,bool Powered,int Streak);
    private sealed record PowerWar(DateTimeOffset Started)
    {
        internal Dictionary<Guid,WarParticipant> Players {get;}=[];
    }
    private readonly Dictionary<int,PowerWar> _powerWars=[];
    private readonly HashSet<int> _pcRoomRealms=[];
    private readonly HashSet<Guid> _pcRoomSessions=[];

    private CharacterDisplayRules WarDisplay(Binding binding,CharacterDisplayRules display)
    {
        lock(_worldGate)
        {
            display=display with {PcRoom=_pcRoomSessions.Contains(binding.SelectionId) ||
                _inWorld.TryGetValue(binding.SelectionId,out var v) && v.Character.Character.PcRoomUntil>DungeonTime.GetUtcNow().ToUnixTimeSeconds()};
            if(_powerWars.TryGetValue(binding.ServerGroup,out var war) && war.Players.TryGetValue(binding.SelectionId,out var player))
                return display with {PowerSide=player.Side,JoinedPowerWar=player.Joined};
            return display with {PowerSide=0,JoinedPowerWar=false};
        }
    }

    internal sealed partial class Selection
    {
        internal bool RealmPcRoom
        {
            get { lock(owner._worldGate) return owner._pcRoomRealms.Contains(serverGroup) ||
                _binding is { } current && owner._pcRoomSessions.Contains(current.SelectionId); }
        }
        internal bool PcRoomActive(LocalCharacter role)=>RealmPcRoom || role.PcRoomUntil>owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds();

        internal void GmRealmPcRoom(bool on,NativePvfResources resources)
        {
            lock(owner._worldGate)
            {
                if(!on) {owner._pcRoomRealms.Remove(serverGroup);return;}
                owner._pcRoomRealms.Add(serverGroup);
                foreach(var view in owner._inWorld.Values.Where(v=>v.Member.ServerGroup==serverGroup))
                {
                    if(!owner._pcRoomSessions.Add(view.Member.SelectionId)) continue;
                    var ch=resources.Channels.Single(c=>c.ServerGroup==serverGroup && c.ChannelId==view.Member.ChannelId);
                    var display=owner.WarDisplay(view.Member,resources.PvpChannels.CharacterDisplay(ch) with {Disguise=view.Disguise});
                    var body=WorldPackets.Minimum(view.Character,view.Member.WorldUid,ch,view.Account,view.Visibility,display);
                    if((view.Visibility&NativeGameOptionPackets.CharacterBaseVisible)!=0) owner.PublishChannel((serverGroup,ch.ChannelId),NotificationType.ENUM_NOTIPACKET_USERINFO,body);
                    else Notify(view.Member,NotificationType.ENUM_NOTIPACKET_USERINFO,body);
                    view.Member.Queue.TryWrite(new PcRoomActivated(view.Member.SelectionId));
                }
            }
        }
        internal CharacterDisplayRules ApplyWarDisplay(CharacterDisplayRules display) =>
            _binding is { } binding ? owner.WarDisplay(binding,display) : display;

        internal string GmPowerWar(NativeGmOperation op,int value,NativePvfResources resources)
        {
            lock(owner._worldGate)
            {
                var binding=_binding!;
                void RealmNotice(NotificationType type,byte[] body)
                {
                    foreach(var view in owner._inWorld.Values.Where(v=>v.Member.ServerGroup==serverGroup))
                        Notify(view.Member,type,body);
                }
                void Appearance(Binding member)
                {
                    var view=owner._inWorld[member.SelectionId];
                    var channel=resources.Channels.Single(c=>c.ServerGroup==serverGroup && c.ChannelId==member.ChannelId);
                    var display=owner.WarDisplay(member,resources.PvpChannels.CharacterDisplay(channel) with {Disguise=view.Disguise});
                    var body=WorldPackets.Minimum(view.Character,member.WorldUid,channel,view.Account,view.Visibility,display);
                    if((view.Visibility & NativeGameOptionPackets.CharacterBaseVisible)!=0)
                        owner.PublishChannel((serverGroup,member.ChannelId),NotificationType.ENUM_NOTIPACKET_USERINFO,body);
                    else Notify(member,NotificationType.ENUM_NOTIPACKET_USERINFO,body);
                }
                void ParticipantNotice(NotificationType type,byte[] body)
                {
                    Notify(binding,type,body);
                    foreach(var view in owner._inWorld.Values.Where(v=>v.Member.ServerGroup==serverGroup &&
                        v.Member.Village==7 && v.Member.SelectionId!=binding.SelectionId))
                        Notify(view.Member,type,body);
                }
                owner._powerWars.TryGetValue(serverGroup,out var war);
                if(op==NativeGmOperation.WarStart)
                {
                    if(war!=null) return "Power war already active";
                    var started=owner.DungeonTime.GetUtcNow().ToOffset(TimeSpan.FromHours(8));
                    owner._powerWars.Add(serverGroup,new(started));
                    RealmNotice(NotificationType.ENUM_NOTIPACKET_POWER_WAR_START_TIME,
                        [(byte)started.Hour,(byte)started.Minute,(byte)started.Second,(byte)started.Day]);
                    return "Power war started";
                }
                if(war==null) return "Power war is closed";
                if(op==NativeGmOperation.WarEnd)
                {
                    using var off=new PacketWriter();off.Byte(0);
                    var powered=war.Players.Where(p=>p.Value.Powered).Select(p=>owner._inWorld[p.Key].Member.WorldUid).ToArray();
                    off.U16(checked((ushort)powered.Length));
                    foreach(var uid in powered) off.U16(uid);
                    if(powered.Length!=0) RealmNotice(NotificationType.ENUM_NOTIPACKET_POWER_UP,off.ToArray());
                    owner._powerWars.Remove(serverGroup);
                    // GM changes the streak, not the two assault score totals. A round without scored assaults ends tied.
                    using var end=new PacketWriter(); end.Byte(0);end.I32(0);end.I32(0);
                    RealmNotice(NotificationType.ENUM_NOTIPACKET_POWER_WAR_END_TIME,end.ToArray());
                    foreach(var id in war.Players.Keys) Appearance(owner._inWorld[id].Member);
                    return "Power war ended";
                }
                war.Players.TryGetValue(binding.SelectionId,out var player);
                if(op is NativeGmOperation.JoinSideA or NativeGmOperation.JoinSideB)
                {
                    byte side=op==NativeGmOperation.JoinSideA?(byte)1:(byte)2;
                    if(player?.Side==side && player.Joined) return "Already joined side "+side;
                    if(player?.Powered==true)
                    {
                        using var clear=new PacketWriter();clear.Byte(0);clear.U16(1);clear.U16(worldUid);
                        ParticipantNotice(NotificationType.ENUM_NOTIPACKET_POWER_UP,clear.ToArray());
                    }
                    war.Players[binding.SelectionId]=new(side,true,false,0);
                    Appearance(binding);
                    return "Joined power war side "+side;
                }
                if(player is not {Joined:true}) return "Join a power war side first";
                if(op==NativeGmOperation.PowerUp)
                {
                    war.Players[binding.SelectionId]=player with {Powered=value==1};
                    using var buff=new PacketWriter(); buff.Byte((byte)value);buff.U16(1);buff.U16(worldUid);
                    ParticipantNotice(NotificationType.ENUM_NOTIPACKET_POWER_UP,buff.ToArray());
                    return value==1 ? "Power up enabled" : "Power up disabled";
                }
                war.Players[binding.SelectionId]=player with {Streak=value};
                const string path="etc/power.etc";
                var tokens=resources.Archive.Tokens(path);
                int threshold=tokens[NativePvfSections.FindUnique(tokens,path,"[straight victories]")+1].ScanInt(path);
                if(value>=threshold)
                {
                    using var record=new PacketWriter(); record.Byte(1);record.Dstr(owner._inWorld[binding.SelectionId].Character.Character.Name);
                    record.I32(value);record.Byte(player.Side);
                    ParticipantNotice(NotificationType.ENUM_NOTIPACKET_POWER_WAR_STRAIGHT_VICTORIES,record.ToArray());
                }
                return $"Power war streak: {value}";
            }
        }
    }
}
