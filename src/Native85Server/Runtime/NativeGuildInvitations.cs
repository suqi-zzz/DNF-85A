using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record GuildMembershipChanged(Guid Selection) : NativeDungeonPublication;
internal sealed record GuildInfoChanged(Guid Selection, int Guild) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private sealed record GuildInvitation(Guid FromSelection, int Inviter, int Guild);
    private readonly Dictionary<Guid, GuildInvitation> _guildInvitations = [];

    private void ReleaseGuildInvitations(Guid selection)
    {
        _guildInvitations.Remove(selection);
        foreach (var key in _guildInvitations.Where(p => p.Value.FromSelection == selection).Select(p => p.Key).ToArray())
            _guildInvitations.Remove(key);
    }

    internal sealed partial class Selection
    {
        internal void PublishGuildInfo(int guild)
        {
            lock (owner._worldGate)
                foreach (var peer in owner._inWorld.Values.Where(p=>p.Member.ServerGroup==serverGroup && p.Character.State.GuildId==guild))
                    peer.Member.Queue.TryWrite(new GuildInfoChanged(peer.Member.SelectionId,guild));
        }
        internal void PublishFeaturedMember(int guild,byte[] body)
        {
            lock(owner._worldGate)
                foreach(var peer in owner._inWorld.Values.Where(p=>p.Member.ServerGroup==serverGroup && p.Character.State.GuildId==guild))
                    Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_TODAY_GUILD_MEMBER,body);
        }
        internal void PublishGuildMessage(int guild,byte[] body)
        {
            lock(owner._worldGate)
                foreach(var peer in owner._inWorld.Values.Where(p=>p.Member.ServerGroup==serverGroup && p.Character.State.GuildId==guild))
                    Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_GUILD_MESSAGE_TO_GUILD_MEMBER,body);
        }
        internal void NotifyGuildApplication(int guild,IReadOnlySet<int> officers,byte[] applicant)
        {
            using var text=new PacketWriter();text.U32(0);
            text.Dstr([..applicant,.." 申请加入公会，请在公会申请列表中审核。"u8]);
            var body=text.ToArray();
            lock(owner._worldGate)
                foreach(var peer in owner._inWorld.Values)
                    if(peer.Member.ServerGroup==serverGroup && peer.Character.State.GuildId==guild &&
                        officers.Contains(peer.Member.CharacterId))
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_MESSAGE,body);
        }
        internal void PublishGuildAttendance(GuildAttendanceInfo attendance)
        {
            using var w=new PacketWriter(); w.I32(attendance.CurrentTarget); w.I32(attendance.CurrentExperience);
            var body=w.ToArray();
            lock(owner._worldGate)
                foreach(var peer in owner._inWorld.Values)
                    if (peer.Member.ServerGroup==serverGroup && (peer.Character.State.GuildId==attendance.Guild ||
                        peer.Member.SelectionId==_binding?.SelectionId))
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_ACHIEVE_GUILD_ATTENDANCE,body);
        }
        internal void PublishGuildRole(GuildRoleChange change,byte grade,bool delegated)
        {
            using var name = new PacketWriter(); name.Dstr(change.TargetName!);
            byte[] newMaster = name.ToArray();
            lock (owner._worldGate)
            {
                foreach (var peer in owner._inWorld.Values.Where(p => p.Character.State.GuildId==change.Guild))
                {
                    if (delegated)
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_GUILD_MASTER_DELEGATE,newMaster);
                    bool target = peer.Member.CharacterId==change.Target;
                    if (target && delegated) Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_HAS_BEEN_GUILD_MASTER,[]);
                    if (target || delegated && peer.Member.SelectionId==_binding?.SelectionId)
                    {
                        byte current = target ? grade : (byte)3;
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_CHANGE_GUILD_MEMBER_GRADE,[current]);
                        Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_GUILD_MEMBER_INFO,[current]);
                    }
                }
            }
        }

        internal void PublishGuildDeparture(GuildDeparture departure)
        {
            var role = departure.Departed!.Character;
            lock (owner._worldGate)
            {
                foreach (var peer in owner._inWorld.Values)
                {
                    if (peer.Character.State.GuildId != departure.Guild || peer.Member.CharacterId==role.Id) continue;
                    Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_GUILD_SECEDE,departure.Notice!);
                }
                if (owner._accounts.TryGetValue(role.AccountId,out var leaving) && leaving.CharacterId==role.Id)
                {
                    Notify(leaving,NotificationType.ENUM_NOTIPACKET_GUILD_SECEDE_TO_USER,[]);
                    leaving.Queue.TryWrite(new GuildMembershipChanged(leaving.SelectionId));
                }
            }
        }

        internal void NotifyGuildAdmission(LocalCharacter role)
        {
            if (owner._accounts.TryGetValue(role.AccountId,out var peer) && peer.CharacterId == role.Id)
                peer.Queue.TryWrite(new GuildMembershipChanged(peer.SelectionId));
        }

        internal byte InviteToGuild(byte[] targetName)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._inWorld.TryGetValue(_binding.SelectionId,out var me)) return 3;
                int guild = me.Character.State.GuildId;
                if (guild == 0) return 34;
                if (!owner.DungeonStore.CanInviteGuildMember(me.Character.Character.Id,guild)) return 36;
                var other = owner._inWorld.Values.FirstOrDefault(v => v.Member.ServerGroup == serverGroup
                    && v.Character.Character.Name.AsSpan().SequenceEqual(targetName));
                if (other == null) return 3;
                if (owner.IsPartyInviteBlocked(me,other) || owner.IsPartyInviteBlocked(other,me)) return 77;
                if (other.Character.State.GuildId != 0) return 39;
                if (other.SoloPlay || other.RejectGuild)
                {
                    using var denied = new PacketWriter();
                    denied.Dstr(other.Character.Character.Name); denied.I32(other.SoloPlay ? 1 : 0); denied.I32(4);
                    Notify(_binding,NotificationType.ENUM_NOTIPACKET_SOLOPLAY_REJECT_MSG,denied.ToArray());
                    return 0;
                }
                owner._guildInvitations[other.Member.SelectionId] = new(_binding.SelectionId,me.Character.Character.Id,guild);
                using var w = new PacketWriter();
                w.Dstr(me.Character.State.GuildName); w.Dstr(me.Character.Character.Name);
                Notify(other.Member,NotificationType.ENUM_NOTIPACKET_CALL_GUILD_INVITE_TO_INVITED,w.ToArray());
                return 0;
            }
        }

        internal (byte Error, LoadedCharacter? Owner) ReplyToGuild(byte decision, NativePvfResources resources)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._guildInvitations.TryGetValue(_binding.SelectionId,out var invitation)
                    || !owner._inWorld.TryGetValue(invitation.FromSelection,out var inviter)) return (103,null);
                var me = owner._inWorld[_binding.SelectionId];
                (byte Error, LoadedCharacter? Owner) joined = default;
                if (decision == 1)
                {
                    joined = owner.DungeonStore.AcceptGuildInvite(me.Character.Character,invitation.Guild,invitation.Inviter,resources);
                    if (joined.Owner != null) owner._inWorld[_binding.SelectionId] = me with { Character = joined.Owner };
                }
                owner._guildInvitations.Remove(_binding.SelectionId);
                using var w = new PacketWriter(); w.Byte(joined.Error == 0 ? decision : joined.Error);
                if (joined.Error == 0 && decision <= 1) w.Dstr(me.Character.Character.Name);
                Notify(inviter.Member,NotificationType.ENUM_NOTIPACKET_REPLY_GUILD_INVITE_TO_CALLER,w.ToArray());
                return joined;
            }
        }
    }
}
