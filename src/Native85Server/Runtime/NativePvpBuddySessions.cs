using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record PvpBuddyReply(Guid Selection,CommandType Command,byte[] Body) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private readonly HashSet<(Guid From,Guid To)> _buddyRequests=[];

    private static byte[] BuddyName(int group,byte[] name,bool success=false)
    {
        using var w=new PacketWriter();
        if(success) w.Byte(1);
        w.Byte(checked((byte)group)); w.Dstr(name);
        return w.ToArray();
    }

    private void PublishPvpBuddyList(WorldView subject)
    {
        var rows=DungeonStore.PvpBuddies(subject.Member.CharacterId);
        using var w=new PacketWriter();
        w.I32(rows.Count);
        foreach(var row in rows)
        {
            var online=_inWorld.Values.FirstOrDefault(v => v.IntegratedPvp && v.Member.CharacterId==row.CharacterId);
            w.Byte(checked((byte)subject.Member.ServerGroup));
            w.Byte(online==null ? byte.MaxValue : checked((byte)online.Member.ChannelId));
            w.Byte(online==null ? (byte)0 : (byte)1);
            w.I32(row.CharacterId);
            w.Bytes(row.Name); w.Zeros(30-row.Name.Length);
            w.Byte(row.Level); w.Byte(row.Job); w.Byte(row.GrowType); w.Byte(row.Sex);
        }
        Notify(subject.Member,NotificationType.ENUM_NOTIPACKET_PVP_BUDDY_CONN_LIST,w.ToArray());
    }

    private void PublishPvpBuddyPresence(WorldView subject,bool online)
    {
        if(!subject.IntegratedPvp || store==null) return;
        var member=subject.Member;
        using var w=new PacketWriter();
        if(online) w.Byte(checked((byte)member.ChannelId));
        w.Byte(checked((byte)member.ServerGroup)); w.Dstr(subject.Character.Character.Name);
        byte[] notice=w.ToArray();
        foreach(var row in store.PvpBuddies(member.CharacterId))
        {
            var peer=_inWorld.Values.FirstOrDefault(v=>v.IntegratedPvp && v.Member.CharacterId==row.CharacterId);
            if(peer!=null) Notify(peer.Member,online ? NotificationType.ENUM_NOTIPACKET_PVP_BUDDY_IN :
                NotificationType.ENUM_NOTIPACKET_PVP_BUDDY_OUT,notice);
        }
        if(online) PublishPvpBuddyList(subject);
        else _buddyRequests.RemoveWhere(pair=>pair.From==member.SelectionId || pair.To==member.SelectionId);
    }

    internal sealed partial class Selection
    {
        internal byte[]? PvpBuddyCommand(CommandType command,byte realm,byte[] name)
        {
            lock(owner._worldGate)
            {
                if(_binding==null || !owner._inWorld.TryGetValue(_binding.SelectionId,out var self) || !self.IntegratedPvp)
                    return null;
                if(command==CommandType.ENUM_CMDPACKET_PVP_BUDDY_CONN_LIST) { owner.PublishPvpBuddyList(self); return null; }
                if(realm!=self.Member.ServerGroup) return [0,3];
                var known=owner.DungeonStore.PvpBuddies(self.Member.CharacterId);
                var existing=known.FirstOrDefault(row=>row.Name.AsSpan().SequenceEqual(name));
                if(command==CommandType.ENUM_CMDPACKET_REMOVE_PVP_BUDDY)
                {
                    if(existing==null) return [0,3];
                    byte result=owner.DungeonStore.ChangePvpBuddy(self.Member.CharacterId,existing.CharacterId,false);
                    return result==0 ? BuddyName(realm,name,true) : [0,result];
                }
                if(existing!=null) return [0,18];
                var peer=owner._inWorld.Values.FirstOrDefault(v=>v.IntegratedPvp && v.Member.ServerGroup==realm &&
                    v.Character.Character.Name.AsSpan().SequenceEqual(name));
                if(peer==null || peer.Member.SelectionId==self.Member.SelectionId) return [0,3];
                if(command==CommandType.ENUM_CMDPACKET_REQUEST_ADD_PVP_BUDDY)
                {
                    if(known.Count>=32) return [0,4];
                    if(owner.DungeonStore.PvpBuddies(peer.Member.CharacterId).Count>=32) return [0,21];
                    if(owner._buddyRequests.Add((self.Member.SelectionId,peer.Member.SelectionId)))
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_REQUEST_ADD_PVP_BUDDY,BuddyName(realm,self.Character.Character.Name));
                    return null;
                }
                var pending=(peer.Member.SelectionId,self.Member.SelectionId);
                if(!owner._buddyRequests.Contains(pending)) return [0,3];
                byte error=owner.DungeonStore.ChangePvpBuddy(self.Member.CharacterId,peer.Member.CharacterId,true);
                owner._buddyRequests.Remove(pending);
                if(error is 0 or 4 or 21) peer.Member.Queue.TryWrite(new PvpBuddyReply(peer.Member.SelectionId,
                    CommandType.ENUM_CMDPACKET_REQUEST_ADD_PVP_BUDDY,error==0 ? BuddyName(realm,self.Character.Character.Name,true) :
                    [0,error==4 ? (byte)21 : (byte)4]));
                return error==0 ? BuddyName(realm,name,true) : [0,error];
            }
        }
    }
}
