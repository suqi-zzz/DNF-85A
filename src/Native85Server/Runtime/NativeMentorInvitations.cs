using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed partial class NativeWorldSessions
{
    private sealed record MentorInvitation(Guid Sender, long Minute);
    private readonly Dictionary<Guid, MentorInvitation> _mentorRequests = [];
    private long MentorMinute => (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeSeconds() / 60;

    private void ForgetMentorRequests(Guid selection)
    {
        foreach (var pair in _mentorRequests.Where(p => p.Key == selection || p.Value.Sender == selection).ToArray())
            _mentorRequests.Remove(pair.Key);
    }

    internal sealed partial class Selection
    {
        internal byte RequestMentor(byte[] name, NativeMemberRules rules)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._inWorld.TryGetValue(_binding.SelectionId, out var me)) return 49;
                var target = owner._inWorld.Values.FirstOrDefault(v => v.Member.ServerGroup == serverGroup &&
                    v.Character.Character.Name.AsSpan().SequenceEqual(name));
                if (target == null) return 49;
                if (owner.IsPartyInviteBlocked(me,target)) return 54;
                if (owner.DungeonStore.GameMasterLevel(target.Account.Id).HasValue) return 90;
                long minute = owner.MentorMinute;
                if (owner._mentorRequests.TryGetValue(target.Member.SelectionId,out var waiting) && waiting.Minute == minute ||
                    owner._mentorRequests.TryGetValue(_binding.SelectionId,out var reverse) && reverse.Minute == minute && reverse.Sender == target.Member.SelectionId)
                    return 41;
                byte error = owner.DungeonStore.CheckMemberRelation(me.Character.Character,target.Character.Character,rules,false);
                if (error != 0) return error;
                if (target.SoloPlay || target.RejectMentor)
                {
                    using var denied = new PacketWriter();
                    denied.Dstr(name); denied.I32(target.SoloPlay ? 1 : 0); denied.I32(6);
                    Notify(_binding, NotificationType.ENUM_NOTIPACKET_SOLOPLAY_REJECT_MSG, denied.ToArray());
                    return 0;
                }
                owner._mentorRequests[target.Member.SelectionId] = new(_binding.SelectionId,minute);
                using var w = new PacketWriter(); w.U16(me.Character.Character.Level); w.Dstr(me.Character.Character.Name);
                Notify(target.Member, NotificationType.ENUM_NOTIPACKET_REQUEST_MEMBER_ENTER_TO_RESPONSER,w.ToArray());
                return 0;
            }
        }

        internal (CommandType Type, byte[] Body)? AnswerMentor(byte decision, NativeMemberRules rules)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._inWorld.TryGetValue(_binding.SelectionId,out var me) ||
                    !owner._mentorRequests.TryGetValue(_binding.SelectionId,out var pending) ||
                    !owner._inWorld.TryGetValue(pending.Sender,out var sender)) return null;
                var from = sender.Character.Character;
                var to = me.Character.Character;
                using var reply = new PacketWriter();
                if (pending.Minute != owner.MentorMinute)
                {
                    owner._mentorRequests.Remove(_binding.SelectionId);
                    reply.Byte(0); reply.Byte(47); reply.Dstr(from.Name);
                    return (CommandType.ENUM_CMDPACKET_REQUEST_MEMBER_ENTER, reply.ToArray());
                }
                if (decision == 2)
                {
                    owner._mentorRequests.Remove(_binding.SelectionId);
                    reply.Byte(2); reply.Byte(0); reply.Byte(0); reply.Dstr(to.Name);
                    Notify(sender.Member,NotificationType.ENUM_NOTIPACKET_MEMBER_ENTER_OK,reply.ToArray());
                    return null;
                }
                if (decision != 1) return null;
                byte error = owner.DungeonStore.CheckMemberRelation(from,to,rules,true);
                owner._mentorRequests.Remove(_binding.SelectionId);
                if (error != 0)
                {
                    reply.Byte(0); reply.Byte(error); reply.Dstr(from.Name);
                    return (CommandType.ENUM_CMDPACKET_REQUEST_MEMBER_ENTER, reply.ToArray());
                }
                bool fromIsLower = from.Level < to.Level;
                using var ok = new PacketWriter();
                ok.Byte(1); ok.Byte(fromIsLower ? (byte)1 : (byte)2); ok.Byte(to.Level); ok.Dstr(to.Name);
                Notify(sender.Member,NotificationType.ENUM_NOTIPACKET_MEMBER_ENTER_OK,ok.ToArray());
                reply.Byte(1); reply.Byte(fromIsLower ? (byte)2 : (byte)1); reply.Byte(from.Level); reply.Dstr(from.Name);
                return (CommandType.ENUM_CMDPACKET_MEMBER_ENTER_REPLY,reply.ToArray());
            }
        }

        internal byte[]? ListMentors(NativeMemberRules rules)
        {
            lock (owner._worldGate)
            {
                if (_binding == null) return null;
                var channels = owner._inWorld.Values.Where(v => v.Member.ServerGroup == serverGroup)
                    .ToDictionary(v => v.Member.CharacterId, v => checked((byte)v.Member.ChannelId));
                return owner.DungeonStore.MemberList(_binding.CharacterId,channels,rules);
            }
        }

        internal byte[]? LeaveMentor(byte[] name)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._inWorld.TryGetValue(_binding.SelectionId,out var me)) return null;
                var result = owner.DungeonStore.LeaveMemberRelation(_binding.CharacterId,name);
                var peer = owner._inWorld.Values.FirstOrDefault(v => v.Member.CharacterId == result.Other && v.Member.ServerGroup == serverGroup);
                if (peer != null)
                {
                    using var notice = new PacketWriter(); notice.Dstr(me.Character.Character.Name);
                    Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_MEMBER_SECEDE,notice.ToArray());
                }
                using var w = new PacketWriter(); w.Byte((byte)(result.Other != 0 ? 1 : 0));
                w.Dstr(name); w.Byte(result.Other != 0 ? (byte)1 : result.Reason);
                return w.ToArray();
            }
        }
    }
}
