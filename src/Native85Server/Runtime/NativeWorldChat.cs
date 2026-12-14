using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeChatMessage(byte Type, ushort Target, byte[] Text)
{
    internal byte[] Links { get; private init; } = [];
    internal byte[] TargetName { get; private init; } = [];
    internal bool HasLinks => Links.Length > 0;

    internal void WriteText(PacketWriter writer)
    {
        writer.Dstr(Text);
        if (!HasLinks) return;
        writer.Byte(checked((byte)(Links.Length / 104)));
        writer.Bytes(Links);
    }

    internal static NativeChatMessage Read(byte[] body) => Read(body,false);
    internal static NativeChatMessage ReadHyperlink(byte[] body) => Read(body,true);

    private static NativeChatMessage Read(byte[] body,bool hyperlink)
    {
        var reader = new PacketReader(body);
        byte type = reader.Byte();
        ushort target = reader.U16();
        reader.U32(); // item position in consumable and inter-channel modes
        byte[] text = reader.Dstr(255);
        byte[] name = [], links = [];
        if (hyperlink ? type is 1 or 38 : type is 1 or 33 or 7 or 36 or 37 or 38)
        {
            name = reader.Dstr(29);
            reader.Byte();
        }
        if (hyperlink)
        {
            byte count = reader.Byte();
            if (count is 0 or > 3) throw new InvalidDataException("物品链接数量无效。");
            links = reader.Bytes(104 * count);
        }
        reader.EndWithCipherTail();
        return new(type, target, text) { Links=links, TargetName=name };
    }
}

internal sealed partial class NativeWorldSessions
{
    private sealed class TownChatHistory
    {
        private byte[] _previous = [], _older = [];
        private int _count;
        internal NativeChatMessage? Last { get; private set; }
        internal Guid? Recipient { get; private set; }
        internal Recruitment? Party { get; private set; }
        internal int Guild { get; private set; }

        internal void Remember(NativeChatMessage message,Guid? recipient=null,Recruitment? party=null,int guild=0)
        {
            Last=message;
            Recipient=recipient;
            Party=party;
            Guild=guild;
        }

        internal bool CanPublish(NativeTownChatRules rules, byte level, byte[] message)
        {
            bool duplicate = message.AsSpan().SequenceEqual(_previous) || message.AsSpan().SequenceEqual(_older);
            _older = _previous;
            _previous = message;
            _count += rules.Increment(level) * (duplicate ? rules.DuplicateMultiplier : 1);
            if (_count <= rules.Maximum) return true;
            _count = 0;
            return false;
        }
    }

    private void RouteText(WorldView sender, NativeChatMessage message, NativePvfResources settings, TownChatHistory history)
    {
        var source = sender.Member;
        if (message.Text.Length == 0 || message.Text.Contains((byte)0)) return;
        bool repeat=!message.HasLinks && message.Text.AsSpan().SequenceEqual("/re"u8);
        if(repeat)
        {
            if(history.Last is not { } previous) return;
            message=previous with {Text=previous.Text.ToArray()};
        }
        var original=message with {Text=message.Text.ToArray()};
        settings.ChatEmoticons.RewriteMessage(message.Text, sender.Character.Character.Level);
        store!.FilterChat(message.Text);
        using var w = new PacketWriter();
        var localNotice = message.HasLinks ? NotificationType.ENUM_NOTIPACKET_MESSAGE_HYPER_LINK : NotificationType.ENUM_NOTIPACKET_MESSAGE;
        var namedNotice = message.HasLinks ? NotificationType.ENUM_NOTIPACKET_MESSAGE_OTHER_CHANNEL_HYPER_LINK :
            NotificationType.ENUM_NOTIPACKET_MESSAGE_OTHER_CHANNEL;
        w.Byte(message.Type);
        if (message.Type == 6)
        {
            int guild = sender.Character.State.GuildId;
            if (guild == 0 || repeat && guild!=history.Guild) return;
            history.Remember(original,guild:guild);
            w.Byte(0); w.Dstr(sender.Character.Character.Name); w.Byte(0); message.WriteText(w);
            var guildText = w.ToArray();
            foreach (var member in _inWorld.Values)
                if (member.Member.ServerGroup == source.ServerGroup && member.Character.State.GuildId == guild)
                    Notify(member.Member, namedNotice, guildText);
            return;
        }
        if (message.Type is 1 or 33)
        {
            var target = _inWorld.Values.FirstOrDefault(p => p.Member.WorldUid == message.Target
                && p.Member.ServerGroup == source.ServerGroup && p.Member.ChannelId == source.ChannelId);
            if (target == null && message.HasLinks && message.TargetName.Length != 0)
                target = _inWorld.Values.FirstOrDefault(p => p.Member.ServerGroup == source.ServerGroup &&
                    p.Character.Character.Name.AsSpan().SequenceEqual(message.TargetName));
            if (target == null || repeat && target.Member.SelectionId!=history.Recipient) return;
            byte result = IsPartyInviteBlocked(target, sender) || IsPartyInviteBlocked(sender, target) ? (byte)77
                : !message.HasLinks && store.GameMasterLevel(target.Account.Id).HasValue ? (byte)90 : (byte)0;
            w.Byte(result);
            w.Dstr((result == 0 ? sender : target).Character.Character.Name);
            w.Byte(0);
            message.WriteText(w);
            Notify(result == 0 ? target.Member : source, namedNotice, w.ToArray());
            if(result==0) history.Remember(original,recipient:target.Member.SelectionId);
            return;
        }
        w.U16(source.WorldUid);
        w.Byte(checked((byte)source.ServerGroup));
        message.WriteText(w);
        if (message.Type == 2 && _partyBySelection.TryGetValue(source.SelectionId, out var party))
        {
            if(repeat && party!=history.Party) return;
            SendParty(party, localNotice, w.ToArray());
            history.Remember(original,party:party);
        }
        if ((message.Type == 3 || message.HasLinks && message.Type == 39) && !source.InDungeon && settings.Towns.Towns.TryGetValue(source.Village, out var town))
        {
            if (source.Area != town.GateArea && source.Village != 8 &&
                !history.CanPublish(settings.TownChat, sender.Character.Character.Level, message.Text))
            {
                log?.Invoke($"TOWN_CHAT limit reached character={source.CharacterId}");
                return;
            }
            history.Remember(original);
            var body = w.ToArray();
            foreach (var peer in _inWorld.Values.Select(v => v.Member))
                if (!peer.InDungeon && peer.ServerGroup == source.ServerGroup && peer.ChannelId == source.ChannelId
                    && peer.Village == source.Village && peer.Area == source.Area)
                    Notify(peer, localNotice, body);
        }
    }

    internal sealed partial class Selection
    {
        private TownChatHistory _townChat = new();

        internal void SendText(NativeChatMessage message, NativePvfResources settings)
        {
            if (message.Type is not (1 or 2 or 3 or 6 or 33) && !(message.HasLinks && message.Type == 39)) return;
            lock (owner._worldGate)
                if (_binding != null && owner._inWorld.TryGetValue(_binding.SelectionId, out var sender))
                    owner.RouteText(sender, message, settings, _townChat);
        }
    }
}
