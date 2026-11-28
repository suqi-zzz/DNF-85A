using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record AltarSummon(int Id, bool Enemy, int Type, int Monster, short Count, int Hp, int X, int Y, int Direction)
{
    internal byte[] Spawn(ushort uid)
    {
        using var w = new PacketWriter();
        w.U16(uid); w.U16(0); w.I32(Id); w.Byte(Enemy ? (byte)1 : (byte)0); w.Zeros(3);
        w.I32(Type); w.I32(Monster); w.U16(unchecked((ushort)Count)); w.U16(0);
        w.I32(Hp); w.I32(X); w.I32(Y); w.I32(Direction);
        return w.ToArray();
    }
}
internal sealed record AltarAction(AltarSummon Summon, int Delay, int Interval, short Limit);
internal sealed class NativeAltarSummons
{
    internal IReadOnlyDictionary<int,AltarAction[]> Actions { get; }
    internal NativeAltarSummons(NativePvfArchive archive)
    {
        const string path = "etc/advancealtar/advancealtarsummondata.etc";
        var tokens = archive.Tokens(path);
        var objects = new Dictionary<int,AltarSummon>();
        var actions = new Dictionary<int,AltarAction[]>();
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        string Word() => at < tokens.Count && tokens[at++].Text is { } word ? word : throw new InvalidDataException(path);
        while (at < tokens.Count)
        {
            string? tag = tokens[at++].Text;
            if (tag == "[summon object]")
            {
                while (at < tokens.Count && tokens[at].Type != 5)
                {
                    int id = Number();
                    bool enemy = Word() switch { "enemy" => true, "friend" => false, _ => throw new InvalidDataException(path) };
                    int type = Word() switch { "normal" => 0, "named" => 1, "boss" => 2, _ => throw new InvalidDataException(path) };
                    objects.TryAdd(id,new(id,enemy,type,Number(),checked((short)Number()),Number(),Number(),Number(),Number()));
                }
            }
            else if (tag is "[normal]" or "[named]" or "[boss]")
            {
                int id = Number(); var rows = new List<AltarAction>();
                while (at < tokens.Count && tokens[at].Type != 5)
                {
                    int objectId = Number(), first = Number(), interval = Number();
                    short limit = checked((short)Number());
                    if (!objects.TryGetValue(objectId,out var summon) || first < 0 || interval < 500) throw new InvalidDataException(path);
                    rows.Add(new(summon,first,interval,limit));
                }
                actions.TryAdd(id,rows.ToArray());
            }
        }
        Actions = actions;
    }
}
