using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record TownDisguise(byte Kind,ushort Index)
{
    internal static TownDisguise Read(byte[] body)
    {
        var reader=new PacketReader(body);
        var disguise=new TownDisguise(reader.Byte(),reader.U16());
        // Both client writers fit in one cipher block. Only the longer form carries
        // the local item template. USERINFO has room only for kind and appearance ID.
        reader.EndWithCipherTail();
        return disguise;
    }
}
