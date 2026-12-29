using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record AvatarPurchaseOption(int Days, int Gold, int WinPoints, int Cera, ushort[] Sockets);
internal sealed record AvatarInstance(long ExpiresUtc, byte[] Sockets, uint Expansion, bool FullOverlay)
{
    public int ClearAvatar { get; init; }
    internal int Remaining(long now) => ExpiresUtc <= 0 ? 0 : ExpiresUtc == now ? 1 :
        (int)Math.Clamp(ExpiresUtc-now,int.MinValue,int.MaxValue);
}
internal sealed class NativeAvatarDefinition
{
    private static readonly string[] Types = ["[hat avatar]", "[hair avatar]", "[face avatar]", "[coat avatar]",
        "[pants avatar]", "[shoes avatar]", "[breast avatar]", "[waist avatar]", "[skin avatar]", "[aurora avatar]", "[weapon avatar]"];
    internal static int Slot(string type) => Array.IndexOf(Types,type);
    internal static ushort SocketMask(string? tag, string path) => tag switch
    {
        "[A socket]" => 1, "[B socket]" => 2, "[C socket]" => 4, "[D socket]" => 8,
        "[S socket]" => 16, "[M socket]" => 65519, "[All socket]" => 65535,
        _ => throw new InvalidDataException($"未知徽章孔型 {tag}：{path}")
    };
    internal List<AvatarPurchaseOption> Options { get; } = [];
    private readonly List<ushort> _defaultSockets = [];
    internal int? PartyTeleportSeconds { get; private set; }
    internal int FunctionMask { get; private set; } = -1;
    internal SortedSet<byte> AbilityKeys { get; } = [];
    internal Dictionary<byte,string> SkillJobs { get; } = [];
    internal bool FullOverlay { get; }
    internal bool Clone { get; }
    internal bool SkinSockets { get; }
    private readonly NativeAvatarHiddenOptions? _hidden;
    internal bool HasHiddenOption=>_hidden!=null;
    internal NativeAvatarDefinition(IReadOnlyList<ScriptToken> tokens, string path,NativePvfArchive archive)
    {
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        ushort Socket() => at < tokens.Count ? SocketMask(tokens[at++].Text,path) : throw new InvalidDataException(path);
        foreach (int root in NativeItemDropCatalog.RootTags(tokens))
        {
            at = root + 1;
            switch (tokens[root].Text)
            {
                case "[aura ability]":
                    PartyTeleportSeconds = at < tokens.Count && tokens[at++].Text == "[party teleport]" ? Number() : null;
                    break;
                case "[avatar func filter]": FunctionMask = Number(); break;
                case "[avatar select ability]":
                    AbilityKeys.Clear();
                    SkillJobs.Clear();
                    while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
                    {
                        byte key = checked((byte)Number());
                        if (at >= tokens.Count || tokens[at++].Text is not { } ability ||
                            at >= tokens.Count || tokens[at++].Type != 7) throw new InvalidDataException(path);
                        if (ability == "[SKILL_LEVEL]")
                        {
                            SkillJobs[key]=tokens[at-1].Text!;
                            _ = Number();
                        }
                        if (at >= tokens.Count || tokens[at++].Type is not (2 or 3 or 4)) throw new InvalidDataException(path);
                        if (AbilityKeys.Count < 100) AbilityKeys.Add(key);
                    }
                    break;
                case "[hidden option]": _hidden=NativeAvatarHiddenOptions.For(archive);break;
                case "[full avatar]": FullOverlay = true; break;
                case "[clear avatar]": Clone = Number() == 1; break;
                case "[skin emblem socket]": SkinSockets = true; break;
                case "[emblem socket default]":
                    while (at < tokens.Count && tokens[at].Type==7) _defaultSockets.Add(Socket());
                    if (_defaultSockets.Count>5) throw new InvalidDataException(path);
                    break;
                case "[avatar type select]":
                    Options.Add(new(7,0,0,0,[])); // Native selector zero is the non-purchasable default.
                    while (at < tokens.Count && tokens[at].Type!=5)
                    {
                        int days=Number(), gold=Number(), wp=Number(), cera=Number(), count=Number();
                        if (days<0 || gold<0 || wp<0 || cera<0 || count is <0 or >5) throw new InvalidDataException(path);
                        var sockets=new ushort[count];
                        for (int i=0;i<count;i++) sockets[i]=Socket();
                        Options.Add(new(days,gold,wp,cera,sockets));
                    }
                    break;
            }
        }
    }
    internal AvatarInstance Create(AvatarPurchaseOption option, long utc,int grade)
    {
        return new(option.Days is 0 or 365 ? 0 : checked(utc+86400L*option.Days), BuildSockets(option), _hidden?.Draw(grade) ?? 0, FullOverlay);
    }
    internal byte[]? MachineSockets()
    {
        var option = Options.FirstOrDefault(row => row.Sockets.Length > 0);
        if (option == null || _defaultSockets.Count + option.Sockets.Length > 4) return null;
        return BuildSockets(option);
    }
    private byte[] BuildSockets(AvatarPurchaseOption option)
    {
        var payload = new byte[30];
        var types = _defaultSockets.ToList();
        if (types.Count+option.Sockets.Length<=4) types.AddRange(option.Sockets);
        for (int i=0;i<types.Count;i++) BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(6*i),types[i]);
        return payload;
    }
}

internal sealed partial class LocalStore
{
    private static WorldItem CreateAvatar(SqliteConnection db, SqliteTransaction tx, NativeItemDefinition definition,
        int character, int slot, byte ability, AvatarPurchaseOption option, long utc)
    {
        using var cmd=db.CreateCommand(); cmd.Transaction=tx;
        cmd.CommandText="INSERT INTO avatar_item_ids(character_id) VALUES($role) RETURNING ui_id";
        cmd.Parameters.AddWithValue("$role",character);
        return new WorldItem("avatar",slot,definition.Id,1,ability) { AdditionalInfo=checked((int)(long)cmd.ExecuteScalar()!),
            Avatar=definition.Avatar!.Create(option,utc,definition.Grade) };
    }
    private static InventoryMoveResult MoveAvatar(LoadedCharacter loaded, NativeItemCatalog catalog,
        InventoryMoveRequest move, bool revisedLevel)
    {
        var items = loaded.State.Items.ToList();
        bool Valid(byte space, int slot) => space == 1 ? slot is >=0 and <105 : space == 3 && slot is >=0 and <=10;
        InventoryMoveResult Reject(byte error) => new(loaded,error,move.DestinationSlot);
        if (!Valid(move.SourceSpace,move.SourceSlot) || !Valid(move.DestinationSpace,move.DestinationSlot)) return Reject(17);
        string from=move.SourceSpace==1 ? "avatar" : "equipment", to=move.DestinationSpace==1 ? "avatar" : "equipment";
        int left=items.FindIndex(i=>i.Location==from && i.Slot==move.SourceSlot);
        int right=items.FindIndex(i=>i.Location==to && i.Slot==move.DestinationSlot);
        if (left<0 && right<0 || (left<0 ? 0 : items[left].ItemId)!=move.SourceItem ||
            (right<0 ? 0 : items[right].ItemId)!=move.DestinationItem) return Reject(17);
        byte Fits(int i,string location,int slot)
        {
            if (i<0) return 0;
            if (items[i].Avatar==null) return 17;
            return location=="equipment" ? catalog.Get(items[i].ItemId).EquipError(loaded.Character,slot,loaded.State,revisedLevel) : (byte)0;
        }
        byte error=Fits(left,to,move.DestinationSlot);
        if(error==0) error=Fits(right,from,move.SourceSlot);
        if(error!=0) return Reject(error);
        void Place(int incoming,int outgoing,string location,int slot)
        {
            var item=items[incoming];
            int appearance=location=="equipment" && outgoing>=0 && catalog.Get(item.ItemId).Avatar!.Clone &&
                !catalog.Get(items[outgoing].ItemId).Avatar!.Clone ? items[outgoing].ItemId : 0;
            items[incoming]=item with { Location=location,Slot=slot,Avatar=item.Avatar! with { ClearAvatar=appearance } };
        }
        if(left>=0) Place(left,right,to,move.DestinationSlot);
        if(right>=0) Place(right,left,from,move.SourceSlot);
        return new(loaded with { State=loaded.State with { Items=items.ToArray() } },0,move.DestinationSlot);
    }
}
