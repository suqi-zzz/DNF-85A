using System.Globalization;
using System.Security.Cryptography;
using Native85Server.Data;

namespace Native85Server.Protocol;

internal static class LobbyPackets
{
    internal static (uint From, uint To) ReadRosterMove(byte[] body)
    {
        var reader = new PacketReader(body);
        var move = (reader.U32(), reader.U32());
        reader.EndWithCipherTail();
        return move;
    }
    internal static (byte Slot, byte[] Name) ReadDelete(byte[] body)
    {
        // DisPatcher_DeleteCharac::read: u8 list index + u32 byte length + name.
        var reader = new PacketReader(body);
        byte slot = reader.Byte(); byte[] name = reader.Dstr(18);
        reader.EndWithCipherTail();
        if (slot > 127 || name.Length == 0 || name.Contains((byte)0))
            throw new InvalidDataException("删除角色索引或名称无效。");
        return (slot, name);
    }
    internal static byte[] DeleteResult(byte error) => error == 0 ? [1, 0] : [0, error];
    // CMD4 success is the Inter_LoadEtc::SendResult body, not the generic
    // one-byte SendCmdOkPacket form.  The native loader emits it only after
    // character, inventory and ETC signals have completed.  The 140828
    // client reader sub_55E2F0 consumes a 170-byte base plus contract and tutorial entries.
    internal static byte[] SelectResult(LoadedCharacter loaded, long accountCreatedUtc, ushort uid, int cera, IReadOnlyList<NativePremiumTime>? contracts = null)
    {
        var state = loaded.State;
        using var writer = new PacketWriter();
        writer.Byte(1); // successful select
        // Inter_LoadEtc writes the low four bytes. Native registration_time_ is uint32_t.
        writer.U32(CreationTimeField(accountCreatedUtc, "账号注册时间"));
        writer.U32(CreationTimeField(state.CreatedUtc, "角色创建时间"));
        writer.U16(uid);
        writer.U16(state.Fatigue); // total consumed fatigue, distinct from the maximum
        writer.U16(state.MaximumFatigue); // total maximum fatigue
        writer.U16(state.UsedFatigue);
        writer.Byte(checked((byte)(contracts?.Count ?? 0)));
        if (contracts != null)
            foreach (var contract in contracts)
            {
                writer.Byte(contract.Type);
                writer.I32(contract.Seconds);
            }
        writer.I32(cera);
        for (int index = 0; index < 20; index++)
        {
            var quest = state.ActiveQuests.SingleOrDefault(quest => quest.Slot == index);
            writer.U16(quest == null ? ushort.MaxValue : checked((ushort)quest.QuestId));
            writer.I32(quest?.Trigger ?? 0);
        }
        if (state.QuestNotify.Length != 10)
            throw new InvalidDataException("World quest-notify state must contain ten native IDs.");
        for (int index = 0; index < 5; index++) writer.U32(state.QuestNotify[index]);
        writer.Byte(checked((byte)state.Village));
        writer.Byte(0); // tutorial skipable
        var tutorialFlags = new List<byte>();
        // Inter_LoadEtc iterates global IDs 0..127. Its misleadingly named
        // getCurCharacEscaladeTutorialFlag(index) reads tutorial_flag for
        // IDs 0..31 and the separate bitmap for IDs 32..127. The wire carries
        // the global ID, never the relative bitmap bit. Sending 36 as 4 makes
        // client sub_137AD50 treat the progress as an obsolete tutorial and
        // emit CMD143(77), which marks every tutorial complete.
        for (int flag = 0; flag <= 127; flag++)
        {
            bool completed = flag < 32
                ? (state.TutorialFlags & (1u << flag)) != 0
                : (state.EscaladeTutorialFlags[(flag - 32) / 8] & (1 << ((flag - 32) % 8))) != 0;
            if (completed) tutorialFlags.Add(checked((byte)flag));
        }
        if (tutorialFlags.Count > byte.MaxValue) throw new InvalidDataException("教程标志数量超出原生 CMD4 范围。");
        writer.Byte(checked((byte)tutorialFlags.Count));
        writer.Bytes(tutorialFlags.ToArray());
        writer.U16(state.BatteryCharge);
        writer.U16(state.GrowthBuff);
        writer.Byte(0); // trade punishment over thirty days
        byte[] result = writer.ToArray();
        if (result.Length != 170 + 5 * (contracts?.Count ?? 0) + tutorialFlags.Count)
            throw new InvalidDataException("原生 CMD4 成功体长度不符。");
        return result;
    }

    private static uint CreationTimeField(long utc, string field)
    {
        if (utc is <= 0 or > uint.MaxValue)
            throw new InvalidDataException($"{field}超出选角应答的 32 位范围。");
        return (uint)utc;
    }

    internal static byte[] SelectError(byte error) => [0, error];

    // Inter_LoadEtc::SendResult immediately follows CMD4 with the native
    // AvatarCoin sync command (class 1, command 658): state byte plus the
    // embedded four-byte counter. Fresh local characters have zero coins.
    internal static byte[] AvatarCoinResult(uint coins)
    {
        using var writer = new PacketWriter();
        writer.Byte(1); writer.U32(coins);
        return writer.ToArray();
    }

    internal static uint EquipmentSeed(DateTimeOffset utcNow)
    {
        var taiwan = utcNow.ToOffset(TimeSpan.FromHours(8));
        return unchecked((uint)(30 * (taiwan.Month - 1) + 365 * (taiwan.Year - 1900) + taiwan.Day));
    }

    internal static byte[] Hello(ChannelDefinition channel, DateTimeOffset utcNow, uint equipmentSeed,
        IReadOnlyList<System.Net.IPEndPoint>? stun = null)
    {
        using var writer = new PacketWriter();
        writer.Bytes(GameWire.KeyMaterial); writer.Ascii($"ch.{channel.ChannelId}");
        writer.U32(equipmentSeed);
        writer.I32(RandomNumberGenerator.GetInt32(int.MaxValue));
        writer.Byte((byte)channel.ServerGroup); writer.Byte((byte)channel.ChannelId); writer.Byte(0);
        writer.I32((int)utcNow.ToUnixTimeSeconds());
        writer.I32(stun?.Count ?? 0);
        if (stun != null) foreach (var endpoint in stun) writer.Ascii(endpoint.Address.ToString());
        writer.I32(stun?[0].Port ?? 0); writer.I32(stun?[1].Port ?? 0);
        writer.I32((int)CommandType.ENUM_CMDPACKET_END);
        writer.I32((int)NotificationType.ENUM_NOTIPACKET_END);
        return writer.ToArray();
    }
    internal static byte[] Login(LocalAccount account, ChannelDefinition channel, bool isGameMaster = false, byte pvpUpgradeRevision = 0)
    {
        using var writer = new PacketWriter(); writer.Byte(1);
        // Original login_user_id/get_acc_name is NumberToString(auth UID).
        // The current ACK consumer calls _wtoi at 0x55F3FE; a display-name
        // here silently creates client UID 0 and is not a valid identity.
        if (account.Id <= 0) throw new InvalidDataException("客户端身份必须是非零数字 UID。");
        writer.Ascii(account.Id.ToString(CultureInfo.InvariantCulture));
        writer.Byte(0); writer.Byte(0);
        // Inter_MonitorLoginOK: group 3 publishes 1 as its native mobile-auth
        // exemption. Other realms use their real Garena authentication data.
        writer.Byte(channel.ServerGroup == ChannelCatalog.ActiveServerGroup ? (byte)1 : (byte)0);
        writer.Byte(account.Age); writer.Byte(0); writer.Byte((byte)channel.Environment);
        writer.Byte(pvpUpgradeRevision); writer.Byte(0); writer.I32(account.Id);
        writer.Ascii("127.0.0.1"); // current consumer uses variable DSTR, not fixed storage
        writer.I32(0); writer.I32(0); // no party relay configured for this lobby milestone
        writer.Byte(account.Sex); writer.Zeros(5); writer.Byte(account.RestingUser ? (byte)1 : (byte)0);
        writer.Zeros(3); writer.Byte(isGameMaster ? (byte)1 : (byte)0); writer.U16(0);
        return writer.ToArray();
    }
    internal static (ushort Target, byte Mode) ReadUserInfo(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = (reader.U16(), reader.Byte());
        reader.EndWithCipherTail();
        return request;
    }
    internal static byte[] Roster(LocalAccount account, IReadOnlyList<LocalCharacter> characters, NativeCharacterNames names,
        CharacterManageInfo manage, bool suppressUpgrades = false, bool privateStorePermit=false, bool pcRoom=false)
    {
        using var writer = new PacketWriter();
        writer.Byte(2); writer.Byte(account.SlotLimit); writer.Byte(account.SlotEffectCount);
        writer.Byte(manage.Level); writer.I32(manage.Points); writer.U16(checked((ushort)characters.Count));
        for (int index = 0; index < characters.Count; index++)
        {
            var c = characters[index];
            if (c.AccountId != account.Id) throw new InvalidDataException("角色列表归属不符。");
            writer.U16((ushort)index); writer.Dstr(c.Name);
            writer.Byte(c.NameRestricted || names.HasInvalidByte(c.Name) ? (byte)1 : (byte)0);
            writer.Byte(c.Job); writer.Byte(c.GrowType); writer.Byte(c.Level);
            writer.Byte(0); writer.Byte(c.RenamePending ? (byte)8 : (byte)0);
            InventoryPackets.CompactEquipment(writer, c.EquipmentView, false, suppressUpgrades);
            writer.I32(c.RosterGuildId); writer.Byte(privateStorePermit ? (byte)1 : (byte)0);
            writer.Byte(pcRoom ? (byte)1 : (byte)0); writer.I32(pcRoom ? 1 : 0);
            writer.Byte((byte)(NativeGameOptionPackets.CharacterBaseVisible |
                (c.RosterGrowAvatarVisible ? NativeGameOptionPackets.GrowAvatarVisibleFlag : 0)));
            int adjacent = index ^ 1;
            bool paired = adjacent < characters.Count && characters[adjacent].Id == c.LinkedCharacter &&
                characters[adjacent].LinkedCharacter == c.Id;
            writer.Byte(0); writer.I32(paired ? 2 + index % 2 : 0);
            writer.Zeros(3); writer.I32(0);
        }
        return writer.ToArray();
    }
    internal static byte[] Mercenary(CharacterManageInfo manage,IReadOnlyList<MercenaryRow>? roster=null,long now=0)
    {
        using var writer = new PacketWriter();
        writer.Byte(1); writer.Byte(manage.Level); writer.I32(manage.Points); writer.Byte(checked((byte)(roster?.Count??0)));
        foreach (var role in roster ?? [])
        {
            writer.I32(role.Character); writer.Dstr(role.Name);
            writer.Byte(role.End>now ? (byte)1 : role.Area<0 ? (byte)0 : (byte)2);
            writer.I32(unchecked((int)(role.End-now))); writer.Byte(unchecked((byte)role.Area));
            writer.Byte(unchecked((byte)role.Period)); writer.Byte(role.Avatar);
        }
        return writer.ToArray();
    }
    internal static byte[] Blacklist(IReadOnlyList<NativeBlacklistEntry> rows)
    {
        using var writer = new PacketWriter();
        writer.Byte(1);
        writer.Byte(checked((byte)rows.Count));
        foreach (var row in rows)
        {
            var date = DateTimeOffset.FromUnixTimeSeconds(row.RegisteredUtc).ToOffset(TimeSpan.FromHours(8));
            writer.Dstr(row.Name);
            writer.Byte(unchecked((byte)(date.Year - 1900)));
            writer.Byte((byte)(date.Month - 1));
            writer.Byte((byte)date.Day);
        }
        return writer.ToArray();
    }

    internal static byte[] BlacklistChange(byte error, byte[] name)
    {
        using var writer = new PacketWriter();
        writer.Byte(error == 0 ? (byte)1 : (byte)0);
        if (error != 0) writer.I32(error);
        writer.Dstr(name);
        return writer.ToArray();
    }
    internal static byte[] SchoolPvpChannels(int schoolId, IReadOnlyList<(int Channel, int Members, int TeamSize)> channels)
    {
        using var writer = new PacketWriter();
        writer.Byte(1); writer.I32(schoolId); writer.Byte(checked((byte)channels.Count));
        foreach (var row in channels)
        {
            writer.I32(row.Channel); writer.I32(row.Members); writer.I32(row.TeamSize);
        }
        return writer.ToArray();
    }
    internal static byte[] Advertisement(byte[] body)
    {
        var reader = new PacketReader(body); int count = reader.Byte();
        for (int i = 0; i < count; i++) reader.U16();
        reader.EndWithCipherTail();
        return [1, 0]; // supplied 85A source: complete zero-record list
    }
}
