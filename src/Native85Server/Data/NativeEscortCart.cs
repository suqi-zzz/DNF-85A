using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeEscortCart(int Monster,byte Level,int X,int Y,int Z,byte Rank,
    byte SpecificDrops,byte RandomDrops,int Enabled,int SpawnMode,int Tail)
{
    internal static NativeEscortCart Read(IReadOnlyList<ScriptToken> tokens,string path)
    {
        int at = NativePvfSections.FindUnique(tokens,path,"[map move monster]")+1;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        NativeEscortCart? cart = null;
        while (at < tokens.Count && tokens[at].Type != 5)
        {
            int group = Number(), monster = Number(), level = Number(), enabled = Number(), mode = Number();
            int x = Number(), y = Number(), z = Number(), weight = Number();
            int specific = Number(), random = Number(), tail = Number();
            if (at >= tokens.Count || tokens[at].Type != 7 || level is <1 or >255 || monster<=0 ||
                group<0 || enabled is <0 or >1 || mode is <0 or >1 || x<0 || y<0 || z<0 || weight<=0 ||
                specific is <0 or >255 || random is <0 or >255 || tail is <0 or >1)
                throw new InvalidDataException(path+" [map move monster]");
            byte rank = tokens[at++].Text switch { "[normal]"=>0,"[champion]"=>1,"[super champion]"=>2,
                "[boss]"=>3,_=>throw new InvalidDataException(path+" monster rank") };
            if (group!=0) continue;
            var row = new NativeEscortCart(monster,(byte)level,x,y,z,rank,(byte)specific,(byte)random,enabled,mode,tail);
            if (cart != null && row != cart) throw new InvalidDataException(path+" 护送车配置有多种生成结果。");
            cart = row;
        }
        if (at >= tokens.Count || tokens[at].Text != "[/map move monster]" || cart == null)
            throw new InvalidDataException(path+" 缺少护送车配置。");
        return cart;
    }

    internal NativePacket Spawn(ushort uid) => Movement(uid,X,Y,Z,5);

    internal NativePacket Movement(ushort uid,int x,int y,int z,byte action)
    {
        using var w = new PacketWriter();
        w.Byte(1); w.U16(uid); w.I32(Monster); w.U16(Level);
        w.I32(x); w.I32(y); w.I32(z); w.Byte(0); w.Byte(action);
        return new(0,(ushort)NotificationType.ENUM_NOTIPACKET_MONSTER_MOVE_SYSTEM,w.ToArray());
    }
}
