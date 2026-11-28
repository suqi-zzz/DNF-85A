using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct NativeOptionField(byte Index, byte First, byte Second)
{
    internal void Write(PacketWriter writer)
    {
        writer.Byte(Index);
        writer.Byte(First);
        writer.Byte(Second);
    }
}

internal sealed record NativeEquipmentOptions(NativeOptionField First, NativeOptionField Second, NativeOptionField Third,
    byte InitialSeed, NativeOptionField Changed, byte ChangedSeed)
{
    internal void Write(PacketWriter writer)
    {
        int count = (First.Index == 0 ? 0 : 1) + (Second.Index == 0 ? 0 : 1) + (Third.Index == 0 ? 0 : 1);
        writer.Byte((byte)count);
        if (count == 0) return;
        if (First.Index != 0) First.Write(writer);
        if (Second.Index != 0) Second.Write(writer);
        if (Third.Index != 0) Third.Write(writer);
        writer.Byte(InitialSeed);
        if (Changed.Index == 0)
        {
            writer.Byte(byte.MaxValue);
            return;
        }
        writer.Byte((byte)(ChangedSeed & 3));
        writer.Byte(ChangedSeed);
        Changed.Write(writer);
    }
}
